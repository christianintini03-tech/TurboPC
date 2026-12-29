using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace TurboPC.Core;

public enum DriverStatus
{
	/// <summary>Mai controllato, o nessuna fonte ufficiale interrogabile da TurboPC.</summary>
	NotVerified,

	/// <summary>La fonte ufficiale dice che la versione installata è l'ultima.</summary>
	UpToDate,

	/// <summary>La fonte ufficiale propone una versione diversa e più nuova.</summary>
	UpdateAvailable,

	/// <summary>Windows Update non propone niente: non vuol dire che sia l'ultima versione del produttore.</summary>
	NothingOffered
}

/// <summary>Esito dell'ultimo controllo di un driver.</summary>
public sealed class DriverVerdict
{
	public DriverStatus Status { get; set; }

	/// <summary>Versione installata quando è stato fatto il controllo: se poi cambia, l'esito non vale più.</summary>
	public string CheckedVersion { get; set; } = "";

	/// <summary>Ultima versione indicata dalla fonte, se la dice.</summary>
	public string? Latest { get; set; }

	public DateTime? LatestDate { get; set; }

	public string Source { get; set; } = "";

	public DateTime CheckedAt { get; set; }
}

/// <summary>
/// Confronta i driver installati con le sole fonti ufficiali che TurboPC sa interrogare: sito NVIDIA e Windows Update.
/// Per tutto il resto la risposta è «non verificabile», con il collegamento al sito del produttore. Non installa niente.
/// </summary>
public static class DriverVerification
{
	public const string NvidiaSource = "sito NVIDIA";

	public const string WindowsSource = "Windows Update";

	/// <summary>Esito per ogni gruppo. Un gruppo senza voce non è stato verificato in questo controllo (fonte non raggiunta o assente).</summary>
	public static Dictionary<string, DriverVerdict> Evaluate(IReadOnlyList<DriverGroup> installed, IReadOnlyList<DriverUpdate>? windows, UpdateCenter.NvidiaCheck? nvidia, DateTime now)
	{
		var result = new Dictionary<string, DriverVerdict>();
		foreach (DriverGroup g in installed.Where((DriverGroup d) => !d.Virtual))
		{
			if (nvidia != null && nvidia.Error == null && g.Class == "DISPLAY" && g.Provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) && nvidia.UpToDate is bool ok)
			{
				result[g.Key] = new DriverVerdict { Status = ok ? DriverStatus.UpToDate : DriverStatus.UpdateAvailable, CheckedVersion = g.Version, Latest = nvidia.Latest, Source = NvidiaSource, CheckedAt = now };
				continue;
			}
			if (windows == null)
			{
				continue;
			}
			DriverUpdate? offer = windows.Where((DriverUpdate u) => u.HardwareId.Length > 0 && g.HardwareIds.Contains(u.HardwareId, StringComparer.OrdinalIgnoreCase)).OrderByDescending((DriverUpdate u) => u.Date ?? DateTime.MinValue).FirstOrDefault();
			string? version = offer == null ? null : VersionInTitle(offer.Title);
			// Windows Update a volte ripropone un driver più vecchio: non è un aggiornamento.
			bool newer = offer != null && IsNewer(version, offer.Date, g);
			result[g.Key] = new DriverVerdict
			{
				Status = newer ? DriverStatus.UpdateAvailable : DriverStatus.NothingOffered,
				CheckedVersion = g.Version,
				Latest = newer ? version : null,
				LatestDate = newer ? offer!.Date : null,
				Source = WindowsSource,
				CheckedAt = now
			};
		}
		return result;
	}

	/// <summary>Windows Update non ha un campo «versione»: di solito è alla fine del titolo («Produttore - Display - 32.0.1.2»).</summary>
	public static string? VersionInTitle(string title)
	{
		Match m = Regex.Match(title, @"(?<![\d.])\d+(?:\.\d+){2,3}(?![\d.])", RegexOptions.RightToLeft);
		return m.Success ? m.Value : null;
	}

	private static bool IsNewer(string? version, DateTime? date, DriverGroup g)
	{
		List<Version> have = g.Version.Split(", ").Select((string v) => Version.TryParse(v, out Version? x) ? x : null).Where((Version? x) => x != null).Select((Version? x) => x!).ToList();
		if (Version.TryParse(version ?? "", out Version? offered) && have.Count > 0)
		{
			// Con più versioni nella stessa riga non si sa quale componente verrebbe aggiornato: basta che una sia più vecchia.
			return have.Any((Version h) => h < offered);
		}
		return date is DateTime d && (g.Date == null || d > g.Date);
	}

	/// <summary>Sito ufficiale dove controllare a mano.</summary>
	public static (string Name, string Url)? OfficialSite(string provider, string pcManufacturer)
	{
		string p = provider.ToLowerInvariant();
		if (p.Contains("nvidia"))
		{
			return ("NVIDIA", "https://www.nvidia.com/it-it/drivers/");
		}
		if (p.Contains("advanced micro devices") || Regex.IsMatch(p, @"\b(amd|ati)\b"))
		{
			return ("AMD", "https://www.amd.com/it/support/download/drivers.html");
		}
		if (p.Contains("intel"))
		{
			return ("Intel", "https://www.intel.it/content/www/it/it/support/detect.html");
		}
		// Chip saldati sulla scheda madre (audio, rete): la versione giusta la pubblica chi ha fatto la scheda o il PC.
		// Per gli altri produttori (mouse, cuffie, stampanti) non si indovina un sito.
		return Regex.IsMatch(p, @"\b(realtek|mediatek|qualcomm|broadcom|marvell|aquantia|asmedia|killer)\b") ? DriverManager.OemSupport(pcManufacturer) : null;
	}
}

/// <summary>Ricorda l'esito dell'ultimo controllo dei driver.</summary>
public sealed class DriverVerdictStore
{
	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

	private readonly string _file;

	public DriverVerdictStore(string? file = null)
	{
		_file = file ?? Path.Combine(History.DataDir, "driver-verificati.json");
	}

	public Dictionary<string, DriverVerdict> Load()
	{
		try
		{
			return File.Exists(_file) ? JsonSerializer.Deserialize<Dictionary<string, DriverVerdict>>(File.ReadAllText(_file), Json) ?? new Dictionary<string, DriverVerdict>() : new Dictionary<string, DriverVerdict>();
		}
		catch
		{
			return new Dictionary<string, DriverVerdict>();
		}
	}

	/// <summary>Aggiunge i nuovi esiti; quelli delle fonti non raggiunte restano com'erano, con la loro data.</summary>
	public Dictionary<string, DriverVerdict> Merge(Dictionary<string, DriverVerdict> fresh)
	{
		Dictionary<string, DriverVerdict> all = Load();
		foreach ((string k, DriverVerdict v) in fresh)
		{
			all[k] = v;
		}
		string tmp = _file + ".tmp";
		File.WriteAllText(tmp, JsonSerializer.Serialize(all, Json));
		File.Move(tmp, _file, overwrite: true);
		return all;
	}

	/// <summary>L'esito vale solo per la versione controllata.</summary>
	public static DriverVerdict? For(DriverGroup g, IReadOnlyDictionary<string, DriverVerdict> all) => all.TryGetValue(g.Key, out DriverVerdict? v) && v.CheckedVersion == g.Version ? v : null;
}
