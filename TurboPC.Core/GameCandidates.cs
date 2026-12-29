using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TurboPC.Core;

public enum GameCloseKind
{
	/// <summary>Programma in background che si può chiudere senza problemi (sincronizzazione, chat, app promosse).</summary>
	Suggested,
	/// <summary>Programma aperto con una finestra: si può chiudere, ma il lavoro non salvato va perso.</summary>
	App
}

/// <summary>Un programma che la modalità gioco può chiudere.</summary>
public sealed class GameCandidate
{
	public string Name { get; init; } = "";

	public string DisplayName { get; init; } = "";

	public GameCloseKind Kind { get; init; }

	public long Memory { get; init; }

	public List<int> Pids { get; init; } = new List<int>();

	/// <summary>Percorso dell'exe, per riaprirlo alla fine (null se non noto).</summary>
	public string? Path { get; init; }

	public string MemoryText => Fmt.Bytes(Memory);

	public string CountText => Pids.Count <= 1 ? "1 processo" : Pids.Count + " processi";
}

/// <summary>Cosa si sa di un singolo processo aperto.</summary>
public sealed record ProcessFacts(string Name, string? Path, string Company, string Description);

/// <summary>
/// Quali programmi la modalità gioco può proporre di chiudere.
/// Regola di fondo: in caso di dubbio un programma NON compare. Non compaiono mai i programmi di Windows,
/// driver e software delle periferiche (mouse, tastiera, cuffie, luci RGB), scheda video, ventole e overclock,
/// antivirus, VPN, controllo remoto, gruppi di continuità, chiavi di licenza e launcher dei giochi.
/// Restano solo i programmi «consigliati» di un elenco noto e le app aperte con una finestra.
/// </summary>
public static class GameCandidates
{
	/// <summary>Programmi in background noti, che si chiudono senza conseguenze (si riaprono alla fine).</summary>
	private static readonly HashSet<string> SuggestedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"OneDrive", "OneDrive.Sync.Service", "FileCoAuth", "Dropbox", "GoogleDriveFS", "MEGAsync", "pCloud", "Box",
		"iCloudHome", "iCloudDrive", "iCloudServices", "iCloudCKKS", "iCloudPhotos", "ApplePhotoStreams",
		"ms-teams", "Teams", "msteams", "Skype", "Zoom", "slack", "WhatsApp", "WhatsApp.Root", "Telegram",
		"Creative Cloud", "CCXProcess", "CCLibrary", "AdobeCollabSync", "Adobe Desktop Service", "CoreSync",
		"PhoneExperienceHost", "CrossDeviceService", "CrossDeviceResume", "Widgets", "WidgetService"
	};

	/// <summary>Produttori di hardware, driver, sicurezza e giochi: i loro programmi tengono in vita periferiche, ventole, protezione o giochi.</summary>
	private static readonly string[] ProtectedCompanies =
	{
		"NVIDIA", "Advanced Micro Devices", "AMD", "Intel", "Realtek", "Razer", "Logitech", "Corsair", "ASUSTeK", "ASUS",
		"Micro-Star", "MSI", "Gigabyte", "GIGA-BYTE", "SteelSeries", "HyperX", "Kingston", "Elgato", "Dolby", "Waves",
		"A-Volute", "Nahimic", "Synaptics", "ELAN", "Creative Technology", "Wacom", "Alienware", "Dell", "Lenovo", "HP Inc",
		"Hewlett", "Acer", "NZXT", "Cooler Master", "Thermaltake", "Lian Li", "Samsung", "Micron", "Western Digital", "Seagate",
		"Turtle Beach", "Roccat", "Qualcomm", "MediaTek", "Broadcom", "Rivet", "Killer", "Guru3D", "Unwinder", "REALiX",
		"WIBU", "PowerWalker", "American Power Conversion", "Schneider", "CyberPower", "Eaton", "AnyDesk", "TeamViewer", "Parsec",
		"Valve", "Epic Games", "Blizzard", "Ubisoft", "Electronic Arts", "Riot Games", "Rockstar", "GOG", "CD PROJEKT",
		"Avast", "AVG", "Kaspersky", "Bitdefender", "Norton", "Gen Digital", "ESET", "Malwarebytes", "McAfee", "Sophos",
		"Trend Micro", "Avira", "F-Secure", "Panda Security", "Ramen Software", "Windhawk", "LizardByte", "Tailscale"
	};

	/// <summary>
	/// Programmi sempre esclusi, anche se scelti con versioni precedenti: streaming del PC (Sunshine, Moonlight), rete privata
	/// (Tailscale) e controllo di audio e tasti per lo streaming (Elgato Wave Link e Stream Deck).
	/// Si confrontano senza spazi, trattini e punti, così valgono anche «Wave Link», «tailscale-ipn» o «Stream Deck».
	/// </summary>
	private static readonly string[] AlwaysProtected = { "sunshine", "moonlight", "tailscale", "wavelink", "streamdeck", "elgato" };

	/// <summary>Parole nel nome del processo che indicano un programma da non chiudere.</summary>
	private static readonly string[] ProtectedNameParts =
	{
		"afterburner", "rtss", "rivatuner", "hwinfo", "hwmonitor", "fancontrol", "throttlestop", "processlasso", "armoury",
		"icue", "synapse", "razer", "lghub", "logi", "steelseries", "nvidia", "nvcontainer", "nvdisplay", "nvsphelper",
		"radeon", "amdrs", "amdow", "atiec", "atiedx", "rtk", "realtek", "nahimic", "dolby", "waves", "asus", "corsair",
		"aura", "codemeter", "windhawk", "steam", "epicgames", "battle.net", "ubisoft", "eadesktop", "origin", "galaxyclient",
		"riotclient", "rockstar", "xbox", "gamingservices", "gamebar", "vpn", "defender", "securityhealth", "remoting_host",
		"anydesk", "teamviewer", "parsec", "winpower", "driver", "turbopc", "audiodg", "obs64", "obs32"
	};

	private static readonly HashSet<string> ProtectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"upc", "msi", "ea", "gog", "ups", "Taskmgr", "explorer", "dwm", "ctfmon", "sihost", "fontdrvhost"
	};

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(uint access, bool inherit, int pid);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder name, ref int size);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint handle);

	private delegate bool EnumProc(nint hwnd, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumProc proc, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll")]
	private static extern nint GetWindow(nint hwnd, uint cmd);

	[DllImport("user32.dll")]
	private static extern int GetWindowTextLength(nint hwnd);

	[DllImport("user32.dll")]
	private static extern int GetWindowLong(nint hwnd, int index);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);

	/// <summary>Percorso dell'exe (funziona anche per programmi avviati come amministratore). Null se non leggibile.</summary>
	private static string? ImagePath(int pid)
	{
		nint h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
		if (h == 0)
		{
			return null;
		}
		try
		{
			var sb = new StringBuilder(1024);
			int size = sb.Capacity;
			return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
		}
		finally
		{
			CloseHandle(h);
		}
	}

	/// <summary>Processi che hanno una finestra vera (visibile, con titolo, non di servizio).</summary>
	private static HashSet<int> PidsWithWindows()
	{
		var pids = new HashSet<int>();
		EnumWindows((nint h, nint _) =>
		{
			if (IsWindowVisible(h) && GetWindow(h, 4) == 0 && GetWindowTextLength(h) > 0 && (GetWindowLong(h, -20) & 0x80) == 0)
			{
				GetWindowThreadProcessId(h, out int pid);
				pids.Add(pid);
			}
			return true;
		}, 0);
		return pids;
	}

	/// <summary>Vero se il programma non va mai chiuso (o se non si riesce a capire cos'è).</summary>
	public static bool IsProtected(string name, string? path, string company, string description = "")
	{
		if (path == null)
		{
			return true;
		}
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		if (windows.Length > 0 && path.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (IsProtectedName(name) || IsProtectedName(Path.GetFileNameWithoutExtension(path)) || IsAlwaysProtected(description))
		{
			return true;
		}
		return company.Length > 0 && ProtectedCompanies.Any((string c) => company.Contains(c, StringComparison.OrdinalIgnoreCase) && WholeWord(company, c));
	}

	/// <summary>Vero se il singolo processo va protetto. Un processo che non si riesce a leggere (o già chiuso) conta come protetto.</summary>
	public static bool IsProtected(ProcessFacts? facts)
	{
		return facts == null || IsProtected(facts.Name, facts.Path, facts.Company, facts.Description);
	}

	/// <summary>Il nome da solo basta a dire che il programma va protetto (vale anche se non è aperto).</summary>
	public static bool IsProtectedName(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return false;
		}
		string lower = name.ToLowerInvariant();
		return ProtectedNames.Contains(name) || ProtectedNameParts.Any((string p) => lower.Contains(p)) || IsAlwaysProtected(name);
	}

	private static bool IsAlwaysProtected(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		string squeezed = new string(text.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
		return AlwaysProtected.Any((string p) => squeezed.Contains(p));
	}

	/// <summary>
	/// Toglie dalle scelte dell'utente i programmi protetti (scelti con versioni precedenti di TurboPC):
	/// quelli riconoscibili dal nome e quelli aperti adesso ma esclusi dall'elenco. Restituisce quanti ne ha tolti.
	/// </summary>
	public static int RemoveProtectedChoices(List<GameCandidate> candidates)
	{
		List<string> chosen = AppSettings.Current.GameCloseList;
		if (chosen.Count == 0)
		{
			return 0;
		}
		var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (Process p in Process.GetProcesses())
		{
			running.Add(p.ProcessName);
			p.Dispose();
		}
		int removed = RemoveProtectedChoices(chosen, candidates, running);
		if (removed > 0)
		{
			AppSettings.Current.Save();
		}
		return removed;
	}

	/// <summary>Versione senza effetti esterni (usata dai test): lavora solo sugli elenchi ricevuti.</summary>
	public static int RemoveProtectedChoices(List<string> chosen, IEnumerable<GameCandidate> candidates, ISet<string> runningNames)
	{
		List<GameCandidate> list = candidates.ToList();
		return chosen.RemoveAll((string n) => IsProtectedName(n) || (runningNames.Contains(n) && !list.Any((GameCandidate c) => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase))));
	}

	/// <summary>Nome, percorso, produttore e descrizione di un processo aperto; null se non si legge o è già chiuso.</summary>
	public static ProcessFacts? Facts(int pid)
	{
		return Facts(pid, null);
	}

	private static ProcessFacts? Facts(int pid, Dictionary<string, (string Company, string Description)>? cache)
	{
		try
		{
			using Process p = Process.GetProcessById(pid);
			string name = p.ProcessName;
			string? path = ImagePath(pid);
			string company = "";
			string description = "";
			if (path != null)
			{
				if (cache != null && cache.TryGetValue(path, out var known))
				{
					(company, description) = known;
				}
				else
				{
					try
					{
						FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
						company = info.CompanyName?.Trim() ?? "";
						description = info.FileDescription?.Trim() ?? "";
					}
					catch
					{
					}
					if (cache != null)
					{
						cache[path] = (company, description);
					}
				}
			}
			return new ProcessFacts(name, path, company, description);
		}
		catch
		{
			return null;
		}
	}

	private static bool WholeWord(string text, string word)
	{
		int i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
		while (i >= 0)
		{
			bool before = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
			int end = i + word.Length;
			bool after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
			if (before && after)
			{
				return true;
			}
			i = text.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	/// <summary>Programmi aperti che la modalità gioco può chiudere: prima i consigliati, poi le app con una finestra.</summary>
	public static List<GameCandidate> Load()
	{
		int session = Process.GetCurrentProcess().SessionId;
		int self = Environment.ProcessId;
		HashSet<int> windowed = PidsWithWindows();
		var groups = new Dictionary<string, (long Mem, List<int> Pids)>(StringComparer.OrdinalIgnoreCase);
		foreach (Process p in Process.GetProcesses())
		{
			try
			{
				if (p.Id == self || p.Id <= 4 || p.SessionId != session)
				{
					continue;
				}
				var g = groups.TryGetValue(p.ProcessName, out var v) ? v : (0L, new List<int>());
				g.Item1 += p.WorkingSet64;
				g.Item2.Add(p.Id);
				groups[p.ProcessName] = g;
			}
			catch
			{
			}
			finally
			{
				p.Dispose();
			}
		}
		// I dati dell'exe (produttore, descrizione) si leggono una volta per percorso, non per ogni processo.
		var versionCache = new Dictionary<string, (string Company, string Description)>(StringComparer.OrdinalIgnoreCase);
		return Build(groups, (int pid) => Facts(pid, versionCache), IsRunning, windowed);
	}

	private static bool IsRunning(int pid)
	{
		try
		{
			using Process p = Process.GetProcessById(pid);
			return !p.HasExited;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// Costruisce l'elenco dai gruppi di processi (stesso nome). Separato dalla lettura dei processi per poterlo provare nei test.
	/// Un processo che si chiude durante la scansione viene semplicemente saltato; uno aperto ma illeggibile o protetto
	/// esclude tutto il programma.
	/// </summary>
	public static List<GameCandidate> Build(Dictionary<string, (long Mem, List<int> Pids)> groups, Func<int, ProcessFacts?> facts, Func<int, bool> isRunning, HashSet<int> windowed)
	{
		var result = new List<GameCandidate>();
		foreach (var (name, (mem, allPids)) in groups)
		{
			if (IsProtectedName(name))
			{
				continue;
			}
			var pids = new List<int>();
			var read = new List<ProcessFacts>();
			bool blocked = false;
			foreach (int pid in allPids)
			{
				ProcessFacts? f = facts(pid);
				if (f == null && !isRunning(pid))
				{
					continue; // chiuso nel frattempo: non conta
				}
				if (IsProtected(f))
				{
					blocked = true; // aperto ma protetto o illeggibile
					break;
				}
				pids.Add(pid);
				read.Add(f!);
			}
			if (blocked || pids.Count == 0)
			{
				continue;
			}
			string? path = read[0].Path;
			string description = read.Select((ProcessFacts f) => f.Description).FirstOrDefault((string d) => d.Length > 0) ?? "";
			GameCloseKind? kind = SuggestedNames.Contains(name) ? GameCloseKind.Suggested : (pids.Any(windowed.Contains) ? GameCloseKind.App : null);
			if (kind == null)
			{
				continue; // programma in background sconosciuto: nel dubbio non si propone
			}
			result.Add(new GameCandidate
			{
				Name = name,
				DisplayName = description.Length > 0 ? description : (path != null ? Path.GetFileNameWithoutExtension(path) : name),
				Kind = kind.Value,
				Memory = mem,
				Pids = pids,
				Path = path
			});
		}
		return result.OrderBy((GameCandidate c) => c.Kind).ThenByDescending((GameCandidate c) => c.Memory).ToList();
	}

	/// <summary>Il nome è tra i consigliati (per mostrare correttamente un programma scelto ma chiuso in questo momento).</summary>
	public static bool IsSuggestedName(string name)
	{
		return SuggestedNames.Contains(name);
	}
}
