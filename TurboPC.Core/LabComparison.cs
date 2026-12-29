using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TurboPC.Core;

public enum Comparability
{
	/// <summary>Stesso test, stesso metodo, condizioni registrate e compatibili.</summary>
	Comparable,

	/// <summary>I numeri si vedono, ma manca qualcosa per dire che il confronto vale: nessun giudizio.</summary>
	NotVerifiable,

	/// <summary>Le due prove misurano cose diverse o in condizioni diverse.</summary>
	NotComparable
}

public enum MetricVerdict
{
	NoVerdict,
	Same,
	Better,
	Worse
}

/// <summary>Una misura confrontata. I valori sono mediane delle prove del gruppo.</summary>
public sealed record LabDelta(string Name, string Unit, double Before, double After, double? ChangePercent, double NoisePercent, bool HigherIsBetter, MetricVerdict Verdict);

/// <summary>Un sensore confrontato (temperatura, consumo, frequenza). Null = non misurato in quel gruppo.</summary>
public sealed record SensorDelta(string Name, string Unit, double? Before, double? After, double? MaxBefore, double? MaxAfter, string Note);

/// <summary>Confronto tra due gruppi di prove dello stesso test («prima» e «dopo»).</summary>
public sealed class LabComparison
{
	/// <summary>Sotto questa variazione due prove sono considerate uguali anche se le misure sembrano molto stabili.</summary>
	public const double MinNoisePercent = 3.0;

	/// <summary>Oltre questo carico degli altri programmi il risultato è disturbato (stessa soglia degli avvisi delle prove).</summary>
	public const double BusyCpuPercent = 12.0;

	/// <summary>Con meno prove per gruppo il risultato è provvisorio.</summary>
	public const int EnoughRuns = 3;

	public Comparability Status { get; init; }

	/// <summary>Perché non si possono confrontare.</summary>
	public List<string> Blocking { get; init; } = new List<string>();

	/// <summary>Cosa manca per poterlo verificare.</summary>
	public List<string> Unverified { get; init; } = new List<string>();

	public List<string> Warnings { get; init; } = new List<string>();

	public List<LabDelta> Metrics { get; init; } = new List<LabDelta>();

	public List<SensorDelta> Sensors { get; init; } = new List<SensorDelta>();

	/// <summary>Cosa è cambiato nel PC tra le due fotografie.</summary>
	public List<SnapshotChange> Changes { get; init; } = new List<SnapshotChange>();

	public bool Provisional { get; init; }

	public string Headline { get; init; } = "";

	public static LabComparison Compare(IReadOnlyList<LabRun> before, IReadOnlyList<LabRun> after, IReadOnlyList<MachineSnapshot>? snapshots = null)
	{
		var blocking = new List<string>();
		var unverified = new List<string>();
		var warnings = new List<string>();
		if (before.Count == 0 || after.Count == 0)
		{
			blocking.Add("Serve almeno una prova «prima» e una «dopo».");
			return new LabComparison { Status = Comparability.NotComparable, Blocking = blocking, Headline = "Manca una delle due prove" };
		}
		List<LabRun> all = before.Concat(after).ToList();
		if (before.Any((LabRun r) => after.Any((LabRun q) => q.Id == r.Id)))
		{
			blocking.Add("La stessa prova è sia in «prima» sia in «dopo».");
		}
		if (all.Select((LabRun r) => r.TestId.ToLowerInvariant()).Distinct().Count() > 1)
		{
			blocking.Add("Test diversi: " + string.Join(", ", all.Select((LabRun r) => "«" + r.TestName + "»").Distinct()) + ".");
		}
		else if (all.Select((LabRun r) => r.Method).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
		{
			if (all.Any((LabRun r) => string.IsNullOrWhiteSpace(r.Method)))
			{
				unverified.Add("In una prova non è indicata la versione del test: non si sa se il metodo è lo stesso.");
			}
			else
			{
				blocking.Add("Metodo o versione del test diversi: " + string.Join(", ", all.Select((LabRun r) => "«" + r.Method + "»").Distinct()) + ".");
			}
		}
		if (all.Select((LabRun r) => r.Origin).Distinct().Count() > 1)
		{
			unverified.Add("Una parte dei risultati è misurata da TurboPC e una parte no (importata o scritta a mano).");
		}
		else if (all[0].Origin == DataOrigin.Manual)
		{
			unverified.Add("Risultati scritti a mano: TurboPC non può verificarli.");
		}

		CheckConditions(before, after, all, blocking, unverified, warnings);
		List<SnapshotChange> changes = CheckSnapshots(before, after, snapshots, unverified, warnings);

		List<LabDelta> metrics = blocking.Count > 0 && all.Select((LabRun r) => r.TestId.ToLowerInvariant()).Distinct().Count() > 1
			? new List<LabDelta>()
			: Deltas(before, after, judge: blocking.Count == 0 && unverified.Count == 0);
		if (metrics.Count == 0 && blocking.Count == 0)
		{
			blocking.Add("Le due prove non hanno misure in comune.");
		}
		Comparability status = blocking.Count > 0 ? Comparability.NotComparable : unverified.Count > 0 ? Comparability.NotVerifiable : Comparability.Comparable;
		bool provisional = before.Count < EnoughRuns || after.Count < EnoughRuns;
		if (status == Comparability.Comparable && provisional)
		{
			warnings.Add("Risultato provvisorio: servono almeno " + EnoughRuns + " prove per parte (ora " + before.Count + " e " + after.Count + ").");
		}
		return new LabComparison
		{
			Status = status,
			Blocking = blocking,
			Unverified = unverified,
			Warnings = warnings,
			Metrics = metrics,
			Sensors = SensorDeltas(before, after),
			Changes = changes,
			Provisional = provisional,
			Headline = Title(status, metrics, provisional)
		};
	}

	private static string Title(Comparability status, List<LabDelta> metrics, bool provisional)
	{
		if (status == Comparability.NotComparable)
		{
			return "Risultati non confrontabili";
		}
		if (status == Comparability.NotVerifiable)
		{
			return "Confronto non verificabile";
		}
		bool better = metrics.Any((LabDelta m) => m.Verdict == MetricVerdict.Better);
		bool worse = metrics.Any((LabDelta m) => m.Verdict == MetricVerdict.Worse);
		string t = better && worse ? "In parte meglio, in parte peggio" : better ? "Meglio" : worse ? "Peggio" : "Nessuna differenza misurabile";
		return provisional ? t + " (provvisorio)" : t;
	}

	private static void CheckConditions(IReadOnlyList<LabRun> before, IReadOnlyList<LabRun> after, List<LabRun> all, List<string> blocking, List<string> unverified, List<string> warnings)
	{
		int missing = all.Count((LabRun r) => !r.Conditions.Recorded);
		if (missing > 0)
		{
			unverified.Add(missing == all.Count ? "Condizioni non registrate per nessuna prova." : "Condizioni non registrate per " + missing + " prove su " + all.Count + ".");
		}
		void Same(string what, Func<LabConditions, string?> get, bool block, bool onlyIfKnown)
		{
			List<string?> v = all.Select((LabRun r) => get(r.Conditions)?.Trim()).ToList();
			List<string> known = v.Where((string? x) => !string.IsNullOrEmpty(x)).Select((string? x) => x!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			if (known.Count > 1)
			{
				(block ? blocking : warnings).Add(what + " diverso tra le prove: " + string.Join(", ", known.Select((string k) => "«" + k + "»")) + (block ? "." : ". La differenza può dipendere anche da questo."));
			}
			else if (!onlyIfKnown && v.Any(string.IsNullOrEmpty))
			{
				warnings.Add(what + " non indicato: non si può verificare che sia lo stesso.");
			}
		}
		bool game = all.Any((LabRun r) => r.TestId.StartsWith("fps:", StringComparison.OrdinalIgnoreCase));
		Same("Risoluzione", (LabConditions c) => c.Resolution, block: true, onlyIfKnown: !game);
		Same("Preset grafico", (LabConditions c) => c.Preset, block: true, onlyIfKnown: !game);
		Same("Alimentazione", (LabConditions c) => c.OnBattery is bool b ? (b ? "a batteria" : "da rete") : null, block: true, onlyIfKnown: true);
		Same("Piano energetico", (LabConditions c) => c.PowerPlan, block: false, onlyIfKnown: true);
		Same("Modalità gioco", (LabConditions c) => c.GameMode is bool b ? (b ? "attiva" : "spenta") : null, block: false, onlyIfKnown: true);

		static bool Busy(LabRun r) => r.Conditions.CpuLoadBefore > BusyCpuPercent;
		int busyB = before.Count(Busy);
		int busyA = after.Count(Busy);
		if (busyB > 0 && busyA == 0 || busyA > 0 && busyB == 0)
		{
			blocking.Add("PC occupato da altri programmi solo nelle prove «" + (busyB > 0 ? "prima" : "dopo") + "» (CPU oltre il " + BusyCpuPercent + "% prima del test).");
		}
		else if (busyB + busyA > 0)
		{
			warnings.Add("In alcune prove il PC era occupato da altri programmi: i risultati sono disturbati.");
		}
		List<double> durations = all.Where((LabRun r) => r.Conditions.DurationSeconds > 0).Select((LabRun r) => r.Conditions.DurationSeconds!.Value).ToList();
		if (game && durations.Count > 0)
		{
			if (durations.Min() < FrameCaptureReader.MinSeconds)
			{
				warnings.Add("Una registrazione dura meno di " + FrameCaptureReader.MinSeconds + " secondi.");
			}
			if (durations.Max() > 0 && (durations.Max() - durations.Min()) / durations.Max() > 0.25)
			{
				warnings.Add("Le registrazioni hanno durate molto diverse.");
			}
		}
	}

	private static List<SnapshotChange> CheckSnapshots(IReadOnlyList<LabRun> before, IReadOnlyList<LabRun> after, IReadOnlyList<MachineSnapshot>? snapshots, List<string> unverified, List<string> warnings)
	{
		MachineSnapshot? Find(LabRun r) => r.SnapshotId == null ? null : snapshots?.FirstOrDefault((MachineSnapshot s) => s.Id == r.SnapshotId);
		foreach ((string label, IReadOnlyList<LabRun> group) in new[] { ("prima", before), ("dopo", after) })
		{
			List<MachineSnapshot> known = group.Select(Find).Where((MachineSnapshot? s) => s != null).Select((MachineSnapshot? s) => s!).ToList();
			if (known.Count > 1 && known.Skip(1).Any((MachineSnapshot s) => !known[0].SameAs(s)))
			{
				warnings.Add("Il PC è cambiato tra le prove del gruppo «" + label + "»: meglio usare prove fatte nella stessa situazione.");
			}
		}
		MachineSnapshot? a = Find(before[^1]);
		MachineSnapshot? b = Find(after[^1]);
		if (a == null || b == null)
		{
			unverified.Add("Manca la fotografia del PC (Windows, driver, hardware) di " + (a == null && b == null ? "entrambe le parti" : a == null ? "«prima»" : "«dopo»") + ".");
			return new List<SnapshotChange>();
		}
		List<SnapshotChange> changes = SnapshotDiff.Compare(a, b);
		int real = changes.Count((SnapshotChange c) => c.Kind != ChangeKind.Unknown);
		if (real > 1)
		{
			warnings.Add("Tra «prima» e «dopo» sono cambiate " + real + " cose nel PC: la differenza non si può attribuire a una sola.");
		}
		if (changes.Any((SnapshotChange c) => c.Kind == ChangeKind.Unknown))
		{
			warnings.Add("Alcuni dati del PC non si sono potuti leggere in una delle due fotografie.");
		}
		return changes;
	}

	private static List<LabDelta> Deltas(IReadOnlyList<LabRun> before, IReadOnlyList<LabRun> after, bool judge)
	{
		var list = new List<LabDelta>();
		foreach (LabMetric m in before[0].Metrics)
		{
			List<double> x = Values(before, m);
			List<double> y = Values(after, m);
			// La misura deve esserci in tutte le prove, con la stessa unità.
			if (x.Count != before.Count || y.Count != after.Count)
			{
				continue;
			}
			double a = BenchStat.Median(x);
			double b = BenchStat.Median(y);
			double? change = a != 0 ? (b - a) / Math.Abs(a) * 100.0 : (b == 0 ? 0 : null);
			double noise = Math.Max(MinNoisePercent, GroupSpread(before, x) + GroupSpread(after, y));
			MetricVerdict v = MetricVerdict.NoVerdict;
			if (judge && change is double c)
			{
				v = Math.Abs(c) < noise ? MetricVerdict.Same : c > 0 == m.HigherIsBetter ? MetricVerdict.Better : MetricVerdict.Worse;
			}
			list.Add(new LabDelta(m.Name, m.Unit, a, b, change, noise, m.HigherIsBetter, v));
		}
		return list;
	}

	private static List<double> Values(IReadOnlyList<LabRun> runs, LabMetric m) =>
		runs.Select((LabRun r) => r.Metrics.FirstOrDefault((LabMetric x) => x.Key == m.Key && x.Unit == m.Unit)).Where((LabMetric? x) => x != null && double.IsFinite(x.Value)).Select((LabMetric? x) => x!.Value).ToList();

	/// <summary>
	/// Quanto ballano i risultati di un gruppo (±% della mediana): con più prove, metà della distanza tra la più bassa e la più alta;
	/// con una sola, la variazione interna calcolata dal test (se c'è). Si usa la più grande delle due.
	/// </summary>
	private static double GroupSpread(IReadOnlyList<LabRun> runs, List<double> values)
	{
		double inner = runs.Select((LabRun r) => r.Spread ?? 0).DefaultIfEmpty(0).Max();
		double median = Math.Abs(BenchStat.Median(values));
		double between = values.Count > 1 && median > 0 ? (values.Max() - values.Min()) / 2.0 / median * 100.0 : 0;
		return Math.Max(inner, between);
	}

	private static List<SensorDelta> SensorDeltas(IReadOnlyList<LabRun> before, IReadOnlyList<LabRun> after)
	{
		var list = new List<SensorDelta>();
		foreach (string key in before.Concat(after).SelectMany((LabRun r) => r.Sensors).Select((SensorStat s) => s.Key).Distinct())
		{
			List<SensorStat> x = before.SelectMany((LabRun r) => r.Sensors).Where((SensorStat s) => s.Key == key).ToList();
			List<SensorStat> y = after.SelectMany((LabRun r) => r.Sensors).Where((SensorStat s) => s.Key == key).ToList();
			SensorStat any = x.FirstOrDefault() ?? y[0];
			List<string> sources = x.Concat(y).Select((SensorStat s) => s.Source).Distinct().ToList();
			string note = x.Count == 0 ? "non misurato prima" : y.Count == 0 ? "non misurato dopo" : sources.Count > 1 ? "fonti diverse: non confrontabile" : any.Source;
			list.Add(new SensorDelta(any.Name, any.Unit,
				x.Count == 0 ? null : BenchStat.Median(x.Select((SensorStat s) => s.Average).ToList()), y.Count == 0 ? null : BenchStat.Median(y.Select((SensorStat s) => s.Average).ToList()),
				x.Count == 0 ? null : x.Max((SensorStat s) => s.Max), y.Count == 0 ? null : y.Max((SensorStat s) => s.Max), note));
		}
		return list;
	}

	/// <summary>Riassunto da copiare o salvare.</summary>
	public string ToText(string testName)
	{
		CultureInfo it = CultureInfo.GetCultureInfo("it-IT");
		var sb = new System.Text.StringBuilder();
		sb.AppendLine("TurboPC Benchmark Lab — " + testName);
		sb.AppendLine(Headline);
		foreach (LabDelta m in Metrics)
		{
			sb.AppendLine(m.Name + ": " + m.Before.ToString("0.##", it) + " → " + m.After.ToString("0.##", it) + " " + m.Unit + (m.ChangePercent is double c ? " (" + c.ToString("+0.0;-0.0;0.0", it) + "%, margine ±" + m.NoisePercent.ToString("0.0", it) + "%)" : ""));
		}
		foreach (SensorDelta s in Sensors)
		{
			string V(double? v) => v is double d ? d.ToString("0.#", it) : "n.d.";
			sb.AppendLine(s.Name + ": media " + V(s.Before) + " → " + V(s.After) + " " + s.Unit + ", massimo " + V(s.MaxBefore) + " → " + V(s.MaxAfter) + " [" + s.Note + "]");
		}
		foreach (string t in Blocking.Concat(Unverified).Concat(Warnings))
		{
			sb.AppendLine("! " + t);
		}
		foreach (SnapshotChange c in Changes)
		{
			sb.AppendLine("Cambiato: " + c.Text);
		}
		return sb.ToString();
	}
}
