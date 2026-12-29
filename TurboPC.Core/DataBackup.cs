using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace TurboPC.Core;

public enum RestoreAction
{
	Same,
	Replace,
	Add
}

public sealed record RestoreItem(string Name, long Size, RestoreAction Action);

public sealed class BackupManifest
{
	public string App { get; set; } = "TurboPC";

	public int Format { get; set; } = 1;

	public string Version { get; set; } = "";

	public DateTime Date { get; set; }

	/// <summary>Nome del file → SHA-256.</summary>
	public Dictionary<string, string> Files { get; set; } = new Dictionary<string, string>();
}

/// <summary>
/// Copia di sicurezza dei dati di TurboPC (storico, prove, profili, impostazioni) in un file .zip scelto dall'utente, e ripristino con anteprima.
/// Riguarda solo i dati di TurboPC: non tocca Windows. Lo stato temporaneo della modalità gioco non si copia mai:
/// ripristinarne uno vecchio farebbe credere a TurboPC di dover rimettere a posto cose già a posto.
/// </summary>
public sealed class DataBackup
{
	private const string ManifestName = "turbopc-backup.json";

	private const long MaxEntry = 200L << 20;

	private static readonly HashSet<string> Allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"impostazioni.json", "benchmark.json", "benchmark-storico.json", "confronti-fps.json", "profili-gioco.json", "driver-verificati.json",
		"lab/prove.json", "lab/fotografie.json"
	};

	private readonly string _dir;

	public DataBackup(string? dataDir = null)
	{
		_dir = dataDir ?? History.DataDir;
	}

	public string SafetyFolder => Path.Combine(_dir, "backup");

	public static bool IsAllowed(string name) => Allowed.Contains(name);

	/// <summary>Nome comprensibile di un file della copia.</summary>
	public static string Describe(string name) => name.ToLowerInvariant() switch
	{
		"impostazioni.json" => "Impostazioni",
		"benchmark.json" => "Ultimi risultati dei benchmark",
		"benchmark-storico.json" => "Storico dei benchmark",
		"confronti-fps.json" => "Confronti FPS",
		"profili-gioco.json" => "Profili dei giochi",
		"driver-verificati.json" => "Ultimo controllo dei driver",
		"lab/prove.json" => "Prove del Benchmark Lab",
		"lab/fotografie.json" => "Fotografie del PC",
		_ => name
	};

	public int Create(string zipPath, string version)
	{
		var m = new BackupManifest { Version = version, Date = DateTime.Now };
		string tmp = zipPath + ".tmp";
		try
		{
			using (ZipArchive zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
			{
				foreach (string name in Allowed.Where((string n) => File.Exists(Full(n))))
				{
					byte[] data = File.ReadAllBytes(Full(name));
					m.Files[name] = Convert.ToHexString(SHA256.HashData(data));
					using Stream s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
					s.Write(data);
				}
				using Stream ms = zip.CreateEntry(ManifestName).Open();
				JsonSerializer.Serialize(ms, m);
			}
			File.Move(tmp, zipPath, overwrite: true);
		}
		finally
		{
			File.Delete(tmp);
		}
		return m.Files.Count;
	}

	/// <summary>Controlla la copia e dice cosa cambierebbe, senza toccare niente.</summary>
	public (BackupManifest Manifest, List<RestoreItem> Items) Preview(string zipPath)
	{
		(BackupManifest m, Dictionary<string, byte[]> files) = Read(zipPath);
		return (m, files.Select((KeyValuePair<string, byte[]> f) => new RestoreItem(f.Key, f.Value.Length,
			!File.Exists(Full(f.Key)) ? RestoreAction.Add : File.ReadAllBytes(Full(f.Key)).AsSpan().SequenceEqual(f.Value) ? RestoreAction.Same : RestoreAction.Replace)).ToList());
	}

	/// <summary>
	/// Prima salva i dati di adesso, poi sostituisce i file. Se un file non si può scrivere rimette tutto com'era.
	/// Restituisce il percorso della copia di sicurezza.
	/// </summary>
	public string Restore(string zipPath, string version)
	{
		(_, Dictionary<string, byte[]> files) = Read(zipPath);
		Directory.CreateDirectory(SafetyFolder);
		string safety = Path.Combine(SafetyFolder, "prima-del-ripristino-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
		Create(safety, version);
		var undo = new List<(string Name, byte[]? Old)>();
		try
		{
			foreach ((string name, byte[] data) in files)
			{
				string full = Full(name);
				undo.Add((name, File.Exists(full) ? File.ReadAllBytes(full) : null));
				Write(full, data);
			}
		}
		catch
		{
			foreach ((string name, byte[]? old) in undo)
			{
				try
				{
					if (old == null)
					{
						File.Delete(Full(name));
					}
					else
					{
						Write(Full(name), old);
					}
				}
				catch
				{
				}
			}
			throw;
		}
		return safety;
	}

	private string Full(string name) => Path.Combine(_dir, name.Replace('/', Path.DirectorySeparatorChar));

	private static void Write(string full, byte[] data)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(full)!);
		string tmp = full + ".tmp";
		File.WriteAllBytes(tmp, data);
		File.Move(tmp, full, overwrite: true);
	}

	private static (BackupManifest, Dictionary<string, byte[]>) Read(string zipPath)
	{
		ZipArchive opened;
		try
		{
			opened = ZipFile.OpenRead(zipPath);
		}
		catch (InvalidDataException)
		{
			throw new InvalidDataException("Il file non è un archivio .zip valido.");
		}
		using (ZipArchive zip = opened)
		{
			ZipArchiveEntry? me = zip.GetEntry(ManifestName);
			BackupManifest? m = null;
			if (me != null && me.Length < (1 << 20))
			{
				using Stream s = me.Open();
				m = JsonSerializer.Deserialize<BackupManifest>(s);
			}
			if (m == null || m.App != "TurboPC" || m.Files == null || m.Files.Count == 0)
			{
				throw new InvalidDataException("Il file non è una copia di sicurezza di TurboPC.");
			}
			if (m.Format > 1)
			{
				throw new InvalidDataException("La copia è stata fatta con una versione più recente di TurboPC.");
			}
			var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
			foreach ((string name, string hash) in m.Files)
			{
				// Solo i nomi conosciuti: un archivio modificato non può scrivere altrove.
				if (!IsAllowed(name))
				{
					throw new InvalidDataException("La copia contiene un file non previsto («" + name + "»).");
				}
				ZipArchiveEntry e = zip.GetEntry(name) ?? throw new InvalidDataException("Nella copia manca «" + name + "».");
				if (e.Length > MaxEntry)
				{
					throw new InvalidDataException("«" + name + "» è troppo grande.");
				}
				using var buf = new MemoryStream();
				using (Stream s = e.Open())
				{
					s.CopyTo(buf);
				}
				byte[] data = buf.ToArray();
				if (!Convert.ToHexString(SHA256.HashData(data)).Equals(hash, StringComparison.OrdinalIgnoreCase))
				{
					throw new InvalidDataException("«" + name + "» è rovinato: la copia non è affidabile.");
				}
				try
				{
					using JsonDocument _ = JsonDocument.Parse(data);
				}
				catch (JsonException)
				{
					throw new InvalidDataException("«" + name + "» non è leggibile.");
				}
				files[name] = data;
			}
			return (m, files);
		}
	}
}
