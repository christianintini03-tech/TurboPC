using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TurboPC.Core;

/// <summary>
/// Gli ultimi risultati dei test (benchmark.json: servono a punteggio, esportazione e confronto tra PC) e il punteggio nel tempo
/// (benchmark-storico.json). Le singole prove, con condizioni e sensori, stanno invece nel Benchmark Lab: qui non si scrivono due volte.
/// La forma dei due file non cambia, così li leggono anche le versioni precedenti.
/// </summary>
public sealed class BenchStore
{
	public const string ScoreKey = "score";

	private const int MaxHistory = 1000;

	/// <summary>Un solo punteggio per sessione di test: se l'ultimo è più recente di così, si aggiorna quello.</summary>
	private static readonly TimeSpan ScoreGap = TimeSpan.FromMinutes(30);

	private readonly string _dir;

	private readonly string _systemDisk;

	public Dictionary<string, BenchSaved> Saved { get; }

	private string ResultsFile => Path.Combine(_dir, "benchmark.json");

	private string HistoryFile => Path.Combine(_dir, "benchmark-storico.json");

	public BenchStore(string? dir = null, string? systemDrive = null)
	{
		_dir = dir ?? History.DataDir;
		_systemDisk = BenchMetrics.DiskPrefix + (systemDrive ?? SystemInfo.SystemDrive).TrimEnd(':', '\\');
		Saved = Read<Dictionary<string, BenchSaved>>(ResultsFile) ?? new Dictionary<string, BenchSaved>();
	}

	/// <summary>Le prove salvate fino alla 2.8 e il punteggio nel tempo.</summary>
	public List<BenchHistoryEntry> LoadHistory() => Read<List<BenchHistoryEntry>>(HistoryFile) ?? new List<BenchHistoryEntry>();

	/// <summary>Registra l'ultimo risultato di un test. Un test non riuscito (senza misure) non cancella quello buono di prima.</summary>
	public void Record(string key, LabTestResult r, BenchConditions? conditions, DateTime? date = null)
	{
		if (r.Metrics.Count == 0)
		{
			return;
		}
		DateTime now = date ?? DateTime.Now;
		BenchSaved New() => new BenchSaved
		{
			Text = r.Text,
			Value = r.Metrics.First().Value,
			Date = now,
			Metrics = new Dictionary<string, double>(r.Metrics),
			Spread = r.Spread,
			Warnings = conditions?.Warnings.ToList() ?? new List<string>()
		};
		Saved[key] = New();
		// Il disco di Windows c'è su ogni PC: è quello usato per il punteggio e per il confronto tra PC.
		if (key.Equals(_systemDisk, StringComparison.OrdinalIgnoreCase))
		{
			Saved[BenchMetrics.SysDiskKey] = New();
		}
		Write(ResultsFile, Saved);
		AddScore(now);
	}

	private void AddScore(DateTime now)
	{
		if (BenchScore.Compute(Saved) is not { Missing.Count: 0 } score)
		{
			return;
		}
		List<BenchHistoryEntry> all = LoadHistory();
		if (all.LastOrDefault((BenchHistoryEntry h) => h.Key == ScoreKey) is BenchHistoryEntry last && now - last.Date < ScoreGap)
		{
			all.Remove(last);
		}
		all.Add(new BenchHistoryEntry { Date = now, Key = ScoreKey, Metrics = new Dictionary<string, double> { [ScoreKey] = score.Score } });
		if (all.Count > MaxHistory)
		{
			all.RemoveRange(0, all.Count - MaxHistory);
		}
		Write(HistoryFile, all);
	}

	/// <summary>Come è andata rispetto all'ultimo risultato salvato, o testo vuoto se è il primo. Da chiamare prima di Record.</summary>
	public string CompareWithLast(string key, LabTestResult r)
	{
		if (r.Metrics.Count == 0 || !Saved.TryGetValue(key, out BenchSaved? s) || s.Value <= 0)
		{
			return "";
		}
		(string name, double value) = r.Metrics.First();
		double delta = (value - s.Value) / s.Value * 100.0;
		// Differenze entro la variazione normale delle misure non sono significative.
		if (Math.Abs(delta) < Math.Max(3, s.Spread * 2))
		{
			return "\nRispetto al test del " + s.Date.ToString("dd/MM") + ": praticamente uguale.";
		}
		bool better = BenchMetrics.Find(key, name)?.HigherBetter != false ? delta > 0 : delta < 0;
		return $"\nRispetto al test del {s.Date:dd/MM}: {(delta > 0 ? "+" : "")}{delta:0}% ({(better ? "meglio" : "peggio")}).";
	}

	private static T? Read<T>(string file) where T : class
	{
		if (!File.Exists(file))
		{
			return null;
		}
		// Se non si può aprire l'errore arriva a chi chiama: far finta che sia vuoto porterebbe a sovrascriverlo.
		string text = File.ReadAllText(file);
		try
		{
			return JsonSerializer.Deserialize<T>(text);
		}
		catch (JsonException)
		{
			File.Copy(file, file + ".illeggibile-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
			return null;
		}
	}

	private void Write<T>(string file, T value)
	{
		Directory.CreateDirectory(_dir);
		string tmp = file + ".tmp";
		File.WriteAllText(tmp, JsonSerializer.Serialize(value));
		File.Move(tmp, file, overwrite: true);
	}
}

/// <summary>I risultati dei test spiegati a parole, uguali ovunque si vedano.</summary>
public static class BenchText
{
	public static string Reliability(double spread) => spread < 3
		? $"\nAffidabilità della misura: ottima (±{spread:0.0}%)"
		: spread < 6
			? $"\nAffidabilità della misura: buona (±{spread:0.0}%)"
			: $"\nAffidabilità della misura: bassa (±{spread:0}%): chiudi gli altri programmi e ripeti il test.";

	public static string Conditions(BenchConditions? c) => c == null || c.Warnings.Count == 0 ? "" : "\n⚠ Misurato in condizioni non ideali: " + string.Join(" ", c.Warnings);

	public static string Cpu(CpuResult r, string? name) =>
		$"Processore testato: {name ?? "questo processore"}\nSingle-core: {r.Single:N0} punti ({r.Single / 1000.0 * 100.0:0}% del {Benchmark.CpuRefName})\nMulti-core: {r.Multi:N0} punti ({r.Multi / Benchmark.CpuRefMulti * 100.0:0}% del {Benchmark.CpuRefName}, {r.Threads} thread)\nFascia: {Benchmark.CpuTier(r.Single)}  •  i core insieme rendono {r.Multi / Math.Max(1, r.Single):0.0}× un core solo" + Reliability(r.Spread);

	public static string Ram(RamResult r) => $"Lettura: {r.ReadGBs:0.0} GB/s\nScrittura: {r.WriteGBs:0.0} GB/s\nCopia: {r.CopyGBs:0.0} GB/s\nLatenza: {r.LatencyNs:0.0} ns" + Reliability(r.Spread);

	public static string Gpus(IReadOnlyCollection<GpuResult> list) => list.Count == 0
		? "Nessuna scheda video trovata."
		: string.Join("\n\n", list.Select((GpuResult g) => g.Error != null ? g.Name + ": test non riuscito (" + g.Error + ")" : $"{g.Name}\nCalcolo: {g.Tflops:0.00} TFLOPS  •  memoria video: {g.BandwidthGBs:N0} GB/s" + Reliability(g.Spread)));

	public static string Disk(DiskBenchResult r) =>
		$"Sequenziale: lettura {r.SeqReadMBs:N0} MB/s  •  scrittura {r.SeqWriteMBs:N0} MB/s\nCasuale 4K, 1 richiesta: lettura {r.Rnd4kReadMBs:0.0} MB/s ({r.Rnd4kReadIops:N0} IOPS)\nCasuale 4K, 16 richieste: lettura {r.Rnd4kQdReadMBs:N0} MB/s ({r.Rnd4kQdReadIops:N0} IOPS)\nCasuale 4K: scrittura {r.Rnd4kWriteMBs:0.0} MB/s ({r.Rnd4kWriteIops:N0} IOPS)" + Reliability(r.Spread);

	/// <summary>Andamento dal primo all'ultimo valore: serve a vedere se il PC peggiora nel tempo.</summary>
	public static string Trend(IReadOnlyList<(DateTime Date, double Value)> p, bool higherBetter)
	{
		if (p.Count == 0)
		{
			return "";
		}
		if (p.Count == 1)
		{
			return $"Una sola prova, del {p[0].Date:dd/MM/yyyy}. Ripetila nel tempo (per esempio dopo un aggiornamento) per vedere l'andamento.";
		}
		double pct = p[0].Value > 0 ? (p[^1].Value - p[0].Value) / p[0].Value * 100 : 0;
		string trend = Math.Abs(pct) < 3 ? "stabile" : $"{(pct > 0 ? "+" : "")}{pct:0}% ({(pct > 0 == higherBetter ? "migliorato" : "peggiorato")})";
		return $"{p.Count} prove dal {p[0].Date:dd/MM/yyyy} al {p[^1].Date:dd/MM/yyyy}: dalla prima all'ultima {trend}.";
	}
}
