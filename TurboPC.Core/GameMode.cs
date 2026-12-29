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

/// <summary>
/// Cosa la modalità gioco ha cambiato, salvato su disco PRIMA di cambiarlo: così si può sempre rimettere tutto com'era.
/// Durante il ripristino ogni operazione riuscita viene tolta, quindi restano solo quelle ancora da fare.
/// </summary>
public sealed class GameModeState
{
	public DateTime Since { get; set; }

	/// <summary>Ora di accensione del PC: se al riavvio di TurboPC è diversa, il PC è stato riavviato.</summary>
	public DateTime BootTime { get; set; }

	/// <summary>Piano energetico da rimettere (null = niente da rimettere).</summary>
	public string? PreviousPowerScheme { get; set; }

	/// <summary>Gli aggiornamenti di Windows sono in pausa per la modalità gioco e la pausa va tolta.</summary>
	public bool PausedUpdates { get; set; }

	/// <summary>Valori di «Sospendi aggiornamenti» prima della modalità gioco (null = non c'era).</summary>
	public Dictionary<string, string?> PreviousPause { get; set; } = new Dictionary<string, string?>();

	/// <summary>Programmi chiusi (percorso dell'exe), da riaprire alla fine. Si svuota prima di riaprirli, così non si riaprono due volte.</summary>
	public List<string> Closed { get; set; } = new List<string>();

	/// <summary>Scheda video scelta per il gioco, da rimettere com'era (null = niente da rimettere).</summary>
	public GpuPreferenceChange? GpuPreference { get; set; }

	/// <summary>Frequenza dello schermo da rimettere (null = niente da rimettere).</summary>
	public RefreshChange? Refresh { get; set; }

	/// <summary>È stata chiesta la disattivazione ma qualcosa non è tornato com'era: serve «Riprova ripristino».</summary>
	public bool RestoreIncomplete { get; set; }
}

/// <summary>Le scelte dell'utente usate dalla modalità gioco.</summary>
public sealed record GameModeOptions(bool Power, bool PauseUpdates, bool BoostRam, bool Reopen)
{
	/// <summary>Percorso dell'exe del gioco a cui assegnare la scheda video dedicata (null = non toccare). Solo dai profili.</summary>
	public string? HighPerformanceGpuFor { get; init; }

	/// <summary>Porta lo schermo principale alla frequenza più alta per la risoluzione attuale. Solo dai profili.</summary>
	public bool MaxRefresh { get; init; }
}

/// <summary>Preferenza grafica di Windows cambiata per un gioco: com'era e cosa è stato scritto.</summary>
public sealed class GpuPreferenceChange
{
	public string ExePath { get; set; } = "";

	/// <summary>Valore di prima (null = non c'era).</summary>
	public string? Previous { get; set; }

	public string Written { get; set; } = "";
}

/// <summary>Frequenza dello schermo cambiata: com'era e cosa è stato impostato.</summary>
public sealed class RefreshChange
{
	public string Device { get; set; } = "";

	public int Width { get; set; }

	public int Height { get; set; }

	public int PreviousHz { get; set; }

	public int NewHz { get; set; }
}

/// <summary>Modalità attuale di uno schermo.</summary>
public sealed record DisplayModeInfo(string Device, int Width, int Height, int Hz, int MaxHz);

/// <summary>
/// Tutto quello che la modalità gioco fa sul PC (file di stato, powercfg, registro, programmi, RAM, cronologia).
/// Nei test viene sostituito da una simulazione, così non si tocca niente di reale.
/// </summary>
public interface IGameModeSystem
{
	DateTime BootTime { get; }

	GameModeOptions Options { get; }

	/// <summary>Contenuto del file di stato, o null se non c'è.</summary>
	string? ReadState();

	/// <summary>Scrive il file di stato (null = lo elimina). Falso se non riesce.</summary>
	bool WriteState(string? json);

	/// <summary>Piano energetico attivo, o null se non si legge.</summary>
	string? GetActivePowerScheme();

	bool SetActivePowerScheme(string guid);

	/// <summary>Attiva il piano più veloce disponibile e ne restituisce il nome; null se non è cambiato niente.</summary>
	string? ActivateFastestPowerScheme();

	string? GetPauseValue(string name);

	void SetPauseValue(string name, string value);

	void DeletePauseValue(string name);

	/// <summary>Se non è null, la modalità gioco non si può attivare adesso e questo è il motivo.</summary>
	string? Blocked => null;

	/// <summary>Preferenza grafica di Windows per un programma, o null se non c'è.</summary>
	string? GetGpuPreference(string exePath);

	/// <summary>Scrive la preferenza (null = la elimina).</summary>
	void SetGpuPreference(string exePath, string? value);

	/// <summary>Schermo principale, o un altro per nome. Null se non si legge.</summary>
	DisplayModeInfo? GetDisplayMode(string? device = null);

	/// <summary>Cambia la frequenza fino al riavvio del PC (non la salva nelle impostazioni di Windows).</summary>
	bool SetRefresh(string device, int width, int height, int hz);

	/// <summary>Programmi da chiudere aperti adesso, già filtrati. names = null: quelli scelti nelle impostazioni.</summary>
	List<GameCandidate> RunningToClose(IReadOnlyCollection<string>? names = null);

	CloseResult Close(GameCandidate program);

	bool Start(string exePath);

	long BoostRam();

	void Log(string text);
}

/// <summary>
/// Modalità gioco: con un clic piano energetico al massimo, aggiornamenti di Windows in pausa,
/// RAM liberata e chiusura dei programmi scelti dall'utente. Alla fine rimette tutto com'era.
/// </summary>
public static class GameMode
{
	internal static readonly string[] PauseValues =
	{
		"PauseUpdatesStartTime", "PauseUpdatesExpiryTime",
		"PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime",
		"PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime"
	};

	/// <summary>Le azioni vere sul PC. I test la sostituiscono con una simulazione.</summary>
	public static IGameModeSystem Sys { get; set; } = new WindowsGameModeSystem();

	public static GameModeState? State { get; private set; }

	public static bool IsActive => State != null;

	/// <summary>La disattivazione non è riuscita del tutto: va mostrato «Riprova ripristino».</summary>
	public static bool RestorePending => State?.RestoreIncomplete == true;

	/// <summary>Cosa resta da rimettere com'era, in parole semplici.</summary>
	public static string PendingText
	{
		get
		{
			GameModeState? st = State;
			if (st == null)
			{
				return "";
			}
			var left = new List<string>();
			if (st.PreviousPowerScheme != null)
			{
				left.Add("piano energetico di prima");
			}
			if (st.PausedUpdates)
			{
				left.Add("ripresa degli aggiornamenti di Windows");
			}
			if (st.GpuPreference != null)
			{
				left.Add("scheda video scelta per il gioco");
			}
			if (st.Refresh != null)
			{
				left.Add("frequenza dello schermo");
			}
			return string.Join(" e ", left);
		}
	}

	public static event Action? Changed;

	/// <summary>Solo per i test: dimentica lo stato in memoria.</summary>
	public static void ResetForTests()
	{
		State = null;
	}

	/// <summary>
	/// All'avvio di TurboPC: se la modalità gioco era attiva e nel frattempo il PC è stato riavviato
	/// (o TurboPC si era chiuso male), rimette subito tutto com'era. Restituisce il riepilogo, o null.
	/// </summary>
	public static async Task<string?> LoadAsync()
	{
		try
		{
			string? json = Sys.ReadState();
			State = json == null ? null : JsonSerializer.Deserialize<GameModeState>(json);
		}
		catch
		{
			State = null;
		}
		if (State == null)
		{
			return null;
		}
		// Stessa accensione del PC (per esempio TurboPC si è appena aggiornato): la modalità gioco resta attiva
		// (o resta in attesa di «Riprova ripristino»).
		if (Math.Abs((State.BootTime - Sys.BootTime).TotalMinutes) < 2.0)
		{
			Changed?.Invoke();
			return null;
		}
		return await DeactivateAsync(reopen: false);
	}

	private static bool Save()
	{
		try
		{
			return Sys.WriteState(State == null ? null : JsonSerializer.Serialize(State));
		}
		catch
		{
			return false;
		}
	}

	/// <summary>Programmi della lista dell'utente aperti in questo momento. Passano dal filtro di sicurezza:
	/// un programma protetto (Windows, driver, periferiche, ventole, antivirus…) non viene mai chiuso, anche se era stato scelto.</summary>
	public static List<GameCandidate> RunningToClose(IReadOnlyCollection<string>? names = null)
	{
		return Sys.RunningToClose(names);
	}

	/// <summary>Attiva la modalità gioco. Restituisce il riepilogo di cosa è stato fatto.</summary>
	/// <param name="options">Scelte da usare (null = impostazioni della modalità gioco); un profilo per gioco passa le sue.</param>
	/// <param name="closeNames">Programmi da chiudere (null = quelli scelti nelle impostazioni). Passano sempre dal filtro di sicurezza.</param>
	public static Task<string> ActivateAsync(GameModeOptions? options = null, IReadOnlyCollection<string>? closeNames = null)
	{
		return Task.Run(() => Activate(options, closeNames));
	}

	public static string Activate(GameModeOptions? options = null, IReadOnlyCollection<string>? closeNames = null)
	{
		if (State != null)
		{
			return RestorePending ? "prima va completato il ripristino precedente (" + PendingText + ")" : "la modalità gioco è già attiva";
		}
		if (Sys.Blocked is string why)
		{
			return "non attivata: " + why;
		}
		GameModeOptions o = options ?? Sys.Options;
		var done = new List<string>();
		var failed = new List<string>();
		State = new GameModeState { Since = DateTime.Now, BootTime = Sys.BootTime };
		if (!Save())
		{
			// Senza lo stato su disco non si potrebbe rimettere tutto com'era: non si cambia niente.
			State = null;
			return "non attivata: TurboPC non riesce a salvare i suoi dati, quindi non ha cambiato niente";
		}

		if (o.Power)
		{
			ApplyPower(done, failed);
		}
		if (o.PauseUpdates)
		{
			ApplyPause(done, failed);
		}
		if (!string.IsNullOrEmpty(o.HighPerformanceGpuFor))
		{
			ApplyGpuPreference(o.HighPerformanceGpuFor, done, failed);
		}
		if (o.MaxRefresh)
		{
			ApplyRefresh(done, failed);
		}
		CloseChosen(o, closeNames, done, failed);

		if (o.BoostRam)
		{
			try
			{
				done.Add("liberati " + Fmt.Bytes(Sys.BoostRam()) + " di RAM");
			}
			catch
			{
			}
		}

		string text = Summary(done, failed);
		Sys.Log("Attivata: " + text);
		Changed?.Invoke();
		return text;
	}

	private static void ApplyPower(List<string> done, List<string> failed)
	{
		GameModeState st = State!;
		string? previous;
		try
		{
			previous = Sys.GetActivePowerScheme();
		}
		catch
		{
			previous = null;
		}
		if (previous == null)
		{
			failed.Add("piano energetico (non si legge quello attuale, quindi non è stato cambiato)");
			return;
		}
		st.PreviousPowerScheme = previous;
		if (!Save())
		{
			st.PreviousPowerScheme = null;
			failed.Add("piano energetico (stato non salvato, quindi non è stato cambiato)");
			return;
		}
		string? name = null;
		try
		{
			name = Sys.ActivateFastestPowerScheme();
		}
		catch
		{
		}
		if (name == null)
		{
			st.PreviousPowerScheme = null;
			Save();
			failed.Add("piano energetico");
			return;
		}
		done.Add("piano «" + name + "»");
	}

	private static void ApplyPause(List<string> done, List<string> failed)
	{
		GameModeState st = State!;
		try
		{
			string? expiry = Sys.GetPauseValue("PauseUpdatesExpiryTime");
			if (expiry != null && DateTime.TryParse(expiry, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime until) && until > DateTime.UtcNow)
			{
				done.Add("aggiornamenti di Windows già in pausa"); // l'utente li aveva già sospesi: non si tocca niente
				return;
			}
			var previous = new Dictionary<string, string?>();
			foreach (string name in PauseValues)
			{
				previous[name] = Sys.GetPauseValue(name);
			}
			st.PreviousPause = previous;
			st.PausedUpdates = true;
		}
		catch
		{
			failed.Add("pausa degli aggiornamenti (valori attuali non leggibili)");
			return;
		}
		if (!Save())
		{
			st.PausedUpdates = false;
			st.PreviousPause = new Dictionary<string, string?>();
			failed.Add("pausa degli aggiornamenti (stato non salvato, quindi non è stata messa)");
			return;
		}
		string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
		string end = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
		try
		{
			Sys.SetPauseValue("PauseUpdatesStartTime", now);
			Sys.SetPauseValue("PauseUpdatesExpiryTime", end);
			Sys.SetPauseValue("PauseFeatureUpdatesStartTime", now);
			Sys.SetPauseValue("PauseFeatureUpdatesEndTime", end);
			Sys.SetPauseValue("PauseQualityUpdatesStartTime", now);
			Sys.SetPauseValue("PauseQualityUpdatesEndTime", end);
			done.Add("aggiornamenti di Windows in pausa");
		}
		catch
		{
			// Scrittura non riuscita (di solito mancano i permessi): rimette quel poco che è stato scritto.
			// Se nemmeno questo riesce, lo stato resta e la pausa verrà tolta alla disattivazione.
			if (TryRestorePause(st))
			{
				st.PausedUpdates = false;
				st.PreviousPause = new Dictionary<string, string?>();
			}
			Save();
			failed.Add("pausa degli aggiornamenti");
		}
	}

	/// <summary>Il valore di Windows può contenere altre opzioni («SwapEffectUpgradeEnable=1;GpuPreference=1;»): cambia solo quella che serve.</summary>
	public static string WithHighPerformanceGpu(string? current)
	{
		IEnumerable<string> others = (current ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select((string x) => x.Trim()).Where((string x) => x.Length > 0 && !x.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase));
		return string.Concat(others.Append("GpuPreference=2").Select((string x) => x + ";"));
	}

	private static void ApplyGpuPreference(string exePath, List<string> done, List<string> failed)
	{
		if (GameCandidates.IsProtectedName(Path.GetFileNameWithoutExtension(exePath)))
		{
			failed.Add("scheda video (programma protetto: le sue impostazioni non si toccano)");
			return;
		}
		GameModeState st = State!;
		try
		{
			string? previous = Sys.GetGpuPreference(exePath);
			if (previous != null && Regex.IsMatch(previous, "GpuPreference=2(;|$)", RegexOptions.IgnoreCase))
			{
				done.Add("scheda video dedicata già scelta per il gioco");
				return;
			}
			st.GpuPreference = new GpuPreferenceChange { ExePath = exePath, Previous = previous, Written = WithHighPerformanceGpu(previous) };
		}
		catch
		{
			failed.Add("scheda video (impostazione attuale non leggibile, quindi non è stata cambiata)");
			return;
		}
		if (!Save())
		{
			st.GpuPreference = null;
			failed.Add("scheda video (stato non salvato, quindi non è stata cambiata)");
			return;
		}
		try
		{
			Sys.SetGpuPreference(exePath, st.GpuPreference.Written);
			done.Add("scheda video dedicata per il gioco (dal prossimo avvio del gioco)");
		}
		catch
		{
			if (TryRestoreGpuPreference(st))
			{
				Save();
			}
			failed.Add("scheda video");
		}
	}

	private static void ApplyRefresh(List<string> done, List<string> failed)
	{
		GameModeState st = State!;
		DisplayModeInfo? d;
		try
		{
			d = Sys.GetDisplayMode();
		}
		catch
		{
			d = null;
		}
		if (d == null)
		{
			failed.Add("frequenza dello schermo (non si legge quella attuale, quindi non è stata cambiata)");
			return;
		}
		if (d.MaxHz < d.Hz + ProfileAdvisor.MinRefreshGapHz)
		{
			done.Add("schermo già alla frequenza massima (" + d.Hz + " Hz)");
			return;
		}
		st.Refresh = new RefreshChange { Device = d.Device, Width = d.Width, Height = d.Height, PreviousHz = d.Hz, NewHz = d.MaxHz };
		if (!Save())
		{
			st.Refresh = null;
			failed.Add("frequenza dello schermo (stato non salvato, quindi non è stata cambiata)");
			return;
		}
		bool ok;
		try
		{
			ok = Sys.SetRefresh(d.Device, d.Width, d.Height, d.MaxHz);
		}
		catch
		{
			ok = false;
		}
		if (ok)
		{
			done.Add("schermo a " + d.MaxHz + " Hz (era " + d.Hz + ")");
			return;
		}
		// Se Windows ha comunque cambiato qualcosa, TryRestoreRefresh lo rimette; altrimenti non c'è niente da fare.
		if (TryRestoreRefresh(st))
		{
			Save();
		}
		failed.Add("frequenza dello schermo");
	}

	/// <summary>Rimette la preferenza di prima, ma solo se c'è ancora quella scritta da TurboPC: una scelta fatta nel frattempo dall'utente resta.</summary>
	private static bool TryRestoreGpuPreference(GameModeState st)
	{
		GpuPreferenceChange c = st.GpuPreference!;
		try
		{
			if (string.Equals(Sys.GetGpuPreference(c.ExePath), c.Written, StringComparison.Ordinal))
			{
				Sys.SetGpuPreference(c.ExePath, c.Previous);
			}
			st.GpuPreference = null;
			return true;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>Rimette la frequenza di prima, ma solo se lo schermo è ancora come l'ha lasciato TurboPC (dopo un riavvio è già tornato da solo).</summary>
	private static bool TryRestoreRefresh(GameModeState st)
	{
		RefreshChange c = st.Refresh!;
		try
		{
			DisplayModeInfo? now = Sys.GetDisplayMode(c.Device);
			if (now != null && now.Hz == c.NewHz && now.Width == c.Width && now.Height == c.Height && !Sys.SetRefresh(c.Device, c.Width, c.Height, c.PreviousHz))
			{
				return false;
			}
			// Schermo scollegato (now == null): la modifica era temporanea, non resta niente da rimettere.
			st.Refresh = null;
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static void CloseChosen(GameModeOptions o, IReadOnlyCollection<string>? closeNames, List<string> done, List<string> failed)
	{
		GameModeState st = State!;
		List<GameCandidate> list;
		try
		{
			list = Sys.RunningToClose(closeNames);
		}
		catch
		{
			return;
		}
		int closed = 0;
		var leftOpen = new List<string>();
		foreach (GameCandidate p in list)
		{
			// Il percorso va salvato PRIMA di chiudere, così il programma si può riaprire anche se TurboPC si interrompe.
			bool remember = o.Reopen && p.Path != null && !st.Closed.Contains(p.Path, StringComparer.OrdinalIgnoreCase);
			if (remember)
			{
				st.Closed.Add(p.Path!);
				if (!Save())
				{
					st.Closed.Remove(p.Path!);
					failed.Add("chiusura di " + p.DisplayName + " (stato non salvato)");
					continue;
				}
			}
			CloseResult r;
			try
			{
				r = Sys.Close(p);
			}
			catch
			{
				r = CloseResult.DidNotClose;
			}
			if (r == CloseResult.Closed)
			{
				closed++;
				continue;
			}
			if (remember)
			{
				st.Closed.Remove(p.Path!);
				Save();
			}
			switch (r)
			{
			case CloseResult.AsksToSave:
				leftOpen.Add(p.DisplayName + " (chiede di salvare)");
				break;
			case CloseResult.DidNotClose:
				leftOpen.Add(p.DisplayName + " (non si è chiuso da solo)");
				break;
			case CloseResult.Protected:
				leftOpen.Add(p.DisplayName + " (protetto)");
				break;
			}
		}
		if (closed > 0)
		{
			done.Add(closed == 1 ? "1 programma chiuso" : closed + " programmi chiusi");
		}
		if (leftOpen.Count > 0)
		{
			done.Add("lasciati aperti: " + string.Join(", ", leftOpen));
		}
	}

	/// <summary>Disattiva la modalità gioco e rimette tutto com'era (o riprova le parti rimaste in sospeso).</summary>
	public static Task<string> DeactivateAsync(bool reopen = true)
	{
		return Task.Run(() => Deactivate(reopen));
	}

	public static string Deactivate(bool reopen = true)
	{
		GameModeState? st = State;
		if (st == null)
		{
			return "";
		}
		bool retry = st.RestoreIncomplete;
		var done = new List<string>();
		var failed = new List<string>();
		if (st.PreviousPowerScheme != null)
		{
			bool ok;
			try
			{
				ok = Sys.SetActivePowerScheme(st.PreviousPowerScheme);
			}
			catch
			{
				ok = false;
			}
			if (ok)
			{
				st.PreviousPowerScheme = null; // riuscito: non si ripete
				done.Add("piano energetico di prima");
			}
			else
			{
				failed.Add("piano energetico");
			}
		}
		if (st.PausedUpdates)
		{
			if (TryRestorePause(st))
			{
				st.PausedUpdates = false; // riuscito: non si ripete
				st.PreviousPause = new Dictionary<string, string?>();
				done.Add("aggiornamenti di Windows ripresi");
			}
			else
			{
				failed.Add("ripresa degli aggiornamenti");
			}
		}
		if (st.GpuPreference != null)
		{
			(TryRestoreGpuPreference(st) ? done : failed).Add("scheda video del gioco com'era prima");
		}
		if (st.Refresh != null)
		{
			(TryRestoreRefresh(st) ? done : failed).Add("frequenza dello schermo di prima");
		}

		// I programmi si riaprono una volta sola: l'elenco si svuota e si salva prima di riaprirli.
		List<string> toReopen = st.Closed.ToList();
		st.Closed.Clear();
		Save();
		// L'elenco contiene programmi solo se all'attivazione «riapri» era acceso (impostazioni o profilo).
		if (reopen && toReopen.Count > 0)
		{
			int n = 0;
			foreach (string path in toReopen)
			{
				try
				{
					if (Sys.Start(path))
					{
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
			if (n < toReopen.Count)
			{
				failed.Add(toReopen.Count - n == 1 ? "riapertura di 1 programma" : "riapertura di " + (toReopen.Count - n) + " programmi");
			}
		}

		string text;
		if (st.PreviousPowerScheme == null && !st.PausedUpdates && st.GpuPreference == null && st.Refresh == null)
		{
			State = null;
			if (!Save())
			{
				failed.Add("eliminazione dei dati della modalità gioco");
			}
			text = Summary(done, failed);
			Sys.Log((retry ? "Ripristino completato: " : reopen ? "Disattivata: " : "Disattivata allo spegnimento o al riavvio del PC: ") + text);
		}
		else
		{
			// Qualcosa non è tornato com'era: lo stato resta, con solo le operazioni ancora da fare.
			st.RestoreIncomplete = true;
			Save();
			text = "ripristino incompleto: " + Summary(done, failed) + ". Premi «Riprova ripristino»";
			Sys.Log("Ripristino incompleto: manca " + PendingText);
		}
		Changed?.Invoke();
		return text;
	}

	private static string Summary(List<string> done, List<string> failed)
	{
		string text = done.Count > 0 ? string.Join(", ", done) : "nessuna modifica";
		if (failed.Count > 0)
		{
			text += ". Non riuscito: " + string.Join(", ", failed);
		}
		return text;
	}

	/// <summary>Rimette i valori di «Sospendi aggiornamenti» com'erano. Vero se tutti sono stati rimessi.</summary>
	private static bool TryRestorePause(GameModeState st)
	{
		bool ok = true;
		foreach (string name in PauseValues)
		{
			try
			{
				if (st.PreviousPause.TryGetValue(name, out string? old) && old != null)
				{
					Sys.SetPauseValue(name, old);
				}
				else
				{
					Sys.DeletePauseValue(name);
				}
			}
			catch
			{
				ok = false;
			}
		}
		return ok;
	}
}

/// <summary>Le azioni vere della modalità gioco su Windows.</summary>
public sealed class WindowsGameModeSystem : IGameModeSystem
{
	private const string UxSettings = "SOFTWARE\\Microsoft\\WindowsUpdate\\UX\\Settings";

	private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

	private static readonly Regex GuidRx = new Regex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

	private static string FilePath => Path.Combine(History.DataDir, "modalita-gioco.json");

	public DateTime BootTime => DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);

	public GameModeOptions Options
	{
		get
		{
			AppSettings s = AppSettings.Current;
			return new GameModeOptions(s.GamePower, s.GamePauseUpdates, s.GameBoostRam, s.GameReopen);
		}
	}

	public string? ReadState()
	{
		return File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;
	}

	public bool WriteState(string? json)
	{
		try
		{
			if (json == null)
			{
				File.Delete(FilePath);
			}
			else
			{
				// Prima in un file temporaneo, poi al suo posto: un'interruzione non lascia mai un file a metà.
				string tmp = FilePath + ".tmp";
				File.WriteAllText(tmp, json);
				File.Move(tmp, FilePath, overwrite: true);
			}
			return true;
		}
		catch
		{
			return false;
		}
	}

	public string? GetActivePowerScheme()
	{
		(int ExitCode, string Output) r = Cmd.Run("powercfg.exe", "/getactivescheme");
		Match m = GuidRx.Match(r.Output);
		return r.ExitCode == 0 && m.Success ? m.Value : null;
	}

	public bool SetActivePowerScheme(string guid)
	{
		return GuidRx.IsMatch(guid) && Cmd.Run("powercfg.exe", "/setactive " + guid).ExitCode == 0;
	}

	public string? ActivateFastestPowerScheme()
	{
		try
		{
			PowerPlans.ActivateUltimate();
			return "Prestazioni eccellenti";
		}
		catch
		{
			return Cmd.Run("powercfg.exe", "/setactive " + HighPerformance).ExitCode == 0 ? "Prestazioni elevate" : null;
		}
	}

	public string? GetPauseValue(string name)
	{
		return RegUtil.Get(RegistryHive.LocalMachine, UxSettings, name) as string;
	}

	public void SetPauseValue(string name, string value)
	{
		RegUtil.Set(RegistryHive.LocalMachine, UxSettings, name, value, RegistryValueKind.String);
	}

	public void DeletePauseValue(string name)
	{
		RegUtil.Delete(RegistryHive.LocalMachine, UxSettings, name);
	}

	private const string GpuPreferences = "Software\\Microsoft\\DirectX\\UserGpuPreferences";

	/// <summary>La copia di collaudo ha uno stato suo: non deve sovrapporsi alla modalità gioco già attiva nella versione in uso.</summary>
	public string? Blocked => TestMode.Active && File.Exists(Path.Combine(History.RealDataDir, "modalita-gioco.json")) ? "la modalità gioco è già attiva nella versione di TurboPC che usi di solito" : null;

	public string? GetGpuPreference(string exePath)
	{
		return RegUtil.Get(RegistryHive.CurrentUser, GpuPreferences, exePath) as string;
	}

	public void SetGpuPreference(string exePath, string? value)
	{
		if (value == null)
		{
			RegUtil.Delete(RegistryHive.CurrentUser, GpuPreferences, exePath);
		}
		else
		{
			RegUtil.Set(RegistryHive.CurrentUser, GpuPreferences, exePath, value, RegistryValueKind.String);
		}
	}

	public DisplayModeInfo? GetDisplayMode(string? device = null) => Display.Mode(device);

	public bool SetRefresh(string device, int width, int height, int hz) => Display.SetRefresh(device, width, height, hz);

	public List<GameCandidate> RunningToClose(IReadOnlyCollection<string>? names = null)
	{
		HashSet<string> wanted = new HashSet<string>(names ?? AppSettings.Current.GameCloseList, StringComparer.OrdinalIgnoreCase);
		if (wanted.Count == 0)
		{
			return new List<GameCandidate>();
		}
		List<GameCandidate> all = GameCandidates.Load();
		if (names == null)
		{
			// Solo per le scelte generali: toglie quelle protette fatte con versioni vecchie.
			// Con un profilo le impostazioni generali non si toccano; l'elenco «all» è già solo di programmi chiudibili.
			GameCandidates.RemoveProtectedChoices(all);
		}
		return all.Where((GameCandidate p) => wanted.Contains(p.Name) && !GameCandidates.IsProtectedName(p.Name)).ToList();
	}

	public CloseResult Close(GameCandidate program)
	{
		return new ProgramCloser(new WindowsProcessOps()).Close(program);
	}

	public bool Start(string exePath)
	{
		if (!File.Exists(exePath))
		{
			return false;
		}
		// Tramite Esplora file: così il programma riparte come prima, senza i permessi di amministratore di TurboPC.
		Process.Start(new ProcessStartInfo("explorer.exe", "\"" + exePath + "\"") { UseShellExecute = false })?.Dispose();
		return true;
	}

	public long BoostRam()
	{
		return MemoryBooster.Boost();
	}

	public void Log(string text)
	{
		History.Add("Modalità gioco", text);
	}
}
