using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TurboPC.Core;

/// <summary>Da dove viene un risultato. Un valore importato o scritto a mano non viene mai mescolato con quelli misurati.</summary>
public enum DataOrigin
{
	Measured,
	Imported,
	Manual
}

/// <summary>Una misura di una prova.</summary>
public sealed class LabMetric
{
	public string Key { get; set; } = "";

	public string Name { get; set; } = "";

	public string Unit { get; set; } = "";

	public double Value { get; set; }

	public bool HigherIsBetter { get; set; } = true;
}

/// <summary>Riassunto di un sensore durante una prova. Esiste solo se il sensore ha dato letture vere: niente letture = niente voce.</summary>
public sealed class SensorStat
{
	public string Key { get; set; } = "";

	public string Name { get; set; } = "";

	public string Unit { get; set; } = "";

	/// <summary>Chi ha dato il valore (per esempio «NVML (driver NVIDIA)» o «MSI Afterburner»).</summary>
	public string Source { get; set; } = "";

	public double Average { get; set; }

	public double Min { get; set; }

	public double Max { get; set; }

	public int Samples { get; set; }
}

/// <summary>Condizioni della prova. Null = non registrato (non vuol dire «a posto»).</summary>
public sealed class LabConditions
{
	/// <summary>Falso per risultati importati, scritti a mano o fatti con versioni che non salvavano le condizioni.</summary>
	public bool Recorded { get; set; }

	/// <summary>CPU usata dagli altri programmi un attimo prima della prova (%).</summary>
	public double? CpuLoadBefore { get; set; }

	public bool? OnBattery { get; set; }

	public string? PowerPlan { get; set; }

	/// <summary>Modalità gioco di TurboPC attiva.</summary>
	public bool? GameMode { get; set; }

	/// <summary>Solo per i giochi.</summary>
	public string? Resolution { get; set; }

	public string? Preset { get; set; }

	public double? DurationSeconds { get; set; }
}

/// <summary>Una prova del Benchmark Lab.</summary>
public sealed class LabRun
{
	public string Id { get; set; } = Guid.NewGuid().ToString("N");

	public DateTime Date { get; set; }

	/// <summary>Cosa è stato provato («cpu3», «disk3_C», «fps:cod», «cdm:C»…): si confrontano solo prove con lo stesso valore.</summary>
	public string TestId { get; set; } = "";

	public string TestName { get; set; } = "";

	/// <summary>Versione del metodo di misura o del programma: metodi diversi non sono confrontabili.</summary>
	public string Method { get; set; } = "";

	public DataOrigin Origin { get; set; }

	/// <summary>Programma o file da cui arriva il risultato.</summary>
	public string Source { get; set; } = "";

	public List<LabMetric> Metrics { get; set; } = new List<LabMetric>();

	/// <summary>Variazione interna delle misure ripetute dentro la prova (±%), se il test la calcola.</summary>
	public double? Spread { get; set; }

	public List<SensorStat> Sensors { get; set; } = new List<SensorStat>();

	public LabConditions Conditions { get; set; } = new LabConditions();

	/// <summary>Fotografia del PC valida al momento della prova.</summary>
	public string? SnapshotId { get; set; }

	/// <summary>Prove ripetute una dopo l'altra hanno lo stesso valore.</summary>
	public string Session { get; set; } = "";

	/// <summary>Etichetta scritta dall'utente (per esempio «prima del driver 621»).</summary>
	public string Label { get; set; } = "";

	public string Note { get; set; } = "";
}

/// <summary>Un dato della fotografia del PC. Value null = non si è potuto leggere.</summary>
public sealed class SnapshotFact
{
	public string Key { get; set; } = "";

	public string Group { get; set; } = "";

	public string Name { get; set; } = "";

	public string? Value { get; set; }
}

/// <summary>Fotografia di hardware, Windows, driver e impostazioni che contano per le prestazioni.</summary>
public sealed class MachineSnapshot
{
	public const string Hardware = "Hardware";

	public const string Windows = "Windows";

	public const string Drivers = "Driver";

	public const string Settings = "Impostazioni";

	public string Id { get; set; } = Guid.NewGuid().ToString("N");

	public DateTime Date { get; set; }

	public string Label { get; set; } = "";

	public DateTime BootTime { get; set; }

	public List<SnapshotFact> Facts { get; set; } = new List<SnapshotFact>();

	public string? Get(string key) => Facts.FirstOrDefault((SnapshotFact f) => f.Key == key)?.Value;

	/// <summary>Vero se le due fotografie dicono le stesse cose (data ed etichetta escluse).</summary>
	public bool SameAs(MachineSnapshot other) => SnapshotDiff.Compare(this, other).Count == 0;
}

public enum ChangeKind
{
	Changed,
	Added,
	Removed,

	/// <summary>Uno dei due valori non si è potuto leggere: non si sa se è cambiato.</summary>
	Unknown
}

public sealed record SnapshotChange(string Group, string Name, string? Before, string? After, ChangeKind Kind)
{
	public string Text => Kind switch
	{
		ChangeKind.Added => Name + ": nuovo (" + After + ")",
		ChangeKind.Removed => Name + ": non c'è più (era " + Before + ")",
		ChangeKind.Unknown => Name + ": non verificabile (" + (Before == null ? "prima" : "dopo") + " non letto)",
		_ => Name + ": " + Before + " → " + After
	};
}

public static class SnapshotDiff
{
	public static List<SnapshotChange> Compare(MachineSnapshot before, MachineSnapshot after)
	{
		var list = new List<SnapshotChange>();
		Dictionary<string, SnapshotFact> a = Index(before);
		Dictionary<string, SnapshotFact> b = Index(after);
		foreach (SnapshotFact f in before.Facts.Where((SnapshotFact f) => a[f.Key] == f))
		{
			if (!b.TryGetValue(f.Key, out SnapshotFact? g))
			{
				list.Add(new SnapshotChange(f.Group, f.Name, f.Value, null, ChangeKind.Removed));
			}
			else if (f.Value == null != (g.Value == null))
			{
				list.Add(new SnapshotChange(f.Group, f.Name, f.Value, g.Value, ChangeKind.Unknown));
			}
			else if (!string.Equals(f.Value, g.Value, StringComparison.Ordinal))
			{
				list.Add(new SnapshotChange(f.Group, g.Name, f.Value, g.Value, ChangeKind.Changed));
			}
		}
		foreach (SnapshotFact g in after.Facts.Where((SnapshotFact g) => b[g.Key] == g && !a.ContainsKey(g.Key)))
		{
			list.Add(new SnapshotChange(g.Group, g.Name, null, g.Value, ChangeKind.Added));
		}
		return list;
	}

	private static Dictionary<string, SnapshotFact> Index(MachineSnapshot s)
	{
		var d = new Dictionary<string, SnapshotFact>(StringComparer.OrdinalIgnoreCase);
		foreach (SnapshotFact f in s.Facts)
		{
			d.TryAdd(f.Key, f);
		}
		return d;
	}
}

/// <summary>Un aggiornamento fatto da TurboPC di cui manca ancora la fotografia «dopo».</summary>
public sealed class PendingUpdate
{
	public DateTime Date { get; set; }

	public string BeforeId { get; set; } = "";

	public string What { get; set; } = "";

	public DateTime BootTime { get; set; }

	/// <summary>I driver nuovi si vedono solo dopo il riavvio: la fotografia «dopo» si fa allora.</summary>
	public bool NeedsReboot { get; set; }
}

/// <summary>
/// Archivio locale del Benchmark Lab (cartella «lab» nei dati di TurboPC). File nuovi: quelli delle versioni precedenti non cambiano forma.
/// Un file illeggibile viene messo da parte, mai sovrascritto.
/// </summary>
public sealed class LabStore
{
	public const int MaxRuns = 1000;

	public const int MaxSnapshots = 200;

	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
	{
		WriteIndented = true,
		Converters = { new JsonStringEnumConverter() }
	};

	private static readonly object Gate = new object();

	private readonly string _dir;

	public LabStore(string? dir = null)
	{
		_dir = dir ?? Path.Combine(History.DataDir, "lab");
	}

	public string Folder => _dir;

	private string RunsFile => Path.Combine(_dir, "prove.json");

	private string SnapshotsFile => Path.Combine(_dir, "fotografie.json");

	private string PendingFile => Path.Combine(_dir, "in-attesa.json");

	public List<LabRun> Runs()
	{
		lock (Gate)
		{
			return Read<List<LabRun>>(RunsFile) ?? new List<LabRun>();
		}
	}

	public List<MachineSnapshot> Snapshots()
	{
		lock (Gate)
		{
			return Read<List<MachineSnapshot>>(SnapshotsFile) ?? new List<MachineSnapshot>();
		}
	}

	public void Add(params LabRun[] runs)
	{
		lock (Gate)
		{
			List<LabRun> all = Runs();
			all.AddRange(runs);
			if (all.Count > MaxRuns)
			{
				all = all.OrderBy((LabRun r) => r.Date).Skip(all.Count - MaxRuns).ToList();
			}
			Write(RunsFile, all);
		}
	}

	public void Update(LabRun run)
	{
		lock (Gate)
		{
			List<LabRun> all = Runs();
			int i = all.FindIndex((LabRun r) => r.Id == run.Id);
			if (i >= 0)
			{
				all[i] = run;
				Write(RunsFile, all);
			}
		}
	}

	public void DeleteRuns(IReadOnlyCollection<string> ids)
	{
		lock (Gate)
		{
			List<LabRun> all = Runs();
			if (all.RemoveAll((LabRun r) => ids.Contains(r.Id)) > 0)
			{
				Write(RunsFile, all);
			}
		}
	}

	/// <summary>
	/// Salva la fotografia. Senza etichetta, se l'ultima dice le stesse cose si riusa quella (niente doppioni a ogni prova).
	/// Restituisce la fotografia valida.
	/// </summary>
	public MachineSnapshot AddSnapshot(MachineSnapshot s)
	{
		lock (Gate)
		{
			List<MachineSnapshot> all = Snapshots();
			MachineSnapshot? last = all.OrderByDescending((MachineSnapshot x) => x.Date).FirstOrDefault();
			if (s.Label.Length == 0 && last != null && last.SameAs(s))
			{
				return last;
			}
			all.Add(s);
			if (all.Count > MaxSnapshots)
			{
				// Via le più vecchie che nessuna prova usa.
				HashSet<string?> used = Runs().Select((LabRun r) => r.SnapshotId).ToHashSet();
				foreach (MachineSnapshot old in all.OrderBy((MachineSnapshot x) => x.Date).Where((MachineSnapshot x) => !used.Contains(x.Id) && x != s).Take(all.Count - MaxSnapshots).ToList())
				{
					all.Remove(old);
				}
			}
			Write(SnapshotsFile, all);
			return s;
		}
	}

	public PendingUpdate? Pending()
	{
		lock (Gate)
		{
			return Read<PendingUpdate>(PendingFile);
		}
	}

	public void SetPending(PendingUpdate? p)
	{
		lock (Gate)
		{
			if (p == null)
			{
				File.Delete(PendingFile);
			}
			else
			{
				Write(PendingFile, p);
			}
		}
	}

	private T? Read<T>(string file) where T : class
	{
		if (!File.Exists(file))
		{
			return null;
		}
		// Se il file non si può aprire l'errore arriva a chi chiama: far finta che sia vuoto porterebbe a sovrascriverlo.
		string text = File.ReadAllText(file);
		try
		{
			return JsonSerializer.Deserialize<T>(text, Json);
		}
		catch (JsonException)
		{
			File.Move(file, file + ".illeggibile-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
			return null;
		}
	}

	private void Write<T>(string file, T value)
	{
		Directory.CreateDirectory(_dir);
		string tmp = file + ".tmp";
		File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
		File.Move(tmp, file, overwrite: true);
	}
}
