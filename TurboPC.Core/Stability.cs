using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;

namespace TurboPC.Core;

public enum StabilityKind
{
	Bsod,
	PowerLoss,
	Whea,
	WheaCorrected,
	GpuReset,
	AppCrash,
	AppHang,
	Disk
}

public sealed record StabilityEvent(DateTime Time, StabilityKind Kind, string Detail);

/// <summary>Quante volte è successo ogni tipo di problema nel periodo coperto dai registri di Windows.</summary>
public sealed class StabilityReport
{
	/// <summary>Uno spegnimento lascia più eventi vicini (1001, 41, 6008): entro questo tempo sono lo stesso episodio.</summary>
	private static readonly TimeSpan SameEpisode = TimeSpan.FromMinutes(10);

	public DateTime From { get; init; }

	public DateTime To { get; init; }

	public int DaysAsked { get; init; }

	/// <summary>Da quando ci sono dati nei due registri. Null = registro non leggibile.</summary>
	public DateTime? SystemSince { get; init; }

	public DateTime? ApplicationSince { get; init; }

	public List<StabilityEvent> Events { get; init; } = new List<StabilityEvent>();

	public bool SystemReadable => SystemSince != null;

	public bool ApplicationReadable => ApplicationSince != null;

	public static bool NeedsApplicationLog(StabilityKind k) => k is StabilityKind.AppCrash or StabilityKind.AppHang;

	/// <summary>Null se il registro che serve non si è potuto leggere: non è «zero problemi».</summary>
	public int? Count(StabilityKind k) => (NeedsApplicationLog(k) ? ApplicationReadable : SystemReadable) ? Events.Count((StabilityEvent e) => e.Kind == k) : null;

	/// <summary>Giorni davvero coperti (il registro può essere stato svuotato o essere più corto del periodo chiesto).</summary>
	public double CoveredDays(StabilityKind k)
	{
		DateTime? since = NeedsApplicationLog(k) ? ApplicationSince : SystemSince;
		return since == null ? 0 : Math.Max(0, (To - (since > From ? since.Value : From)).TotalDays);
	}

	/// <summary>Vero se i registri partono dopo l'inizio del periodo chiesto.</summary>
	public bool Partial => SystemSince > From.AddHours(1) || ApplicationSince > From.AddHours(1);

	public string Coverage
	{
		get
		{
			CultureInfo it = CultureInfo.GetCultureInfo("it-IT");
			if (!SystemReadable && !ApplicationReadable)
			{
				return "I registri di Windows non si possono leggere: nessun dato.";
			}
			string s = "Periodo chiesto: ultimi " + DaysAsked + " giorni.";
			if (Partial)
			{
				DateTime since = new[] { SystemSince, ApplicationSince }.Where((DateTime? d) => d != null).Max()!.Value;
				s += " I registri di Windows però partono dal " + since.ToString("dd/MM/yyyy 'alle' HH:mm", it) + " (sono stati svuotati o i dati più vecchi sono già stati eliminati): prima di allora non si può sapere niente.";
			}
			if (!SystemReadable)
			{
				s += " Registro «Sistema» non leggibile.";
			}
			if (!ApplicationReadable)
			{
				s += " Registro «Applicazioni» non leggibile.";
			}
			return s;
		}
	}

	public static StabilityReport Build(IEnumerable<StabilityEvent> raw, int days, DateTime now, DateTime? systemSince, DateTime? applicationSince)
	{
		DateTime from = now.AddDays(-days);
		List<StabilityEvent> all = raw.Where((StabilityEvent e) => e.Time >= from && e.Time <= now.AddMinutes(1)).OrderBy((StabilityEvent e) => e.Time).ToList();
		var keep = new List<StabilityEvent>();
		foreach (IGrouping<StabilityKind, StabilityEvent> g in all.GroupBy((StabilityEvent e) => e.Kind))
		{
			if (g.Key is not (StabilityKind.Bsod or StabilityKind.PowerLoss))
			{
				keep.AddRange(g);
				continue;
			}
			StabilityEvent? open = null;
			foreach (StabilityEvent e in g)
			{
				if (open != null && e.Time - open.Time <= SameEpisode)
				{
					// Stesso episodio: tiene la descrizione più precisa.
					if (open.Detail.Length == 0 && e.Detail.Length > 0)
					{
						keep[^1] = open = open with { Detail = e.Detail };
					}
					continue;
				}
				keep.Add(open = e);
			}
		}
		// Una schermata blu lascia anche l'evento «spegnimento imprevisto»: si conta una volta sola.
		keep.RemoveAll((StabilityEvent e) => e.Kind == StabilityKind.PowerLoss && all.Any((StabilityEvent b) => b.Kind == StabilityKind.Bsod && (b.Time - e.Time).Duration() <= SameEpisode));
		return new StabilityReport { From = from, To = now, DaysAsked = days, SystemSince = systemSince, ApplicationSince = applicationSince, Events = keep.OrderByDescending((StabilityEvent e) => e.Time).ToList() };
	}

	/// <summary>Tipo di problema di un evento di Windows, o null se non riguarda la stabilità.</summary>
	public static StabilityKind? Classify(string provider, int id, int level, Func<int, string> property) => provider switch
	{
		"Microsoft-Windows-WER-SystemErrorReporting" when id == 1001 => StabilityKind.Bsod,
		"Microsoft-Windows-Kernel-Power" when id == 41 => long.TryParse(property(0), out long code) && code != 0 ? StabilityKind.Bsod : StabilityKind.PowerLoss,
		"EventLog" when id == 6008 => StabilityKind.PowerLoss,
		"Microsoft-Windows-WHEA-Logger" when level is 1 or 2 => StabilityKind.Whea,
		"Microsoft-Windows-WHEA-Logger" when level == 3 => StabilityKind.WheaCorrected,
		"Display" when id == 4101 => StabilityKind.GpuReset,
		"nvlddmkm" or "amdkmdag" or "amdkmdap" or "igfx" or "igfxn" when level is 1 or 2 => StabilityKind.GpuReset,
		"Application Error" when id == 1000 => StabilityKind.AppCrash,
		"Application Hang" when id == 1002 => StabilityKind.AppHang,
		"disk" or "Disk" when id is 7 or 11 or 51 or 153 or 157 => StabilityKind.Disk,
		"Ntfs" or "Microsoft-Windows-Ntfs" when id == 55 => StabilityKind.Disk,
		_ => null
	};

	private static string Detail(StabilityKind kind, int id, Func<int, string> p) => kind switch
	{
		StabilityKind.Bsod => id == 1001 ? p(0).Split(' ')[0] : long.TryParse(p(0), out long c) ? "0x" + c.ToString("X8").ToLowerInvariant() : "",
		StabilityKind.AppCrash => p(0) + (p(3).Length > 0 ? " (modulo " + p(3) + ")" : ""),
		StabilityKind.AppHang => p(0),
		StabilityKind.Whea or StabilityKind.WheaCorrected => "evento " + id,
		StabilityKind.Disk => "evento " + id,
		StabilityKind.GpuReset => id == 4101 ? "driver bloccato e riavviato" : "evento " + id + " del driver",
		_ => ""
	};

	/// <summary>Un evento di Windows come episodio di stabilità, o null se non lo riguarda.</summary>
	public static StabilityEvent? Of(DateTime? time, string provider, int id, int level, Func<int, string> property) =>
		time is DateTime t && Classify(provider, id, level, property) is StabilityKind k ? new StabilityEvent(t, k, Detail(k, id, property)) : null;

	/// <summary>Data del primo evento rimasto nel registro: prima di allora non si sa niente. Un registro vuoto è leggibile ma copre solo da adesso.</summary>
	public static DateTime Oldest(string log)
	{
		using var first = new EventLogReader(new EventLogQuery(log, PathType.LogName));
		using EventRecord? r = first.ReadEvent();
		return r?.TimeCreated ?? DateTime.Now;
	}

	public static string Name(StabilityKind k) => k switch
	{
		StabilityKind.Bsod => "Schermate blu",
		StabilityKind.PowerLoss => "Spegnimenti improvvisi",
		StabilityKind.Whea => "Errori hardware (WHEA)",
		StabilityKind.WheaCorrected => "Errori hardware corretti (WHEA)",
		StabilityKind.GpuReset => "Errori del driver video",
		StabilityKind.AppCrash => "Programmi chiusi per errore",
		StabilityKind.AppHang => "Programmi bloccati",
		_ => "Errori dei dischi"
	};
}
