using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TurboPC.Core;

/// <summary>
/// Profilo di un gioco: cosa fare quando lo si applica. Per un profilo nuovo è tutto spento
/// (anche Boost RAM e pausa degli aggiornamenti): niente cambia finché l'utente non lo decide.
/// </summary>
public sealed class GameProfile
{
	/// <summary>Nome del processo del gioco, senza «.exe» (per esempio «RainbowSix»).</summary>
	public string Exe { get; set; } = "";

	public string DisplayName { get; set; } = "";

	public bool Power { get; set; }

	public bool PauseUpdates { get; set; }

	public bool BoostRam { get; set; }

	public bool Reopen { get; set; } = true;

	/// <summary>Programmi da chiudere (nomi dei processi). Passano sempre dal filtro di sicurezza.</summary>
	public List<string> CloseList { get; set; } = new List<string>();

	/// <summary>Usa la scheda video dedicata per questo gioco (impostazione grafica di Windows, rimessa com'era alla fine).</summary>
	public bool HighPerformanceGpu { get; set; }

	/// <summary>Porta lo schermo principale alla frequenza più alta (temporaneo, rimesso com'era alla fine).</summary>
	public bool MaxRefresh { get; set; }

	/// <summary>Percorso dell'exe, letto quando il gioco è aperto: serve per la scheda video.</summary>
	public string? ExePath { get; set; }

	public DateTime Created { get; set; }

	/// <summary>Sunshine, Moonlight e gli altri programmi protetti: TurboPC non cambia nessuna loro impostazione.</summary>
	[System.Text.Json.Serialization.JsonIgnore]
	public bool Protected => GameCandidates.IsProtectedName(Exe) || ExePath != null && GameCandidates.IsProtectedName(Path.GetFileNameWithoutExtension(ExePath));

	public GameModeOptions ToOptions() => new GameModeOptions(Power, PauseUpdates, BoostRam, Reopen)
	{
		HighPerformanceGpuFor = HighPerformanceGpu && !Protected ? ExePath : null,
		MaxRefresh = MaxRefresh
	};
}

/// <summary>Salva i profili in un file a parte: non tocca le impostazioni generali della modalità gioco.</summary>
public sealed class GameProfileStore
{
	private readonly string _file;

	public GameProfileStore(string? file = null)
	{
		_file = file ?? Path.Combine(History.DataDir, "profili-gioco.json");
	}

	public List<GameProfile> Load()
	{
		try
		{
			return File.Exists(_file) ? JsonSerializer.Deserialize<List<GameProfile>>(File.ReadAllText(_file)) ?? new List<GameProfile>() : new List<GameProfile>();
		}
		catch
		{
			return new List<GameProfile>();
		}
	}

	/// <summary>Restituisce il profilo esistente così com'è (preferenze già salvate intatte) o ne crea uno nuovo, tutto spento.</summary>
	public GameProfile GetOrCreate(string exe, string? displayName = null)
	{
		GameProfile? found = Find(exe);
		if (found != null)
		{
			return found;
		}
		GameProfile created = New(exe, displayName);
		List<GameProfile> all = Load();
		all.Add(created);
		Write(all);
		return created;
	}

	/// <summary>Il profilo salvato di un gioco, o null. Non scrive niente.</summary>
	public GameProfile? Find(string exe)
	{
		string key = Normalize(exe);
		return Load().FirstOrDefault((GameProfile p) => p.Exe.Equals(key, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>Un profilo nuovo, tutto spento, non ancora salvato (si salva alla prima scelta dell'utente).</summary>
	public static GameProfile New(string exe, string? displayName = null)
	{
		string key = Normalize(exe);
		return new GameProfile
		{
			Exe = key,
			DisplayName = GameChoices.Clean(displayName) is { Length: > 0 } name ? name : key,
			Power = false,
			PauseUpdates = false,
			BoostRam = false,
			Reopen = true,
			Created = DateTime.Now
		};
	}

	/// <summary>Salva un profilo sostituendo solo quello con lo stesso gioco; gli altri restano com'erano.</summary>
	public void Save(GameProfile profile)
	{
		profile.Exe = Normalize(profile.Exe);
		List<GameProfile> all = Load();
		int i = all.FindIndex((GameProfile p) => p.Exe.Equals(profile.Exe, StringComparison.OrdinalIgnoreCase));
		if (i >= 0)
		{
			all[i] = profile;
		}
		else
		{
			all.Add(profile);
		}
		Write(all);
	}

	public void Delete(string exe)
	{
		List<GameProfile> all = Load();
		if (all.RemoveAll((GameProfile p) => p.Exe.Equals(Normalize(exe), StringComparison.OrdinalIgnoreCase)) > 0)
		{
			Write(all);
		}
	}

	public static string Normalize(string exe)
	{
		string e = Path.GetFileName(exe.Trim().Trim('"'));
		return e.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? e.Substring(0, e.Length - 4) : e;
	}

	private void Write(List<GameProfile> all)
	{
		string tmp = _file + ".tmp";
		File.WriteAllText(tmp, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
		File.Move(tmp, _file, overwrite: true);
	}
}

/// <summary>
/// Le uniche cose che un profilo può fare. Non esiste un'azione per Defender, firewall o Integrità della memoria:
/// un profilo non può toccarli.
/// </summary>
public enum ProfileAction
{
	PowerPlan,
	PauseUpdates,
	BoostRam,
	CloseApps,
	GpuPreference,
	RefreshRate
}

/// <summary>Una modifica che il profilo farebbe.</summary>
public sealed record PlannedChange(ProfileAction Action, string Text);

/// <summary>Anteprima di cosa farebbe un profilo, da mostrare prima di applicarlo.</summary>
public sealed class ProfilePlan
{
	public List<PlannedChange> Changes { get; init; } = new List<PlannedChange>();

	/// <summary>Programmi che verrebbero chiusi (già filtrati: niente programmi protetti).</summary>
	public List<GameCandidate> ToClose { get; init; } = new List<GameCandidate>();

	/// <summary>Programmi scelti ma che non verrebbero chiusi, con il motivo.</summary>
	public List<string> NotClosed { get; init; } = new List<string>();

	/// <summary>Cose che il profilo non tocca mai.</summary>
	public static readonly string[] NeverTouched = { "Microsoft Defender", "Firewall di Windows", "Integrità della memoria" };

	public bool IsEmpty => Changes.Count == 0;

	public static ProfilePlan Build(GameProfile profile, IReadOnlyList<GameCandidate> closeable, ISet<string> runningNames, DisplayModeInfo? display = null)
	{
		var changes = new List<PlannedChange>();
		if (profile.Power)
		{
			changes.Add(new PlannedChange(ProfileAction.PowerPlan, "Piano energetico «Prestazioni eccellenti» (o «elevate»); alla fine torna quello di prima."));
		}
		if (profile.PauseUpdates)
		{
			changes.Add(new PlannedChange(ProfileAction.PauseUpdates, "Aggiornamenti di Windows in pausa (al massimo 24 ore); alla fine riprendono."));
		}
		if (profile.BoostRam)
		{
			changes.Add(new PlannedChange(ProfileAction.BoostRam, "Liberata la memoria non usata dai programmi aperti."));
		}
		if (profile.HighPerformanceGpu && !profile.Protected && !string.IsNullOrEmpty(profile.ExePath))
		{
			changes.Add(new PlannedChange(ProfileAction.GpuPreference, "Scheda video dedicata per questo gioco nelle impostazioni grafiche di Windows (vale dal prossimo avvio del gioco); alla fine torna la scelta di prima."));
		}
		if (profile.MaxRefresh)
		{
			changes.Add(new PlannedChange(ProfileAction.RefreshRate, display == null
				? "Schermo principale alla frequenza più alta per la risoluzione attuale; alla fine torna quella di prima."
				: display.MaxHz < display.Hz + ProfileAdvisor.MinRefreshGapHz ? "Schermo principale: è già alla frequenza massima (" + display.Hz + " Hz), non cambia niente."
				: "Schermo principale da " + display.Hz + " a " + display.MaxHz + " Hz (può restare nero per un attimo); alla fine torna a " + display.Hz + " Hz."));
		}
		var toClose = new List<GameCandidate>();
		var notClosed = new List<string>();
		foreach (string name in profile.CloseList)
		{
			if (GameCandidates.IsProtectedName(name))
			{
				notClosed.Add(name + ": protetto, non viene mai chiuso");
				continue;
			}
			GameCandidate? c = closeable.FirstOrDefault((GameCandidate x) => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
			if (c != null)
			{
				toClose.Add(c);
			}
			else if (runningNames.Contains(name))
			{
				notClosed.Add(name + ": aperto ma non chiudibile in sicurezza");
			}
			else
			{
				notClosed.Add(name + ": non aperto ora");
			}
		}
		if (toClose.Count > 0)
		{
			changes.Add(new PlannedChange(ProfileAction.CloseApps, "Chiusi: " + string.Join(", ", toClose.Select((GameCandidate c) => c.DisplayName)) + (profile.Reopen ? " (riaperti alla fine)." : ".")));
		}
		return new ProfilePlan { Changes = changes, ToClose = toClose, NotClosed = notClosed };
	}
}

/// <summary>Un consiglio con il dato misurato che lo giustifica.</summary>
public sealed record Recommendation(string Text, string Evidence);

/// <summary>
/// Consigli per un gioco basati solo su dati misurati o letti. Se non c'è un problema misurato non consiglia niente
/// («Nessun intervento consigliato»). Non consiglia mai di disattivare protezioni di Windows.
/// </summary>
public static class ProfileAdvisor
{
	public const string NothingToDo = "Nessun intervento consigliato";

	private const string PowerSaver = "a1841308-3541-4fab-bc81-f71556f20b4a";

	/// <summary>Una misura dei consumi è considerata attuale per questo tempo.</summary>
	public static readonly TimeSpan FreshReport = TimeSpan.FromHours(2.0);

	/// <summary>Quota di CPU oltre la quale un programma in background è segnalato.</summary>
	public const double BackgroundCpuPercent = 5.0;

	/// <summary>Differenza minima tra frequenza massima e impostata per un consiglio (59 e 60 Hz, 143 e 144 Hz sono la stessa modalità arrotondata).</summary>
	public const int MinRefreshGapHz = 5;

	public static List<Recommendation> Advise(GameEnvironment? env, PerfReport? report, IReadOnlyList<GameCandidate> closeable, string? activePowerScheme, DateTime now)
	{
		var list = new List<Recommendation>();
		CultureInfo it = CultureInfo.GetCultureInfo("it-IT");

		// Programmi chiudibili che hanno consumato molta CPU nell'ultima misura (solo se la misura è attendibile).
		if (report != null && report.CanAttribute && now - report.Start <= FreshReport)
		{
			foreach (AppUsage a in report.Apps.Where((AppUsage x) => x.CpuPercent >= BackgroundCpuPercent))
			{
				if (closeable.Any((GameCandidate c) => c.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase)))
				{
					list.Add(new Recommendation("Aggiungi «" + a.Name + "» ai programmi da chiudere.",
						"Nella misura delle " + report.Start.ToString("HH:mm", it) + " ha usato il " + a.CpuPercent.ToString("0.0", it) + "% della CPU."));
				}
			}
		}

		if (env != null)
		{
			if (env.RefreshHz is int hz && env.MaxRefreshHz is int max && max >= hz + MinRefreshGapHz)
			{
				list.Add(new Recommendation("Imposta il monitor a " + max + " Hz in Impostazioni > Schermo > Schermo avanzato.",
					"Il monitor «" + env.MonitorName + "» è impostato a " + hz + " Hz ma supporta " + max + " Hz alla risoluzione attuale."));
			}
			if (env.GpuMeasured && env.GpuIsIntegrated && env.HasDedicatedGpu)
			{
				list.Add(new Recommendation("Imposta la scheda video dedicata per questo gioco in Impostazioni > Schermo > Grafica.",
					"Durante il controllo il gioco usava «" + env.GpuName + "», la scheda video integrata."));
			}
		}

		if (activePowerScheme != null && activePowerScheme.Equals(PowerSaver, StringComparison.OrdinalIgnoreCase))
		{
			list.Add(new Recommendation("Accendi «Piano energetico al massimo» nel profilo.", "Il piano energetico attivo è «Risparmio di energia»."));
		}
		return list;
	}
}

/// <summary>Una voce dell'elenco «Scegli il gioco».</summary>
public sealed record GameChoice(string Exe, string Label, bool Saved, bool Running)
{
	// La casella della ComboBox del tema mostra ToString(): deve essere il nome leggibile.
	public override string ToString() => Label;
}

/// <summary>Elenco dei giochi da scegliere: profili salvati e programmi aperti con una finestra (sola lettura).</summary>
public static class GameChoices
{
	/// <summary>Finestre di Windows e programmi che non sono giochi: non compaiono nell'elenco.</summary>
	private static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"explorer", "ApplicationFrameHost", "TextInputHost", "SystemSettings", "ShellExperienceHost", "StartMenuExperienceHost",
		"SearchHost", "SearchApp", "LockApp", "Taskmgr", "TurboPC", "WindowsTerminal", "cmd", "powershell", "pwsh", "conhost",
		"mmc", "notepad", "CalculatorApp", "PhotosApp", "Microsoft.Photos", "msedge", "chrome", "firefox", "opera", "brave"
	};

	/// <summary>Toglie dai titoli i caratteri invisibili (alcuni giochi ne mettono decine tra una lettera e l'altra).</summary>
	public static string Clean(string? title) =>
		new string((title ?? "").Where((char c) => char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control)).ToArray()).Trim();

	public static List<GameChoice> Build(IEnumerable<GameProfile> saved, IEnumerable<(string Name, string Title)> windows)
	{
		var open = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var order = new List<string>();
		foreach ((string name, string title) in windows)
		{
			if (string.IsNullOrWhiteSpace(name) || NotGames.Contains(name) || GameCandidates.IsProtectedName(name) || open.ContainsKey(name))
			{
				continue;
			}
			open[name] = Clean(title);
			order.Add(name);
		}
		var list = new List<GameChoice>();
		foreach (GameProfile p in saved)
		{
			bool running = open.TryGetValue(p.Exe, out string? title);
			string name = string.IsNullOrWhiteSpace(title) ? (Clean(p.DisplayName) is { Length: > 0 } saved1 ? saved1 : p.Exe) : title!;
			list.Add(new GameChoice(p.Exe, name + " (" + p.Exe + ")  —  profilo salvato" + (running ? ", aperto adesso" : ""), true, running));
		}
		// Nell'ordine ricevuto: OpenWindows mette prima i programmi che usano più memoria, di solito il gioco.
		foreach (KeyValuePair<string, string> kv in order.Select((string n) => new KeyValuePair<string, string>(n, open[n])))
		{
			if (list.Any((GameChoice c) => c.Exe.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}
			string title = string.IsNullOrWhiteSpace(kv.Value) ? kv.Key : kv.Value;
			list.Add(new GameChoice(kv.Key, title + " (" + kv.Key + ")  —  aperto adesso", false, true));
		}
		// Prima i profili con il gioco aperto, poi gli altri aperti, poi i profili salvati.
		return list.OrderByDescending((GameChoice c) => c.Saved && c.Running).ThenByDescending((GameChoice c) => c.Running).ToList();
	}

	/// <summary>
	/// Il gioco da scegliere da solo, solo se non ci sono dubbi: un profilo salvato con il gioco aperto, l'unico programma aperto,
	/// oppure (nessun programma aperto) l'unico profilo salvato. Altrimenti null: sceglie l'utente.
	/// </summary>
	public static GameChoice? AutoPick(IReadOnlyList<GameChoice> list)
	{
		GameChoice? savedRunning = list.FirstOrDefault((GameChoice c) => c.Saved && c.Running);
		if (savedRunning != null)
		{
			return savedRunning;
		}
		List<GameChoice> running = list.Where((GameChoice c) => c.Running).ToList();
		if (running.Count == 1)
		{
			return running[0];
		}
		List<GameChoice> saved = list.Where((GameChoice c) => c.Saved).ToList();
		return running.Count == 0 && saved.Count == 1 ? saved[0] : null;
	}

	/// <summary>Programmi aperti con una finestra visibile (nome del processo e titolo della finestra).</summary>
	public static List<(string Name, string Title)> OpenWindows()
	{
		var list = new List<(string Name, string Title, long Memory)>();
		int session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
		foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
		{
			try
			{
				if (p.SessionId == session && p.MainWindowHandle != 0 && p.MainWindowTitle.Length > 0)
				{
					list.Add((p.ProcessName, p.MainWindowTitle, p.WorkingSet64));
				}
			}
			catch
			{
			}
			finally
			{
				p.Dispose();
			}
		}
		// Prima i programmi che usano più memoria: un gioco aperto finisce quasi sempre in cima.
		return list.OrderByDescending(x => x.Memory).Select(x => (x.Name, x.Title)).ToList();
	}
}
