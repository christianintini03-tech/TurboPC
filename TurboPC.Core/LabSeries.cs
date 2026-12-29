using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TurboPC.Core;

/// <summary>Prove ripetute dello stesso test, da confrontare come un gruppo.</summary>
public sealed class LabSeries
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	public IReadOnlyList<LabRun> Runs { get; }

	public LabRun Last => Runs[^1];

	public string Key => Last.Session.Length > 0 ? Last.Session : Last.Id;

	/// <summary>Le prove dello storico precedente non stanno nell'archivio del Lab: si vedono ma non si modificano.</summary>
	public bool ReadOnly => Last.Id.StartsWith(LabService.HistoryId, StringComparison.Ordinal);

	private LabSeries(IReadOnlyList<LabRun> runs)
	{
		Runs = runs;
	}

	/// <summary>Raggruppa per sessione e metodo, dalla più recente.</summary>
	public static List<LabSeries> Group(IEnumerable<LabRun> runs) => runs
		.GroupBy((LabRun r) => (r.TestId.ToLowerInvariant(), r.Method, r.Session.Length > 0 ? r.Session : r.Id))
		.Select((IGrouping<(string, string, string), LabRun> g) => new LabSeries(g.OrderBy((LabRun r) => r.Date).ToList()))
		.OrderByDescending((LabSeries s) => s.Last.Date).ToList();

	public string OriginText => Last.Origin switch
	{
		DataOrigin.Measured => Last.Conditions.Recorded ? "MISURATO" : "MISURATO • CONDIZIONI NON REGISTRATE",
		DataOrigin.Imported => "IMPORTATO",
		_ => "SCRITTO A MANO"
	};

	public string When => Last.Date.ToString("dd/MM/yyyy HH:mm", It) + (Runs.Count > 1 ? "  •  " + Runs.Count + " prove" : "  •  1 prova") + (Last.Label.Length > 0 ? "  •  " + Last.Label : "");

	/// <summary>Le mediane delle misure presenti in tutte le prove.</summary>
	public List<(LabMetric Metric, double Median)> Medians()
	{
		var list = new List<(LabMetric, double)>();
		foreach (LabMetric m in Last.Metrics)
		{
			List<double> v = Runs.Select((LabRun r) => r.Metrics.FirstOrDefault((LabMetric x) => x.Key == m.Key && x.Unit == m.Unit)).Where((LabMetric? x) => x != null).Select((LabMetric? x) => x!.Value).ToList();
			if (v.Count == Runs.Count)
			{
				list.Add((m, BenchStat.Median(v)));
			}
		}
		return list;
	}

	public static string Number(double v) => v.ToString(Math.Abs(v) >= 1000 ? "N0" : Math.Abs(v) >= 100 ? "0.#" : "0.##", It);

	public string MetricsText => string.Join("  •  ", Medians().Take(6).Select(((LabMetric Metric, double Median) x) => x.Metric.Name + " " + Number(x.Median) + " " + x.Metric.Unit));

	public string SensorsText
	{
		get
		{
			List<SensorStat> all = Runs.SelectMany((LabRun r) => r.Sensors).ToList();
			if (all.Count == 0)
			{
				return Last.Origin == DataOrigin.Measured && !ReadOnly ? "Sensori: nessuna lettura durante la prova" : "";
			}
			return "Sensori (media / massimo): " + string.Join("  •  ", all.GroupBy((SensorStat s) => (s.Key, s.Source)).Select((IGrouping<(string Key, string Source), SensorStat> g) =>
				g.First().Name + " " + Number(g.Average((SensorStat s) => s.Average)) + " / " + Number(g.Max((SensorStat s) => s.Max)) + " " + g.First().Unit));
		}
	}

	public string ConditionsText
	{
		get
		{
			LabConditions c = Last.Conditions;
			var p = new List<string>();
			if (c.CpuLoadBefore is double l)
			{
				p.Add("CPU già occupata al " + Number(l) + "%");
			}
			if (c.OnBattery is bool b)
			{
				p.Add(b ? "a batteria" : "alimentazione da rete");
			}
			if (!string.IsNullOrEmpty(c.PowerPlan))
			{
				p.Add("piano «" + c.PowerPlan + "»");
			}
			if (c.GameMode == true)
			{
				p.Add("modalità gioco attiva");
			}
			if (!string.IsNullOrEmpty(c.Resolution))
			{
				p.Add(c.Resolution);
			}
			if (!string.IsNullOrEmpty(c.Preset))
			{
				p.Add("preset " + c.Preset);
			}
			if (c.DurationSeconds is double d)
			{
				p.Add(Number(d) + " secondi");
			}
			return (p.Count > 0 ? "Condizioni: " + string.Join(", ", p) : "Condizioni non registrate") + ".  Metodo: " + (Last.Method.Length > 0 ? Last.Method : "non indicato") + ".  Fonte: " + Last.Source + "." + (Last.Note.Length > 0 ? "  " + Last.Note : "");
		}
	}

	// La casella della ComboBox del tema mostra ToString().
	public override string ToString() => When + (Last.Origin == DataOrigin.Measured ? "" : "  •  " + OriginText.ToLowerInvariant());
}
