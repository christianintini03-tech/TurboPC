using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TurboPC.Core;

/// <summary>Cosa la modalità gioco ha cambiato, salvato su disco PRIMA di cambiarlo: così si può sempre rimettere tutto com'era.</summary>
public sealed class GameModeState
{
	public DateTime Since { get; set; }

	/// <summary>Ora di accensione del PC: se al riavvio di TurboPC è diversa, il PC è stato riavviato.</summary>
	public DateTime BootTime { get; set; }

	public string? PreviousPowerScheme { get; set; }

	public bool PausedUpdates { get; set; }

	/// <summary>Valori di «Sospendi aggiornamenti» prima della modalità gioco (null = non c'era).</summary>
	public Dictionary<string, string?> PreviousPause { get; set; } = new Dictionary<string, string?>();

	/// <summary>Programmi chiusi (percorso dell'exe), da riaprire alla fine.</summary>
	public List<string> Closed { get; set; } = new List<string>();
}

/// <summary>
/// Modalità gioco: con un clic piano energetico al massimo, aggiornamenti di Windows in pausa,
/// RAM liberata e chiusura dei programmi scelti dall'utente. Alla fine rimette tutto com'era.
/// </summary>
public static class GameMode
{
	private const string UxSettings = "SOFTWARE\\Microsoft\\WindowsUpdate\\UX\\Settings";

	private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

	private static readonly string[] PauseValues =
	{
		"PauseUpdatesStartTime", "PauseUpdatesExpiryTime",
		"PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime",
		"PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime"
	};

	private static readonly Regex GuidRx = new Regex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

	private static string FilePath => Path.Combine(History.DataDir, "modalita-gioco.json");

	public static GameModeState? State { get; private set; }

	public static bool IsActive => State != null;

	public static event Action? Changed;

	private static DateTime BootTime => DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);

	/// <summary>
	/// All'avvio di TurboPC: se la modalità gioco era attiva e nel frattempo il PC è stato riavviato
	/// (o TurboPC si era chiuso male), rimette subito tutto com'era. Restituisce il riepilogo, o null.
	/// </summary>
	public static async Task<string?> LoadAsync()
	{
		try
		{
			if (!File.Exists(FilePath))
			{
				return null;
			}
			State = JsonSerializer.Deserialize<GameModeState>(File.ReadAllText(FilePath));
		}
		catch
		{
			State = null;
		}
		if (State == null)
		{
			return null;
		}
		// Stessa accensione del PC (per esempio TurboPC si è appena aggiornato): la modalità gioco resta attiva.
		if (Math.Abs((State.BootTime - BootTime).TotalMinutes) < 2.0)
		{
			Changed?.Invoke();
			return null;
		}
		return await DeactivateAsync(reopen: false);
	}

	private static void Save()
	{
		try
		{
			if (State == null)
			{
				File.Delete(FilePath);
			}
			else
			{
				File.WriteAllText(FilePath, JsonSerializer.Serialize(State));
			}
		}
		catch
		{
		}
	}

	/// <summary>Programmi della lista dell'utente aperti in questo momento. Passano dal filtro di sicurezza:
	/// un programma protetto (Windows, driver, periferiche, ventole, antivirus…) non viene mai chiuso, anche se era stato scelto.</summary>
	public static List<GameCandidate> RunningToClose()
	{
		HashSet<string> wanted = new HashSet<string>(AppSettings.Current.GameCloseList, StringComparer.OrdinalIgnoreCase);
		if (wanted.Count == 0)
		{
			return new List<GameCandidate>();
		}
		List<GameCandidate> all = GameCandidates.Load();
		GameCandidates.RemoveProtectedChoices(all);
		return all.Where((GameCandidate p) => wanted.Contains(p.Name)).ToList();
	}

	/// <summary>Attiva la modalità gioco. Restituisce il riepilogo di cosa è stato fatto.</summary>
	public static Task<string> ActivateAsync()
	{
		return Task.Run(() =>
		{
			AppSettings s = AppSettings.Current;
			List<string> done = new List<string>();
			List<string> failed = new List<string>();
			State = new GameModeState { Since = DateTime.Now, BootTime = BootTime };
			Save();

			if (s.GamePower)
			{
				try
				{
					Match cur = GuidRx.Match(Cmd.Run("powercfg.exe", "/getactivescheme").Output);
					State.PreviousPowerScheme = cur.Success ? cur.Value : null;
					Save();
					try
					{
						PowerPlans.ActivateUltimate();
						done.Add("piano «Prestazioni eccellenti»");
					}
					catch
					{
						if (Cmd.Run("powercfg.exe", "/setactive " + HighPerformance).ExitCode != 0)
						{
							throw;
						}
						done.Add("piano «Prestazioni elevate»");
					}
				}
				catch
				{
					failed.Add("piano energetico");
				}
			}

			if (s.GamePauseUpdates)
			{
				try
				{
					if (PauseUpdates())
					{
						done.Add("aggiornamenti di Windows in pausa");
					}
					else
					{
						done.Add("aggiornamenti di Windows già in pausa");
					}
				}
				catch
				{
					failed.Add("pausa degli aggiornamenti");
				}
			}

			int closed = 0;
			foreach (GameCandidate p in RunningToClose())
			{
				foreach (int pid in p.Pids)
				{
					try
					{
						using Process proc = Process.GetProcessById(pid);
						string? path = null;
						try
						{
							path = proc.MainModule?.FileName;
						}
						catch
						{
						}
						proc.Kill();
						if (path != null && !State.Closed.Contains(path, StringComparer.OrdinalIgnoreCase))
						{
							State.Closed.Add(path);
						}
					}
					catch
					{
					}
				}
				closed++;
			}
			Save();
			if (closed > 0)
			{
				done.Add(closed == 1 ? "1 programma chiuso" : closed + " programmi chiusi");
			}

			if (s.GameBoostRam)
			{
				try
				{
					long freed = MemoryBooster.Boost();
					done.Add("liberati " + Fmt.Bytes(freed) + " di RAM");
				}
				catch
				{
				}
			}

			string text = Summary(done, failed);
			History.Add("Modalità gioco", "Attivata: " + text);
			Changed?.Invoke();
			return text;
		});
	}

	/// <summary>Disattiva la modalità gioco e rimette tutto com'era.</summary>
	public static Task<string> DeactivateAsync(bool reopen = true)
	{
		return Task.Run(() =>
		{
			GameModeState? st = State;
			if (st == null)
			{
				return "";
			}
			List<string> done = new List<string>();
			List<string> failed = new List<string>();
			if (st.PreviousPowerScheme != null)
			{
				if (Cmd.Run("powercfg.exe", "/setactive " + st.PreviousPowerScheme).ExitCode == 0)
				{
					done.Add("piano energetico di prima");
				}
				else
				{
					failed.Add("piano energetico");
				}
			}
			if (st.PausedUpdates)
			{
				try
				{
					RestorePause(st.PreviousPause);
					done.Add("aggiornamenti di Windows ripresi");
				}
				catch
				{
					failed.Add("ripresa degli aggiornamenti");
				}
			}
			if (reopen && AppSettings.Current.GameReopen && st.Closed.Count > 0)
			{
				int n = 0;
				foreach (string path in st.Closed)
				{
					try
					{
						if (File.Exists(path))
						{
							// Tramite Esplora file: così il programma riparte come prima, senza i permessi di amministratore di TurboPC.
							Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = false });
							n++;
						}
					}
					catch
					{
					}
				}
				if (n > 0)
				{
					done.Add(n == 1 ? "1 programma riaperto" : n + " programmi riaperti");
				}
			}
			State = null;
			Save();
			string text = Summary(done, failed);
			History.Add("Modalità gioco", (reopen ? "Disattivata: " : "Disattivata allo spegnimento o al riavvio del PC: ") + text);
			Changed?.Invoke();
			return text;
		});
	}

	private static string Summary(List<string> done, List<string> failed)
	{
		string text = done.Count > 0 ? string.Join(", ", done) : "nessuna modifica";
		if (failed.Count > 0)
		{
			text += ". Non riuscito: " + string.Join(", ", failed) + " (servono i permessi di amministratore)";
		}
		return text;
	}

	/// <summary>Stesso meccanismo di «Sospendi aggiornamenti» nelle Impostazioni di Windows, per 24 ore al massimo.</summary>
	private static bool PauseUpdates()
	{
		GameModeState st = State!;
		object? expiry = RegUtil.Get(RegistryHive.LocalMachine, UxSettings, "PauseUpdatesExpiryTime");
		if (expiry is string e && DateTime.TryParse(e, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime until) && until > DateTime.UtcNow)
		{
			return false; // l'utente li aveva già sospesi: non tocchiamo niente
		}
		foreach (string name in PauseValues)
		{
			st.PreviousPause[name] = RegUtil.Get(RegistryHive.LocalMachine, UxSettings, name) as string;
		}
		st.PausedUpdates = true;
		Save();
		string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
		string end = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
		try
		{
			RegUtil.Set(RegistryHive.LocalMachine, UxSettings, "PauseUpdatesStartTime", now, RegistryValueKind.String);
			RegUtil.Set(RegistryHive.LocalMachine, UxSettings, "PauseUpdatesExpiryTime", end, RegistryValueKind.String);
			RegUtil.Set(RegistryHive.LocalMachine, UxSettings, "PauseFeatureUpdatesStartTime", now, RegistryValueKind.String);
			RegUtil.Set(RegistryHive.LocalMachine, UxSettings, "PauseFeatureUpdatesEndTime", end, RegistryValueKind.String);
			RegUtil.Set(RegistryHive.LocalMachine, UxSettings, "PauseQualityUpdatesStartTime", now, RegistryValueKind.String);
			RegUtil.Set(RegistryHive.LocalMachine, UxSettings, "PauseQualityUpdatesEndTime", end, RegistryValueKind.String);
		}
		catch
		{
			// Scrittura non riuscita (di solito mancano i permessi): rimette quel poco che è stato scritto.
			try
			{
				RestorePause(st.PreviousPause);
			}
			catch
			{
			}
			st.PausedUpdates = false;
			Save();
			throw;
		}
		return true;
	}

	private static void RestorePause(Dictionary<string, string?> previous)
	{
		foreach (string name in PauseValues)
		{
			if (previous.TryGetValue(name, out string? old) && old != null)
			{
				RegUtil.Set(RegistryHive.LocalMachine, UxSettings, name, old, RegistryValueKind.String);
			}
			else
			{
				RegUtil.Delete(RegistryHive.LocalMachine, UxSettings, name);
			}
		}
	}
}
