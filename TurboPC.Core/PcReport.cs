using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TurboPC.Core;

/// <summary>Rapporto di testo della scheda «Hardware e sensori»: solo dati letti, senza nome del PC, utente o numeri di serie.</summary>
public static class PcReport
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	public static string StatusText(DriverVerdict? v) => v == null ? "non verificato" : v.Status switch
	{
		DriverStatus.UpToDate => "ultima versione",
		DriverStatus.UpdateAvailable => "disponibile " + (v.Latest ?? "una versione più nuova"),
		DriverStatus.NothingOffered => "Windows Update non propone altro",
		_ => "non verificato"
	};

	public static string SourceText(DriverVerdict? v) => v == null ? "" : v.Source + ", " + v.CheckedAt.ToString("dd/MM/yyyy HH:mm", It);

	public static string Build(string version, IEnumerable<(string Label, string Value)> hardware, IReadOnlyList<DriverGroup>? drivers, IReadOnlyDictionary<string, DriverVerdict> verdicts, StabilityReport? stability, IReadOnlyList<SensorReading> sensors, DateTime now)
	{
		var sb = new StringBuilder();
		sb.AppendLine("TurboPC " + version + " – rapporto del " + now.ToString("dd/MM/yyyy HH:mm", It));
		sb.AppendLine();
		sb.AppendLine("== Hardware ==");
		foreach ((string l, string v) in hardware)
		{
			sb.AppendLine(l + ": " + v.Replace("\n", "; "));
		}
		sb.AppendLine();
		sb.AppendLine("== Driver dei produttori ==");
		if (drivers == null)
		{
			sb.AppendLine("Elenco non leggibile.");
		}
		foreach (DriverGroup g in drivers ?? Array.Empty<DriverGroup>())
		{
			DriverVerdict? v = DriverVerdictStore.For(g, verdicts);
			sb.AppendLine(g.ClassLabel + " | " + g.Name + " | " + g.Provider + " | installata " + SnapshotReader.FriendlyVersion(g) + (g.Date is DateTime d ? " del " + d.ToString("dd/MM/yyyy", It) : "") + " | " + StatusText(v) + (v == null ? "" : " (" + SourceText(v) + ")"));
		}
		sb.AppendLine();
		sb.AppendLine("== Stabilità ==");
		if (stability == null)
		{
			sb.AppendLine("Non letta.");
		}
		else
		{
			sb.AppendLine(stability.Coverage);
			foreach (StabilityKind k in Enum.GetValues<StabilityKind>())
			{
				sb.AppendLine(StabilityReport.Name(k) + ": " + (stability.Count(k)?.ToString(It) ?? "non leggibile"));
			}
			foreach (StabilityEvent e in stability.Events.Take(100))
			{
				sb.AppendLine("  " + e.Time.ToString("dd/MM/yyyy HH:mm:ss", It) + "  " + StabilityReport.Name(e.Kind) + (e.Detail.Length > 0 ? ": " + e.Detail : ""));
			}
		}
		sb.AppendLine();
		sb.AppendLine("== Sensori in questo momento ==");
		foreach (SensorReading r in sensors)
		{
			sb.AppendLine(r.Name + ": " + LabSeries.Number(r.Value) + " " + r.Unit + " [" + r.Source + "]");
		}
		foreach ((string n, string why) in SensorHub.Missing(sensors))
		{
			sb.AppendLine(n + ": non disponibile (" + why + ")");
		}
		return sb.ToString();
	}
}
