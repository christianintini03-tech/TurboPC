using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TurboPC.Core;

/// <summary>L'ultimo risultato di un test (benchmark.json). La forma del file non va cambiata: lo leggono anche le versioni precedenti.</summary>
public class BenchSaved
{
	public string Text { get; set; } = "";

	public double Value { get; set; }

	public DateTime Date { get; set; }

	public Dictionary<string, double> Metrics { get; set; } = new Dictionary<string, double>();

	public double Spread { get; set; }

	// Avvisi sulle condizioni del PC durante il test (programmi aperti, batteria…).
	public List<string> Warnings { get; set; } = new List<string>();
}

/// <summary>File scambiabile tra PC: risultati e descrizione del PC su cui sono stati misurati.</summary>
public class BenchExportFile
{
	public string App { get; set; } = "TurboPC";

	public string Version { get; set; } = "";

	public int Method { get; set; }

	public DateTime Date { get; set; }

	public Dictionary<string, string> Pc { get; set; } = new Dictionary<string, string>();

	public Dictionary<string, BenchSaved> Results { get; set; } = new Dictionary<string, BenchSaved>();
}

/// <summary>Una riga dello storico (benchmark-storico.json).</summary>
public class BenchHistoryEntry
{
	public DateTime Date { get; set; }

	public string Key { get; set; } = "";

	public Dictionary<string, double> Metrics { get; set; } = new Dictionary<string, double>();
}

/// <summary>Una misura dei test di TurboPC: chiave del test, nome, etichetta, unità, se più alto è meglio, formato.</summary>
public sealed record BenchMetric(string Key, string Name, string Label, string Unit, bool HigherBetter, string Format);

public static class BenchMetrics
{
	// Chiavi con il numero del metodo di misura: i risultati dei test vecchi non vengono mescolati.
	public const string CpuKey = "cpu3";

	public const string RamKey = "ram3";

	public const string GpuKey = "gpu3";

	public const string SysDiskKey = "disk3_sys";

	public const string DiskPrefix = "disk3_";

	public static readonly BenchMetric[] All =
	{
		new BenchMetric(CpuKey, "single", "CPU single-core", "punti", true, "N0"),
		new BenchMetric(CpuKey, "multi", "CPU multi-core", "punti", true, "N0"),
		new BenchMetric(RamKey, "read", "RAM lettura", "GB/s", true, "0.0"),
		new BenchMetric(RamKey, "write", "RAM scrittura", "GB/s", true, "0.0"),
		new BenchMetric(RamKey, "copy", "RAM copia", "GB/s", true, "0.0"),
		new BenchMetric(RamKey, "latency", "RAM latenza", "ns", false, "0.0"),
		new BenchMetric(GpuKey, "tflops", "GPU calcolo", "TFLOPS", true, "0.00"),
		new BenchMetric(GpuKey, "bandwidth", "GPU memoria video", "GB/s", true, "N0"),
		new BenchMetric(SysDiskKey, "seqread", "Disco di Windows: lettura sequenziale", "MB/s", true, "N0"),
		new BenchMetric(SysDiskKey, "seqwrite", "Disco di Windows: scrittura sequenziale", "MB/s", true, "N0"),
		new BenchMetric(SysDiskKey, "rnd1", "Disco di Windows: lettura casuale 4K", "IOPS", true, "N0"),
		new BenchMetric(SysDiskKey, "rndq16", "Disco di Windows: lettura 4K, 16 richieste", "IOPS", true, "N0"),
		new BenchMetric(SysDiskKey, "rndw", "Disco di Windows: scrittura casuale 4K", "IOPS", true, "N0")
	};

	/// <summary>Le misure di un test; quelle di un disco qualsiasi hanno gli stessi nomi del disco di Windows.</summary>
	public static BenchMetric? Find(string key, string name)
	{
		string k = key.StartsWith(DiskPrefix, StringComparison.Ordinal) ? SysDiskKey : key;
		return All.FirstOrDefault((BenchMetric m) => m.Key == k && m.Name == name);
	}

	/// <summary>Nome leggibile di un test.</summary>
	public static string TestName(string key) => key switch
	{
		CpuKey => "Processore",
		RamKey => "RAM",
		GpuKey => "Scheda video",
		SysDiskKey => "Disco di Windows",
		_ when key.StartsWith(DiskPrefix, StringComparison.Ordinal) => "Disco " + key.Substring(DiskPrefix.Length) + ":",
		_ => key
	};
}

/// <summary>Legge lo storico dei benchmark scritto dalla pagina «Benchmark e salute» (sola lettura).</summary>
public static class BenchHistoryFile
{
	public static string DefaultPath => Path.Combine(History.DataDir, "benchmark-storico.json");

	public static List<BenchHistoryEntry> Load(string? file = null)
	{
		try
		{
			string f = file ?? DefaultPath;
			return File.Exists(f) ? JsonSerializer.Deserialize<List<BenchHistoryEntry>>(File.ReadAllText(f)) ?? new List<BenchHistoryEntry>() : new List<BenchHistoryEntry>();
		}
		catch
		{
			return new List<BenchHistoryEntry>();
		}
	}
}

public record BenchScoreResult(double Score, List<string> Missing);

// Punteggio complessivo: media geometrica pesata dei test, rispetto al PC di riferimento (= 1000):
// Ryzen 9 9900X, DDR5-6000, RTX 5070 Ti, SSD NVMe PCIe 4.0.
public static class BenchScore
{
	private record Part(string Key, string Name, string Group, double Ref, double Weight, bool HigherBetter);

	private static readonly Part[] Parts =
	{
		new Part("cpu3", "single", "processore", 1000, 0.15, true),
		new Part("cpu3", "multi", "processore", 12300, 0.15, true),
		new Part("ram3", "read", "RAM", 76, 0.075, true),
		new Part("ram3", "latency", "RAM", 70, 0.075, false),
		new Part("gpu3", "tflops", "scheda video", 28.2, 0.2, true),
		new Part("gpu3", "bandwidth", "scheda video", 745, 0.1, true),
		new Part("disk3_sys", "seqread", "disco di Windows", 7400, 0.05, true),
		new Part("disk3_sys", "seqwrite", "disco di Windows", 6600, 0.05, true),
		new Part("disk3_sys", "rnd1", "disco di Windows", 19000, 0.1, true),
		new Part("disk3_sys", "rndq16", "disco di Windows", 280000, 0.025, true),
		new Part("disk3_sys", "rndw", "disco di Windows", 64000, 0.025, true)
	};

	// Test presenti in un insieme di risultati (chiave + nome della misura).
	public static HashSet<string> Present(Dictionary<string, BenchSaved> results)
	{
		return Parts.Where((Part p) => results.TryGetValue(p.Key, out var s) && s.Metrics.TryGetValue(p.Name, out double v) && v > 0).Select((Part p) => p.Key + "/" + p.Name).ToHashSet();
	}

	// only: se indicato, usa solo questi test (per confrontare PC con test diversi in modo equo).
	public static BenchScoreResult? Compute(Dictionary<string, BenchSaved> results, HashSet<string>? only = null)
	{
		double sumW = 0;
		double sumLog = 0;
		HashSet<string> missing = new HashSet<string>();
		foreach (Part p in Parts)
		{
			if (only != null && !only.Contains(p.Key + "/" + p.Name))
			{
				missing.Add(p.Group);
				continue;
			}
			if (results.TryGetValue(p.Key, out var s) && s.Metrics.TryGetValue(p.Name, out double v) && v > 0)
			{
				double ratio = p.HigherBetter ? (v / p.Ref) : (p.Ref / v);
				sumLog += p.Weight * Math.Log(Math.Max(ratio, 0.001));
				sumW += p.Weight;
			}
			else
			{
				missing.Add(p.Group);
			}
		}
		if (sumW <= 0)
		{
			return null;
		}
		return new BenchScoreResult(Math.Exp(sumLog / sumW) * 1000, missing.ToList());
	}
}
