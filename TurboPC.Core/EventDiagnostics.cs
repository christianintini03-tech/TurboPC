using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;

namespace TurboPC.Core;

public enum DiagSeverity
{
	Grave,
	Attenzione,
	Info,
	Innocuo
}

public class DiagFinding
{
	public DiagSeverity Severity { get; set; }

	public string Icon { get; set; } = "\ue7ba";

	public string Title { get; set; } = "";

	public string Meaning { get; set; } = "";

	public string Cause { get; set; } = "";

	public List<string> Details { get; } = new List<string>();

	public List<ActionItem> Fixes { get; } = new List<ActionItem>();

	public int Count { get; set; }

	public DateTime First { get; set; }

	public DateTime Last { get; set; }

	public string Sample { get; set; } = "";

	public string Source { get; set; } = "";

	public string Key { get; set; } = "";

	public string SeverityText => Severity switch
	{
		DiagSeverity.Grave => "Grave",
		DiagSeverity.Attenzione => "Da controllare",
		DiagSeverity.Info => "Informativo",
		_ => "Innocuo",
	};

	public Brush SeverityBrush => Severity switch
	{
		DiagSeverity.Grave => Palette.Danger,
		DiagSeverity.Attenzione => Palette.Warn,
		DiagSeverity.Info => Palette.Accent,
		_ => Palette.Ok,
	};

	public string WhenText => (Count == 1 ? "1 volta" : $"{Count:N0} volte") + "  •  ultima " + Last.ToString("dd/MM/yyyy 'alle' HH:mm", CultureInfo.GetCultureInfo("it-IT")) + (Count > 1 ? "  •  prima " + First.ToString("dd/MM", CultureInfo.GetCultureInfo("it-IT")) : "");

	public string DetailsText => string.Join("\n", Details.Select((string d) => "• " + d));

	public bool HasDetails => Details.Count > 0;

	public bool HasCause => Cause.Length > 0;

	public bool HasFixes => Fixes.Count > 0;

	public bool HasSample => Sample.Length > 0;

	public string TechText => (Source.Length > 0 ? Source + "\n\n" : "") + Sample;
}

public class DiagReport
{
	public List<DiagFinding> Findings { get; } = new List<DiagFinding>();

	public int Scanned { get; set; }

	/// <summary>Registri che non si sono potuti leggere: senza di loro «nessun problema» non si può dire.</summary>
	public List<string> Unreadable { get; } = new List<string>();

	public int Days { get; set; }

	public bool Cancelled { get; set; }

	/// <summary>Quando è stata fatta la lettura.</summary>
	public DateTime At { get; set; }

	/// <summary>Conteggi di crash, spegnimenti ed errori hardware, dalla stessa lettura. Null se la lettura è stata interrotta.</summary>
	public StabilityReport? Stability { get; set; }

	public int Grave => Findings.Count((DiagFinding f) => f.Severity == DiagSeverity.Grave);

	public int Warn => Findings.Count((DiagFinding f) => f.Severity == DiagSeverity.Attenzione);

	public int Harmless => Findings.Where((DiagFinding f) => f.Severity == DiagSeverity.Innocuo).Sum((DiagFinding f) => f.Count);

	public string Verdict
	{
		get
		{
			if (Grave > 0)
			{
				return Grave == 1 ? "C'è un problema serio da risolvere" : $"Ci sono {Grave} problemi seri da risolvere";
			}
			if (Warn > 0)
			{
				return "Nessun problema grave, ma " + (Warn == 1 ? "c'è una cosa" : $"ci sono {Warn} cose") + " da tenere d'occhio";
			}
			return Unreadable.Count > 0 ? "I registri di Windows non sono leggibili del tutto: non posso dire come sta il PC" : "Il PC è in salute: nessun problema rilevante";
		}
	}
}

public static class EventDiagnostics
{
	private sealed class Acc
	{
		public int Count;

		public DateTime First = DateTime.MaxValue;

		public DateTime Last = DateTime.MinValue;

		public string Sample = "";

		public string Provider = "";

		public int Id;

		public int Flag;

		public string Key = "";

		public readonly Dictionary<string, int> Subs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

		public void Add(DateTime t, string? sub)
		{
			Count++;
			if (t < First)
			{
				First = t;
			}
			if (t > Last)
			{
				Last = t;
			}
			if (!string.IsNullOrWhiteSpace(sub))
			{
				Subs[sub] = Subs.GetValueOrDefault(sub) + 1;
			}
		}

		public IEnumerable<KeyValuePair<string, int>> TopSubs(int n)
		{
			return Subs.OrderByDescending((KeyValuePair<string, int> kv) => kv.Value).Take(n);
		}
	}

	private record StopCode(string Name, string Why, string Kind);

	private static readonly Dictionary<uint, StopCode> StopCodes = new Dictionary<uint, StopCode>
	{
		[0x0A] = new StopCode("IRQL_NOT_LESS_OR_EQUAL", "un driver ha usato la memoria in modo sbagliato (a volte la RAM)", "driver"),
		[0xD1] = new StopCode("DRIVER_IRQL_NOT_LESS_OR_EQUAL", "un driver difettoso, spesso quello di rete o Wi-Fi", "driver"),
		[0x1E] = new StopCode("KMODE_EXCEPTION_NOT_HANDLED", "un driver è andato in errore", "driver"),
		[0x7E] = new StopCode("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", "un driver è andato in errore", "driver"),
		[0x3B] = new StopCode("SYSTEM_SERVICE_EXCEPTION", "un driver o un file di sistema danneggiato", "driver"),
		[0xC2] = new StopCode("BAD_POOL_CALLER", "un driver ha gestito male la memoria", "driver"),
		[0x19] = new StopCode("BAD_POOL_HEADER", "un driver ha gestito male la memoria", "driver"),
		[0xC5] = new StopCode("DRIVER_CORRUPTED_EXPOOL", "un driver ha gestito male la memoria", "driver"),
		[0x9F] = new StopCode("DRIVER_POWER_STATE_FAILURE", "un driver non gestisce bene sospensione o risveglio", "driver"),
		[0xA0] = new StopCode("INTERNAL_POWER_ERROR", "un problema nella gestione dell'alimentazione", "driver"),
		[0x133] = new StopCode("DPC_WATCHDOG_VIOLATION", "un driver bloccato, spesso quello dell'SSD o il suo firmware", "driver"),
		[0x139] = new StopCode("KERNEL_SECURITY_CHECK_FAILURE", "un driver incompatibile o la RAM", "driver"),
		[0x50] = new StopCode("PAGE_FAULT_IN_NONPAGED_AREA", "RAM difettosa o un driver (anche antivirus)", "ram"),
		[0x1A] = new StopCode("MEMORY_MANAGEMENT", "molto spesso la RAM difettosa", "ram"),
		[0x7A] = new StopCode("KERNEL_DATA_INPAGE_ERROR", "il disco non è riuscito a leggere dati: disco o cavo", "disk"),
		[0x77] = new StopCode("KERNEL_STACK_INPAGE_ERROR", "il disco non è riuscito a leggere dati: disco o cavo", "disk"),
		[0x24] = new StopCode("NTFS_FILE_SYSTEM", "il file system del disco è danneggiato", "disk"),
		[0xEF] = new StopCode("CRITICAL_PROCESS_DIED", "un processo vitale di Windows si è chiuso: file di sistema o disco", "system"),
		[0x124] = new StopCode("WHEA_UNCORRECTABLE_ERROR", "un errore hardware: processore, overclock, temperatura o alimentatore", "hw"),
		[0x101] = new StopCode("CLOCK_WATCHDOG_TIMEOUT", "il processore ha smesso di rispondere: overclock, temperatura o BIOS", "hw"),
		[0x7F] = new StopCode("UNEXPECTED_KERNEL_MODE_TRAP", "un problema hardware o un overclock instabile", "hw"),
		[0x116] = new StopCode("VIDEO_TDR_FAILURE", "il driver della scheda video si è bloccato", "gpu"),
		[0x117] = new StopCode("VIDEO_TDR_TIMEOUT_DETECTED", "il driver della scheda video si è bloccato", "gpu"),
		[0x119] = new StopCode("VIDEO_SCHEDULER_INTERNAL_ERROR", "il driver della scheda video", "gpu"),
		[0x14F] = new StopCode("PDC_WATCHDOG_TIMEOUT", "un dispositivo non risponde durante la sospensione", "driver"),
		[0xE2] = new StopCode("MANUALLY_INITIATED_CRASH", "provocata apposta (tastiera o debug), non è un guasto", "none")
	};

	private static readonly Dictionary<string, string> Harmless = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["Microsoft-Windows-DistributedCOM"] = "Permessi DCOM (10016/10010): Windows li registra di continuo, Microsoft dice di ignorarli",
		["Microsoft-Windows-Security-SPP"] = "Servizio licenze di Windows: avvisi di routine",
		["Microsoft-Windows-Time-Service"] = "Sincronizzazione dell'ora non riuscita per un momento (di solito senza Internet)",
		["Microsoft-Windows-DeviceSetupManager"] = "Ricerca automatica di info sui dispositivi non riuscita",
		["Microsoft-Windows-User Device Registration"] = "Registrazione del PC su account aziendale/scolastico",
		["Microsoft-Windows-DNS-Client"] = "Un nome di sito non risolto per un momento (rete lenta o assente)",
		["Microsoft-Windows-Perflib"] = "Contatori delle prestazioni di qualche programma",
		["Microsoft-Windows-Kernel-EventTracing"] = "Registrazioni diagnostiche interne di Windows",
		["Microsoft-Windows-WMI"] = "Filtri WMI di qualche programma",
		["Microsoft-Windows-WLAN-AutoConfig"] = "Disconnessioni momentanee del Wi-Fi",
		["Microsoft-Windows-Winlogon"] = "Notifiche di accesso di Windows",
		["Microsoft-Windows-Store"] = "Microsoft Store: aggiornamenti app",
		["Microsoft-Windows-AppModel-Runtime"] = "App dello Store: avvisi di routine",
		["Microsoft-Windows-Search"] = "Indicizzazione della ricerca",
		["Microsoft-Windows-Bits-Client"] = "Download in background interrotti",
		["Microsoft-Windows-AAD"] = "Accesso con account Microsoft/aziendale",
		["NETLOGON"] = "PC aziendale lontano dalla rete dell'ufficio (normale quando lavori fuori sede)",
		["Microsoft-Windows-Windows Firewall With Advanced Security|2042"] = "Firewall: lettura della configurazione all'avvio",
		["VSS|13"] = "Copia shadow del volume: avviso all'avvio",
		["VSS|8193"] = "Copia shadow del volume: avviso di routine",
		[".NET Runtime|1022"] = "Profiler .NET di un software di sicurezza o monitoraggio",
		["Microsoft-Windows-Ntfs|137"] = "Gestore transazioni di un disco non avviato (senza conseguenze)",
		["Ntfs|137"] = "Gestore transazioni di un disco non avviato (senza conseguenze)"
	};

	private static readonly string[] GpuModules = new string[] { "nvwgf2um", "nvd3dum", "nvoglv", "nvlddmkm", "atiumd", "atidxx", "amdxc", "amdxx", "aticfx", "atio6axx", "igd10", "igd11", "igd12", "igdumd", "igxelpicd", "ig9icd", "ig75icd", "igc64" };

	/// <summary>Ultima lettura completa fatta da quando TurboPC è aperto (la usa anche il rapporto, senza rileggere tutto).</summary>
	public static DiagReport? Last { get; private set; }

	/// <summary>
	/// Legge una volta sola i registri «Sistema» e «Applicazioni» (sola lettura) e ne ricava sia i problemi spiegati sia i conteggi di stabilità.
	/// I problemi eliminati dall'elenco restano nei conteggi: quelli dicono cosa è successo davvero.
	/// </summary>
	public static DiagReport Analyze(int days, CancellationToken ct, Action<string>? progress = null)
	{
		DiagReport report = new DiagReport { Days = days, At = DateTime.Now };
		_dismissed = LoadDismissed();
		Dictionary<string, Acc> accs = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
		var stability = new List<StabilityEvent>();
		var since = new Dictionary<string, DateTime?>();
		long ms = (long)TimeSpan.FromDays(days).TotalMilliseconds;
		string xpath = $"*[System[(Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= {ms}]]]";
		foreach (string log in new string[] { "System", "Application" })
		{
			progress?.Invoke("Lettura del registro «" + (log == "System" ? "Sistema" : "Applicazioni") + "»…");
			try
			{
				DateTime oldest = StabilityReport.Oldest(log);
				using EventLogReader reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true });
				for (EventRecord rec = reader.ReadEvent(); rec != null; rec = reader.ReadEvent())
				{
					using (rec)
					{
						if (ct.IsCancellationRequested)
						{
							report.Cancelled = true;
							break;
						}
						report.Scanned++;
						if (report.Scanned % 1000 == 0)
						{
							progress?.Invoke($"Analizzati {report.Scanned:N0} eventi…");
						}
						if (StabilityReport.Of(rec.TimeCreated, rec.ProviderName ?? "", rec.Id, rec.Level ?? 4, (int i) => P(rec, i)) is StabilityEvent se)
						{
							stability.Add(se);
						}
						Classify(log, rec, accs);
					}
				}
				// Solo adesso: un registro letto a metà non deve sembrare «zero problemi».
				since[log] = oldest;
			}
			catch (Exception ex) when (!(ex is OperationCanceledException))
			{
				report.Unreadable.Add("Registro «" + (log == "System" ? "Sistema" : "Applicazioni") + "» non leggibile: " + ex.Message);
			}
			if (report.Cancelled)
			{
				break;
			}
		}
		Build(report, accs);
		if (!report.Cancelled)
		{
			report.Stability = StabilityReport.Build(stability, days, report.At, since.GetValueOrDefault("System"), since.GetValueOrDefault("Application"));
			Last = report;
		}
		return report;
	}

	private static string P(EventRecord r, int i)
	{
		try
		{
			return (r.Properties.Count > i) ? (Convert.ToString(r.Properties[i].Value, CultureInfo.InvariantCulture) ?? "").Trim() : "";
		}
		catch
		{
			return "";
		}
	}

	private static string Desc(EventRecord r)
	{
		try
		{
			string s = r.FormatDescription() ?? "";
			s = Regex.Replace(s.Trim(), "(\\r?\\n){3,}", "\n\n");
			return (s.Length > 1200) ? (s.Substring(0, 1200) + "…") : s;
		}
		catch
		{
			return "";
		}
	}

	private static void Classify(string log, EventRecord rec, Dictionary<string, Acc> accs)
	{
		string prov = rec.ProviderName ?? "";
		int id = rec.Id;
		int level = rec.Level ?? 4;
		DateTime time = rec.TimeCreated ?? DateTime.Now;
		string? key = null;
		string? sub = null;
		int flag = 0;
		switch (prov)
		{
		case "Microsoft-Windows-WER-SystemErrorReporting":
			if (id == 1001)
			{
				key = "bsod";
				sub = NormalizeCode(P(rec, 0).Split(' ', '(')[0]);
			}
			break;
		case "Microsoft-Windows-Kernel-Power":
			if (id == 41)
			{
				long.TryParse(P(rec, 0), out var bug);
				if (bug != 0)
				{
					key = "bsodkp";
					sub = NormalizeCode("0x" + bug.ToString("X"));
				}
				else
				{
					key = "power";
					long.TryParse(P(rec, 6), out var button);
					sub = (button != 0) ? "button" : "cut";
				}
			}
			break;
		case "EventLog":
			if (id == 6008)
			{
				key = "power6008";
			}
			break;
		case "disk":
		case "Disk":
			switch (id)
			{
			case 7:
				key = "disk"; sub = "Settori danneggiati sul disco (ID 7)"; flag = 1; break;
			case 11:
				key = "disk"; sub = "Errore del controller del disco (ID 11)"; flag = 1; break;
			case 51:
				key = "disk"; sub = "Errore durante il trasferimento di dati (ID 51)"; flag = 1; break;
			case 153:
				key = "disk"; sub = "Operazioni ripetute: il disco ha risposto in ritardo (ID 153)"; break;
			case 157:
				key = "disk"; sub = "Disco scollegato all'improvviso (ID 157)"; break;
			}
			break;
		case "Ntfs":
		case "Microsoft-Windows-Ntfs":
			if (id == 55 || ((id == 140 || id == 98) && level <= 2))
			{
				key = "disk";
				sub = "File system danneggiato (NTFS ID " + id + ")";
				flag = (id == 55) ? 1 : 0;
			}
			break;
		case "stornvme":
		case "storahci":
		case "iaStorA":
		case "iaStorAC":
		case "iaStorAVC":
		case "nvme":
			if (id == 129 || id == 11)
			{
				key = "disk";
				sub = "Il disco ha smesso di rispondere ed è stato reimpostato (" + prov + " ID " + id + ")";
			}
			break;
		case "Microsoft-Windows-WHEA-Logger":
			key = "whea";
			switch (id)
			{
			case 1: sub = "Errore hardware fatale"; flag = 1; break;
			case 18: sub = "Errore fatale del processore"; flag = 1; break;
			case 19: sub = "Errore del processore corretto in automatico"; break;
			case 17:
			case 47: sub = "Errore PCI Express corretto in automatico"; break;
			default: sub = "Errore hardware (ID " + id + ")"; flag = (level <= 2) ? 1 : 0; break;
			}
			break;
		case "Display":
			if (id == 4101)
			{
				key = "gpu";
				sub = "Il driver video ha smesso di rispondere ed è stato riavviato";
			}
			break;
		case "nvlddmkm":
		case "amdkmdag":
		case "amdkmdap":
		case "igfx":
		case "igfxn":
			if (level <= 2)
			{
				key = "gpu";
				sub = "Errore del driver " + prov + " (ID " + id + ")";
			}
			break;
		case "Application Error":
			if (id == 1000)
			{
				string app = P(rec, 0);
				key = "app|" + app;
				sub = P(rec, 3);
			}
			break;
		case "Application Hang":
			if (id == 1002)
			{
				string app = P(rec, 0);
				key = "app|" + app;
				sub = "(blocco)";
			}
			break;
		case ".NET Runtime":
			if (id == 1026)
			{
				Match m = Regex.Match(P(rec, 0), "(?:Application|Applicazione):\\s*(\\S+)");
				if (m.Success)
				{
					key = "app|" + m.Groups[1].Value;
					sub = "(.NET)";
				}
			}
			break;
		case "Service Control Manager":
			if (id is 7000 or 7001 or 7009 or 7011 or 7022 or 7023 or 7024 or 7031 or 7032 or 7034 or 7038 or 7043)
			{
				key = "svc";
				sub = P(rec, 0);
			}
			break;
		case "Microsoft-Windows-WindowsUpdateClient":
			if (id == 20)
			{
				key = "wu";
				string code = P(rec, 0);
				if (int.TryParse(code, out var ic))
				{
					code = "0x" + ic.ToString("X8");
				}
				string title = P(rec, 1);
				Match sm = Regex.Match(title, "^[0-9A-Z]{12}-(?:[0-9A-Z]{8}\\.)?(.+)$");
				if (sm.Success)
				{
					title = "App dello Store «" + sm.Groups[1].Value + "»";
					flag = (code == "0x80073D02") ? 0 : 1;
				}
				else
				{
					flag = title.Contains("Defender", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
				}
				sub = title + " — errore " + code;
			}
			break;
		case "Microsoft-Windows-Resource-Exhaustion-Detector":
			if (id == 2004)
			{
				key = "lowmem";
			}
			break;
		case "srv":
			if (id == 2013)
			{
				key = "lowdisk";
			}
			break;
		case "Microsoft-Windows-Kernel-PnP":
			if (id == 219)
			{
				key = "pnp";
				sub = P(rec, 1);
			}
			break;
		}
		if (key == null)
		{
			string withId = prov + "|" + id;
			if (Harmless.ContainsKey(withId) || Harmless.ContainsKey(prov))
			{
				key = "harmless";
				sub = Harmless.ContainsKey(withId) ? withId : prov;
			}
			else if (level <= 2)
			{
				key = "other|" + prov + "|" + id;
			}
			else
			{
				return;
			}
		}
		if (_dismissed.TryGetValue(DismissKey(key), out var hiddenUntil) && time <= hiddenUntil)
		{
			return;
		}
		if (!accs.TryGetValue(key, out var acc))
		{
			acc = new Acc { Provider = prov, Id = id, Key = DismissKey(key) };
			accs[key] = acc;
		}
		acc.Add(time, sub);
		acc.Flag = Math.Max(acc.Flag, flag);
		if (acc.Sample.Length == 0 && key != "harmless")
		{
			acc.Sample = Desc(rec);
		}
	}

	private static string NormalizeCode(string s)
	{
		s = s.Trim();
		if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(s.AsSpan(2), NumberStyles.HexNumber, null, out var v))
		{
			return "0x" + (v & 0x0FFFFFFF).ToString("X");
		}
		return s;
	}

	private static Dictionary<string, DateTime> _dismissed = new Dictionary<string, DateTime>();

	private static string DismissFile => Path.Combine(History.DataDir, "diagnosi-eliminati.json");

	private static string DismissKey(string key)
	{
		return key switch
		{
			"power6008" => "power",
			"bsodkp" => "bsod",
			_ => key,
		};
	}

	private static Dictionary<string, DateTime> LoadDismissed()
	{
		try
		{
			if (File.Exists(DismissFile))
			{
				return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(DismissFile)) ?? new Dictionary<string, DateTime>();
			}
		}
		catch
		{
		}
		return new Dictionary<string, DateTime>();
	}

	private static void SaveDismissed(Dictionary<string, DateTime> d)
	{
		try
		{
			File.WriteAllText(DismissFile, System.Text.Json.JsonSerializer.Serialize(d));
		}
		catch
		{
		}
	}

	public static int DismissedCount => LoadDismissed().Count;

	public static void Dismiss(DiagFinding f)
	{
		if (f.Key.Length == 0)
		{
			return;
		}
		Dictionary<string, DateTime> d = LoadDismissed();
		d[f.Key] = f.Last;
		SaveDismissed(d);
	}

	public static void RestoreDismissed()
	{
		try
		{
			File.Delete(DismissFile);
		}
		catch
		{
		}
	}

	public static async System.Threading.Tasks.Task<bool> ClearLogsAsync(Action<string> log)
	{
		string dir = Path.Combine(History.DataDir, "registro-eventi-backup", DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"));
		Directory.CreateDirectory(dir);
		bool ok = true;
		foreach (string name in new string[] { "System", "Application" })
		{
			string bak = Path.Combine(dir, name + ".evtx");
			log("Copia di sicurezza e svuotamento del registro «" + ((name == "System") ? "Sistema" : "Applicazioni") + "»…");
			(int code, string _) = await Cmd.RunAsync("wevtutil.exe", "cl " + name + " /bu:\"" + bak + "\"", log);
			ok &= code == 0;
		}
		RestoreDismissed();
		log(ok ? ("✔ Registro svuotato. La copia di sicurezza è in: " + dir) : "Alcuni registri non sono stati svuotati.");
		return ok;
	}

	private static DiagFinding From(Acc a, DiagSeverity sev, string icon, string title)
	{
		return new DiagFinding
		{
			Key = a.Key,
			Severity = sev,
			Icon = icon,
			Title = title,
			Count = a.Count,
			First = a.First,
			Last = a.Last,
			Sample = a.Sample,
			Source = $"Origine: {a.Provider}  •  ID evento: {a.Id}"
		};
	}

	private static Acc? Pick(Dictionary<string, Acc> accs, string k1, string k2)
	{
		accs.TryGetValue(k1, out var a);
		accs.TryGetValue(k2, out var b);
		if (a == null)
		{
			return b;
		}
		if (b == null)
		{
			return a;
		}
		Acc chosen = (a.Count >= b.Count) ? a : b;
		chosen.Last = (a.Last > b.Last) ? a.Last : b.Last;
		chosen.First = (a.First < b.First) ? a.First : b.First;
		return chosen;
	}

	private static void Build(DiagReport report, Dictionary<string, Acc> accs)
	{
		List<DiagFinding> list = report.Findings;
		Acc? bsod = Pick(accs, "bsod", "bsodkp");
		if (bsod != null)
		{
			DiagFinding f = From(bsod, DiagSeverity.Grave, "\ue7ba", "Schermate blu (il PC è andato in crash)");
			f.Meaning = "Windows si è fermato all'improvviso con un errore grave e si è riavviato. Il «codice di arresto» indica il tipo di guasto.";
			HashSet<string> kinds = new HashSet<string>();
			List<string> causes = new List<string>();
			foreach (KeyValuePair<string, int> kv in bsod.TopSubs(6))
			{
				string code = kv.Key;
				uint.TryParse(code.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? code.Substring(2) : code, NumberStyles.HexNumber, null, out var v);
				if (StopCodes.TryGetValue(v, out var sc))
				{
					kinds.Add(sc.Kind);
					f.Details.Add($"{sc.Name} ({code}) — {Times(kv.Value)}: {sc.Why}");
					causes.Add(sc.Why);
				}
				else
				{
					f.Details.Add($"Codice {code} — {Times(kv.Value)}");
				}
			}
			int dumps = CountMinidumps();
			if (dumps > 0)
			{
				f.Details.Add($"In C:\\Windows\\Minidump ci sono {dumps} file di crash: contengono il nome esatto del driver colpevole (si leggono con WinDbg o BlueScreenView).");
			}
			f.Cause = (causes.Count > 0) ? ("Probabilmente " + causes[0] + ".") : "Il codice non è tra quelli più comuni: cercalo online per capire la causa.";
			if (kinds.Contains("driver") || kinds.Contains("gpu") || kinds.Count == 0)
			{
				f.Fixes.Add(Fixes.OptionalDrivers());
				f.Fixes.Add(Fixes.DeviceManager());
			}
			if (kinds.Contains("ram") || kinds.Contains("hw") || kinds.Contains("driver"))
			{
				f.Fixes.Add(Fixes.MemoryTest());
			}
			if (kinds.Contains("disk"))
			{
				f.Fixes.Add(Fixes.Chkdsk());
				f.Fixes.Add(Fixes.DiskHealth());
			}
			f.Fixes.Add(Fixes.Sfc());
			if (dumps > 0)
			{
				f.Fixes.Add(Fixes.OpenFolder("Apri la cartella dei crash", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump")));
			}
			string top = bsod.TopSubs(1).Select((KeyValuePair<string, int> kv) => kv.Key).FirstOrDefault() ?? "";
			if (top.Length > 0)
			{
				f.Fixes.Add(Fixes.Search("Cerca il codice online", "schermata blu " + top + " " + (f.Details.FirstOrDefault()?.Split(' ')[0] ?? "")));
			}
			list.Add(f);
		}
		Acc? power = Pick(accs, "power", "power6008");
		if (power != null)
		{
			int button = power.Subs.GetValueOrDefault("button");
			DiagFinding f = From(power, (power.Count >= 2) ? DiagSeverity.Grave : DiagSeverity.Attenzione, "\ue7e8", "Spegnimenti improvvisi");
			f.Meaning = "Il PC si è spento o riavviato senza passare dalla normale procedura di arresto, e senza schermata blu.";
			if (button > 0)
			{
				f.Details.Add($"{Times(button, cap: true)} il PC è stato spento tenendo premuto il pulsante di accensione: di solito perché era bloccato.");
			}
			if (power.Count - button > 0)
			{
				f.Details.Add($"{Times(power.Count - button, cap: true)} la corrente è mancata di colpo (nessun pulsante premuto).");
			}
			f.Cause = (button > 0 && button >= power.Count - button) ? "Il PC si bloccava e lo hai spento a mano: la causa vera è il blocco (driver video, disco o surriscaldamento)." : "Interruzione di corrente, ciabatta o presa difettosa, alimentatore in difficoltà (o batteria nei portatili), surriscaldamento oppure problemi con l'avvio rapido di Windows.";
			f.Details.Add("Se è successo durante un blackout o staccando la spina, puoi ignorarlo.");
			f.Fixes.Add(Fixes.DisableFastStartup());
			f.Fixes.Add(Fixes.PowerOptions());
			f.Fixes.Add(Fixes.Reliability());
			list.Add(f);
		}
		if (accs.TryGetValue("disk", out var disk))
		{
			DiagFinding f = From(disk, (disk.Flag > 0) ? DiagSeverity.Grave : DiagSeverity.Attenzione, "\ueda2", "Errori del disco");
			f.Meaning = "Windows ha avuto difficoltà a leggere o scrivere sul disco.";
			foreach (KeyValuePair<string, int> kv in disk.TopSubs(6))
			{
				f.Details.Add($"{kv.Key} — {Times(kv.Value)}");
			}
			f.Cause = (disk.Flag > 0) ? "Il disco potrebbe essere danneggiato o vicino a guastarsi. FAI SUBITO UNA COPIA dei tuoi file importanti." : "Disco lento a rispondere: cavo SATA allentato, driver del controller o firmware dell'SSD da aggiornare, oppure disco che inizia a rovinarsi.";
			f.Fixes.Add(Fixes.DiskHealth());
			f.Fixes.Add(Fixes.Chkdsk());
			f.Fixes.Add(Fixes.OptionalDrivers());
			list.Add(f);
		}
		if (accs.TryGetValue("whea", out var whea))
		{
			bool onlyPcie = whea.Subs.Keys.All((string k) => k.Contains("PCI Express"));
			DiagFinding f = From(whea, (whea.Flag > 0) ? DiagSeverity.Grave : (onlyPcie ? DiagSeverity.Info : DiagSeverity.Attenzione), "\ue950", "Errori hardware (WHEA)");
			f.Meaning = "Il processore o la scheda madre hanno segnalato un errore hardware.";
			foreach (KeyValuePair<string, int> kv in whea.TopSubs(5))
			{
				f.Details.Add($"{kv.Key} — {Times(kv.Value)}");
			}
			f.Cause = onlyPcie ? "Errori PCI Express corretti: spesso dovuti al risparmio energetico del bus (ASPM) o a una scheda/SSD NVMe. Se il PC funziona bene non sono pericolosi; un aggiornamento del BIOS li risolve spesso." : "Overclock o profilo XMP/EXPO della RAM instabile, temperatura troppo alta, alimentatore insufficiente o BIOS vecchio.";
			f.Fixes.Add(Fixes.MemoryTest());
			f.Fixes.Add(Fixes.Search("Cerca aggiornamenti BIOS", "aggiornamento BIOS " + SystemModel()));
			list.Add(f);
		}
		if (accs.TryGetValue("gpu", out var gpu))
		{
			DiagFinding f = From(gpu, (gpu.Count >= 3) ? DiagSeverity.Attenzione : DiagSeverity.Info, "\ue7f4", "Problemi del driver della scheda video");
			f.Meaning = "Lo schermo si è bloccato o è diventato nero per qualche secondo, poi Windows ha riavviato il driver video.";
			foreach (KeyValuePair<string, int> kv in gpu.TopSubs(4))
			{
				f.Details.Add($"{kv.Key} — {Times(kv.Value)}");
			}
			f.Cause = "Driver video vecchio o difettoso; più raramente scheda video surriscaldata o overclock.";
			f.Fixes.Add(Fixes.OptionalDrivers());
			f.Fixes.Add(Fixes.DeviceManager());
			f.Fixes.Add(Fixes.Search("Scarica il driver aggiornato", "scarica driver scheda video " + GpuName()));
			list.Add(f);
		}
		if (accs.TryGetValue("wu", out var wu))
		{
			bool onlyBusyApps = wu.Flag == 0;
			DiagFinding f = From(wu, onlyBusyApps ? DiagSeverity.Info : DiagSeverity.Attenzione, "\ue777", onlyBusyApps ? "Aggiornamenti non riusciti (si risolvono da soli)" : "Aggiornamenti non installati");
			f.Meaning = "Windows Update o il Microsoft Store hanno provato a installare degli aggiornamenti ma non ci sono riusciti.";
			foreach (KeyValuePair<string, int> kv in wu.TopSubs(5))
			{
				f.Details.Add($"{kv.Key} — {(kv.Value == 1 ? "1 tentativo" : kv.Value + " tentativi")}");
			}
			if (onlyBusyApps)
			{
				f.Cause = "Non è un guasto. Errore 0x80073D02 = l'app era aperta mentre il Microsoft Store provava ad aggiornarla: chiudila e l'aggiornamento riesce da solo (o avvialo da Store › Raccolta). Gli aggiornamenti dell'antivirus Defender che falliscono vengono ritentati in automatico più volte al giorno.";
				f.Fixes.Add(Fixes.StoreUpdates());
			}
			else
			{
				f.Cause = WuCodeHint(wu) ?? "Di solito la cache di Windows Update è rovinata o ci sono file di sistema danneggiati.";
				f.Fixes.Add(Fixes.ResetWindowsUpdate());
				f.Fixes.Add(Fixes.Dism());
				f.Fixes.Add(Fixes.WindowsUpdate());
			}
			string code = Regex.Match(wu.Subs.Where((KeyValuePair<string, int> s) => !s.Key.Contains("0x80073D02")).Select((KeyValuePair<string, int> s) => s.Key).FirstOrDefault() ?? "", "0x[0-9A-Fa-f]+").Value;
			if (code.Length > 0)
			{
				f.Fixes.Add(Fixes.Search("Cerca l'errore " + code, "Windows Update errore " + code));
			}
			list.Add(f);
		}
		foreach (KeyValuePair<string, Acc> kv in accs.Where((KeyValuePair<string, Acc> kv) => kv.Key.StartsWith("app|")).OrderByDescending((KeyValuePair<string, Acc> kv) => kv.Value.Count).Take(6))
		{
			string app = kv.Key.Substring(4);
			Acc a = kv.Value;
			bool unknownApp = app.Equals("bad_module_info", StringComparison.OrdinalIgnoreCase) || app.Length == 0;
			int hangs = a.Subs.GetValueOrDefault("(blocco)");
			int crashes = a.Count - hangs;
			DiagFinding f = From(a, (a.Count >= 3) ? DiagSeverity.Attenzione : DiagSeverity.Info, "\ue783", (unknownApp ? "Un programma non identificato" : ("«" + app + "»")) + " " + ((crashes > 0) ? "si chiude da solo" : "si blocca"));
			f.Meaning = (crashes > 0 && hangs > 0) ? $"Il programma si è chiuso all'improvviso {crashes} volte e ha smesso di rispondere {hangs} volte." : ((crashes > 0) ? "Il programma si è chiuso all'improvviso per un errore." : "Il programma ha smesso di rispondere ed è stato chiuso.");
			string module = a.Subs.Where((KeyValuePair<string, int> s) => !s.Key.StartsWith("(") && !s.Key.Equals("unknown", StringComparison.OrdinalIgnoreCase) && !s.Key.Equals("bad_module_info", StringComparison.OrdinalIgnoreCase)).OrderByDescending((KeyValuePair<string, int> s) => s.Value).Select((KeyValuePair<string, int> s) => s.Key).FirstOrDefault() ?? "";
			if (module.Length > 0)
			{
				f.Details.Add("Componente che ha causato l'errore: " + module);
			}
			if (unknownApp)
			{
				f.Cause = "Windows non è riuscito nemmeno a leggere il nome del programma: succede con giochi e anti-cheat, overlay (Discord, Steam, NVIDIA/AMD), registratori dello schermo o programmi molto vecchi. «Monitoraggio affidabilità» mostra cosa avevi aperto in quei momenti.";
				f.Fixes.Add(Fixes.Reliability());
				f.Fixes.Add(Fixes.OptionalDrivers());
				list.Add(f);
				continue;
			}
			if (GpuModules.Any((string g) => module.StartsWith(g, StringComparison.OrdinalIgnoreCase)))
			{
				f.Cause = "L'errore nasce nel driver della scheda video: aggiornalo.";
				f.Fixes.Add(Fixes.OptionalDrivers());
			}
			else if (module.Length > 0 && string.Equals(module, app, StringComparison.OrdinalIgnoreCase))
			{
				f.Cause = "L'errore è nel programma stesso: aggiornalo o reinstallalo.";
			}
			else if (module.StartsWith("ntdll", StringComparison.OrdinalIgnoreCase) || module.StartsWith("KERNELBASE", StringComparison.OrdinalIgnoreCase) || module.StartsWith("ucrtbase", StringComparison.OrdinalIgnoreCase) || module.StartsWith("coreclr", StringComparison.OrdinalIgnoreCase) || module.StartsWith("clr.dll", StringComparison.OrdinalIgnoreCase))
			{
				f.Cause = "Errore interno del programma (o di un suo plugin/componente aggiuntivo): di solito si risolve aggiornandolo o reinstallandolo.";
			}
			else if (module.Length > 0)
			{
				f.Cause = "L'errore nasce in «" + module + "»: può essere un componente del programma, un plugin o un altro software che si inserisce (antivirus, overlay di giochi, registratori dello schermo).";
			}
			else if (crashes > 0)
			{
				f.Cause = "Il programma ha avuto un errore interno che non ha saputo gestire: aggiornalo o reinstallalo.";
			}
			else
			{
				f.Cause = "Il programma smette di rispondere: può essere sovraccarico, in attesa del disco o della rete, oppure avere un bug.";
			}
			f.Fixes.Add(Fixes.Winget());
			f.Fixes.Add(Fixes.AppsSettings());
			f.Fixes.Add(Fixes.Search("Cerca la soluzione online", app + " crash " + module));
			list.Add(f);
		}
		if (accs.TryGetValue("svc", out var svc))
		{
			DiagFinding f = From(svc, (svc.Count >= 5) ? DiagSeverity.Attenzione : DiagSeverity.Info, "\ue912", "Servizi che non partono o si fermano");
			f.Meaning = "Alcuni servizi (programmi che lavorano in background) non sono partiti o si sono chiusi inaspettatamente.";
			foreach (KeyValuePair<string, int> kv in svc.TopSubs(8))
			{
				f.Details.Add($"{kv.Key} — {Times(kv.Value)}");
			}
			f.Cause = "Spesso sono servizi di programmi disinstallati male o aggiornatori (Google, Edge, Adobe…): in quel caso sono innocui. Se riguardano servizi di Windows, i file di sistema potrebbero essere danneggiati.";
			f.Fixes.Add(Fixes.Sfc());
			f.Fixes.Add(Fixes.Services());
			list.Add(f);
		}
		if (accs.TryGetValue("lowmem", out var lowmem))
		{
			DiagFinding f = From(lowmem, DiagSeverity.Attenzione, "\ue964", "Memoria esaurita");
			f.Meaning = "La memoria (RAM + file di paging) si è riempita: Windows ha dovuto chiudere o rallentare dei programmi.";
			f.Cause = "Troppi programmi o schede del browser aperti insieme, un programma che consuma sempre più memoria, oppure file di paging troppo piccolo.";
			f.Fixes.Add(Fixes.TaskManager());
			f.Fixes.Add(Fixes.PageFile());
			list.Add(f);
		}
		if (accs.TryGetValue("lowdisk", out var lowdisk))
		{
			DiagFinding f = From(lowdisk, DiagSeverity.Attenzione, "\uea99", "Disco quasi pieno");
			f.Meaning = "Windows ha segnalato che un disco è quasi pieno.";
			f.Cause = "Con meno del 10% di spazio libero Windows rallenta e gli aggiornamenti falliscono. Usa Pulizia e spazio di TurboPC.";
			f.Fixes.Add(Fixes.StorageSense());
			list.Add(f);
		}
		if (accs.TryGetValue("pnp", out var pnp))
		{
			DiagFinding f = From(pnp, DiagSeverity.Info, "\ue772", "Driver che non si caricano all'avvio");
			f.Meaning = "All'avvio Windows non è riuscito a caricare il driver di alcuni dispositivi.";
			foreach (KeyValuePair<string, int> kv in pnp.TopSubs(5))
			{
				f.Details.Add($"{kv.Key} — {Times(kv.Value)}");
			}
			f.Cause = "Se tutti i dispositivi funzionano (USB, audio, Wi-Fi, stampante) è innocuo: spesso succede con periferiche scollegate. Altrimenti controlla Gestione dispositivi.";
			f.Fixes.Add(Fixes.DeviceManager());
			list.Add(f);
		}
		List<KeyValuePair<string, Acc>> others = accs.Where((KeyValuePair<string, Acc> kv) => kv.Key.StartsWith("other|")).OrderByDescending((KeyValuePair<string, Acc> kv) => kv.Value.Count).ToList();
		foreach (KeyValuePair<string, Acc> kv in others.Where((KeyValuePair<string, Acc> kv) => kv.Value.Count >= 3).Take(6))
		{
			Acc a = kv.Value;
			DiagFinding f = From(a, DiagSeverity.Info, "\ue946", $"Errore ripetuto: {a.Provider} (ID {a.Id})");
			f.Meaning = "Un errore che TurboPC non sa interpretare da solo. Il testo originale è in «Dettagli tecnici».";
			f.Fixes.Add(Fixes.Search("Cerca la soluzione online", $"event id {a.Id} {a.Provider}"));
			list.Add(f);
		}
		if (accs.TryGetValue("harmless", out var harmless))
		{
			int otherSingles = others.Where((KeyValuePair<string, Acc> kv) => kv.Value.Count < 3).Sum((KeyValuePair<string, Acc> kv) => kv.Value.Count);
			DiagFinding f = From(harmless, DiagSeverity.Innocuo, "\ue73e", "Errori innocui (puoi ignorarli)");
			f.Meaning = "Windows registra di continuo questi «errori» anche su PC nuovi e perfettamente funzionanti. Non serve fare nulla.";
			foreach (KeyValuePair<string, int> kv in harmless.TopSubs(10))
			{
				f.Details.Add($"{Harmless.GetValueOrDefault(kv.Key, kv.Key)} — {Times(kv.Value)}");
			}
			if (otherSingles > 0)
			{
				f.Details.Add($"Altri {otherSingles} errori isolati (capitati 1-2 volte): normali se non noti problemi.");
			}
			f.Source = "";
			f.Sample = "";
			list.Add(f);
		}
		report.Findings.Sort((DiagFinding a, DiagFinding b) => (a.Severity != b.Severity) ? a.Severity.CompareTo(b.Severity) : b.Count.CompareTo(a.Count));
	}

	private static string? WuCodeHint(Acc wu)
	{
		string all = string.Join(" ", wu.Subs.Keys).ToUpperInvariant().Replace("0X", "0x");
		if (all.Contains("0x80070070"))
		{
			return "Errore 0x80070070: spazio su disco insufficiente per installare l'aggiornamento. Libera spazio con «Pulizia e spazio».";
		}
		if (all.Contains("0x800F081F") || all.Contains("0x800F0922") || all.Contains("0x80073712") || all.Contains("0x800F0831"))
		{
			return "Componenti di Windows danneggiati o mancanti: esegui «Ripara l'immagine (DISM)», poi riprova.";
		}
		if (all.Contains("0x80070643"))
		{
			return "Errore 0x80070643: installazione interrotta, spesso per un aggiornamento di Defender o della partizione di ripristino. Di solito il tentativo successivo riesce.";
		}
		if (all.Contains("0x8024"))
		{
			return "Problema di Windows Update stesso (download o cache): azzera la cache e riprova.";
		}
		return null;
	}

	private static string Times(int n, bool cap = false)
	{
		return (n == 1) ? (cap ? "Una volta" : "1 volta") : (n + " volte");
	}

	private static int CountMinidumps()
	{
		try
		{
			string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
			return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.dmp").Length : 0;
		}
		catch
		{
			return 0;
		}
	}

	private static string SystemModel()
	{
		try
		{
			using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			return ((k?.GetValue("BaseBoardManufacturer") as string) + " " + (k?.GetValue("BaseBoardProduct") as string)).Trim();
		}
		catch
		{
			return "";
		}
	}

	private static string GpuName()
	{
		try
		{
			using Microsoft.Win32.RegistryKey? k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}\\0000");
			return (k?.GetValue("DriverDesc") as string) ?? "";
		}
		catch
		{
			return "";
		}
	}
}

public static class Fixes
{
	private static ActionItem Make(string label, string what, Func<Action<string>, System.Threading.Tasks.Task> run, bool quick, string? confirm = null)
	{
		return new ActionItem
		{
			Title = label,
			ButtonText = label,
			WhatItDoes = what,
			IsQuick = quick,
			Confirm = confirm,
			Run = run
		};
	}

	private static ActionItem OpenPage(string label, string what, string page)
	{
		return new ActionItem { Title = label, ButtonText = label, WhatItDoes = what, IsQuick = true, Page = page };
	}

	public static ActionItem Sfc()
	{
		return Make("Ripara file di sistema (SFC)", "Controlla i file di Windows e sostituisce quelli danneggiati. 5-15 minuti.", ActionCatalog.Sfc, quick: false);
	}

	public static ActionItem Dism()
	{
		return Make("Ripara l'immagine (DISM)", "Scarica da Microsoft le parti di Windows danneggiate. Serve Internet; 10-20 minuti.", ActionCatalog.DismRestore, quick: false);
	}

	public static ActionItem Chkdsk()
	{
		return Make("Controlla il disco", "Cerca errori nel file system del disco di sistema senza riavviare (chkdsk /scan).", ActionCatalog.CheckDisk, quick: false);
	}

	public static ActionItem DiskHealth()
	{
		return OpenPage("Salute dei dischi", "Apre Gestione PC › Salute dei dischi: vita residua, temperatura, dati scritti ed errori (dati SMART).", "disks");
	}

	public static ActionItem MemoryTest()
	{
		return Make("Test della RAM", "Apre Diagnostica memoria Windows: riavvia il PC e controlla la RAM (circa 10-20 minuti). Il risultato appare dopo l'accesso.", ActionCatalog.Open("mdsched.exe"), quick: true);
	}

	public static ActionItem OptionalDrivers()
	{
		return OpenPage("Aggiorna i driver", "Apre Gestione PC › Driver e aggiornamenti: cerca driver più nuovi e, se vuoi, li installa.", "drivers");
	}

	public static ActionItem DeviceManager()
	{
		return Make("Gestione dispositivi", "Apre Gestione dispositivi: i dispositivi con problemi hanno un triangolo giallo.", ActionCatalog.Open("devmgmt.msc"), quick: true);
	}

	public static ActionItem WindowsUpdate()
	{
		return Make("Apri Windows Update", "Apre Windows Update per riprovare l'installazione.", ActionCatalog.Open("ms-settings:windowsupdate"), quick: true);
	}

	public static ActionItem ResetWindowsUpdate()
	{
		return Make("Azzera la cache di Windows Update", "Ferma Windows Update, rinomina le cartelle SoftwareDistribution e catroot2 (che si ricreano pulite) e riavvia i servizi.", ActionCatalog.Ps("$s='wuauserv','bits','cryptsvc','msiserver'; foreach($x in $s){ Stop-Service $x -Force -ErrorAction SilentlyContinue }; $t=Get-Date -Format yyyyMMddHHmmss; Rename-Item \"$env:SystemRoot\\SoftwareDistribution\" \"SoftwareDistribution.old$t\" -ErrorAction SilentlyContinue; Rename-Item \"$env:SystemRoot\\System32\\catroot2\" \"catroot2.old$t\" -ErrorAction SilentlyContinue; foreach($x in $s){ Start-Service $x -ErrorAction SilentlyContinue }; 'Cache di Windows Update azzerata. Ora riapri Windows Update e cerca gli aggiornamenti.'"), quick: false, "Windows Update verrà fermato per qualche secondo e la sua cache verrà rinnovata. La cronologia degli aggiornamenti in Impostazioni apparirà vuota (gli aggiornamenti installati restano).\n\nContinuare?");
	}

	public static ActionItem DisableFastStartup()
	{
		return Make("Disattiva l'avvio rapido", "L'avvio rapido a volte causa spegnimenti anomali e problemi di driver. Disattivarlo rende l'accensione appena più lenta.", ActionCatalog.Ps("Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Power' -Name HiberbootEnabled -Value 0 -Type DWord; 'Avvio rapido disattivato.'"), quick: false, "Disattivare l'avvio rapido di Windows?\n\nL'accensione sarà qualche secondo più lenta, ma spesso spariscono spegnimenti anomali e problemi di driver al risveglio.");
	}

	public static ActionItem PowerOptions()
	{
		return Make("Opzioni risparmio energia", "Apre le opzioni di alimentazione di Windows.", ActionCatalog.Open("powercfg.cpl"), quick: true);
	}

	public static ActionItem Reliability()
	{
		return Make("Monitoraggio affidabilità", "Apre il grafico di Windows con tutti i problemi giorno per giorno.", ActionCatalog.Open("perfmon.exe", "/rel"), quick: true);
	}

	public static ActionItem Winget()
	{
		return OpenPage("Aggiorna i programmi", "Apre Gestione PC › Driver e aggiornamenti: cerca i programmi con una versione nuova e scegli quali aggiornare.", "drivers");
	}

	public static ActionItem AppsSettings()
	{
		return Make("Ripristina o reinstalla", "Apre App installate di Windows: da «Opzioni avanzate» puoi ripristinare l'app, oppure disinstallarla e reinstallarla.", ActionCatalog.Open("ms-settings:appsfeatures"), quick: true);
	}

	public static ActionItem StoreUpdates()
	{
		return Make("Aggiorna le app dello Store", "Apre Microsoft Store › Raccolta, dove puoi aggiornare le app dopo averle chiuse.", ActionCatalog.Open("ms-windows-store://downloadsandupdates"), quick: true);
	}

	public static ActionItem Services()
	{
		return Make("Apri Servizi", "Apre l'elenco dei servizi di Windows.", ActionCatalog.Open("services.msc"), quick: true);
	}

	public static ActionItem TaskManager()
	{
		return Make("Gestione attività", "Mostra quali programmi usano più memoria.", ActionCatalog.Open("taskmgr.exe"), quick: true);
	}

	public static ActionItem PageFile()
	{
		return Make("Memoria virtuale", "Apre le impostazioni avanzate di sistema: Prestazioni › Impostazioni › Avanzate › Memoria virtuale. Lascia «gestita dal sistema».", ActionCatalog.Open("SystemPropertiesAdvanced.exe"), quick: true);
	}

	public static ActionItem StorageSense()
	{
		return Make("Impostazioni archiviazione", "Apre Archiviazione di Windows per liberare spazio.", ActionCatalog.Open("ms-settings:storagesense"), quick: true);
	}

	public static ActionItem OpenFolder(string label, string path)
	{
		return Make(label, path, ActionCatalog.Open("explorer.exe", "\"" + path + "\""), quick: true);
	}

	public static ActionItem Search(string label, string query)
	{
		return Make(label, "Cerca su Bing: " + query, ActionCatalog.Open("https://www.bing.com/search?q=" + Uri.EscapeDataString(query.Trim())), quick: true);
	}
}
