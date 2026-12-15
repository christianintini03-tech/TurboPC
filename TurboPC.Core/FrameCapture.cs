using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TurboPC.Core;

/// <summary>Informazioni sulla prova che non stanno nel CSV: le scrive l'utente (gioco, risoluzione, preset) o TurboPC (Windows, driver).</summary>
public sealed class CaptureInfo
{
	public string Game { get; set; } = "";

	public string Resolution { get; set; } = "";

	public string Preset { get; set; } = "";

	public string WindowsBuild { get; set; } = "";

	public string Driver { get; set; } = "";

	/// <summary>Cosa è cambiato in questa prova (per esempio «modalità gioco attiva»).</summary>
	public string Note { get; set; } = "";
}

/// <summary>Statistiche dei fotogrammi di un'acquisizione.</summary>
public sealed class FrameStats
{
	public int Frames { get; init; }

	/// <summary>Durata dell'acquisizione (somma dei tempi dei fotogrammi), in secondi.</summary>
	public double DurationSeconds { get; init; }

	public double AverageFps { get; init; }

	/// <summary>1% low: FPS medio dell'1% dei fotogrammi più lenti.</summary>
	public double OnePercentLowFps { get; init; }

	/// <summary>0,1% low: FPS medio dello 0,1% dei fotogrammi più lenti (null se i fotogrammi sono troppo pochi per calcolarlo).</summary>
	public double? PointOnePercentLowFps { get; init; }

	public double MedianFrameMs { get; init; }

	public double P95FrameMs { get; init; }

	public double P99FrameMs { get; init; }

	public double MaxFrameMs { get; init; }

	/// <summary>Fotogrammi lunghi più del doppio della mediana (scatti visibili).</summary>
	public int Stutters { get; init; }
}

/// <summary>Un'acquisizione letta da file: dati, statistiche e problemi trovati.</summary>
public sealed class FrameCapture
{
	public string SourceFile { get; init; } = "";

	/// <summary>Formato riconosciuto (per esempio «PresentMon 2», «PresentMon 1 / OCAT / FrameView», «CSV con tempi dei fotogrammi»).</summary>
	public string Format { get; init; } = "";

	/// <summary>Programma misurato (colonna Application), se presente.</summary>
	public string Application { get; init; } = "";

	/// <summary>Altri programmi presenti nel file e scartati.</summary>
	public List<string> OtherApplications { get; init; } = new List<string>();

	public List<double> FrameTimesMs { get; init; } = new List<double>();

	public FrameStats Stats { get; init; } = new FrameStats();

	/// <summary>Righe scartate perché incomplete o non numeriche.</summary>
	public int SkippedRows { get; init; }

	public List<string> Warnings { get; init; } = new List<string>();

	public CaptureInfo Info { get; set; } = new CaptureInfo();
}

/// <summary>Il file non si può usare (manca la colonna dei tempi, nessun fotogramma valido...).</summary>
public sealed class CaptureFormatException : Exception
{
	public CaptureFormatException(string message) : base(message)
	{
	}
}

/// <summary>
/// Legge le acquisizioni di PresentMon (1.x e 2.x) e i CSV equivalenti (OCAT, FrameView, CapFrameX esportato, o un CSV
/// con una colonna dei tempi dei fotogrammi in millisecondi). Non installa e non avvia niente.
/// </summary>
public static class FrameCaptureReader
{
	/// <summary>Sotto questa durata o numero di fotogrammi l'acquisizione è segnalata come troppo breve.</summary>
	public const double MinSeconds = 30.0;

	public const int MinFrames = 1000;

	/// <summary>Colonne dei tempi dei fotogrammi in ordine di preferenza.</summary>
	private static readonly string[] FrameColumns = { "FrameTime", "MsBetweenPresents", "msBetweenPresents", "Frametime", "frametime", "Frame Time", "MsBetweenDisplayChange", "ms" };

	public static FrameCapture Load(string path, string? application = null)
	{
		using var reader = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
		return Parse(reader, Path.GetFileName(path), application);
	}

	public static FrameCapture Parse(TextReader reader, string sourceName, string? application = null)
	{
		// Intestazione: prima riga non vuota e non di commento che contiene una colonna dei tempi.
		string? line;
		string[]? header = null;
		char sep = ',';
		int lineNo = 0;
		while ((line = reader.ReadLine()) != null)
		{
			lineNo++;
			string t = line.Trim();
			if (t.Length == 0 || t.StartsWith("//") || t.StartsWith("#"))
			{
				continue;
			}
			sep = t.Count((char c) => c == ';') > t.Count((char c) => c == ',') ? ';' : ',';
			string[] cols = Split(t, sep);
			if (cols.Any((string c) => FrameColumns.Contains(c.Trim(), StringComparer.Ordinal)))
			{
				header = cols.Select((string c) => c.Trim()).ToArray();
				break;
			}
			if (lineNo > 50)
			{
				break;
			}
		}
		if (header == null)
		{
			throw new CaptureFormatException("Nel file non c'è una colonna con i tempi dei fotogrammi (per esempio «MsBetweenPresents» o «FrameTime»): non sembra un'acquisizione di PresentMon.");
		}
		string frameCol = FrameColumns.First((string c) => header.Contains(c, StringComparer.Ordinal));
		int frameIdx = Array.IndexOf(header, frameCol);
		int appIdx = Array.FindIndex(header, (string c) => c.Equals("Application", StringComparison.OrdinalIgnoreCase) || c.Equals("ProcessName", StringComparison.OrdinalIgnoreCase));
		// PresentMon 2 si riconosce dalle colonne della CPU (CPUStartTime o le sue varianti, MsCPUBusy); dalla 2.3 il tempo è in MsBetweenPresents.
		bool pm2 = header.Any((string c) => c.StartsWith("CPUStart", StringComparison.Ordinal) || c == "MsCPUBusy" || c == "CPUBusy");
		string format = pm2 ? "PresentMon 2"
			: header.Contains("MsBetweenPresents") ? "PresentMon 1 / OCAT / FrameView"
			: "CSV con tempi dei fotogrammi (colonna «" + frameCol + "»)";

		var perApp = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
		int skipped = 0;
		while ((line = reader.ReadLine()) != null)
		{
			if (line.Trim().Length == 0 || line.TrimStart().StartsWith("//"))
			{
				continue;
			}
			string[] cells = Split(line, sep);
			if (cells.Length <= frameIdx || (appIdx >= 0 && cells.Length <= appIdx))
			{
				skipped++;
				continue;
			}
			string cell = cells[frameIdx].Trim();
			if (!TryParseNumber(cell, sep, out double ms) || double.IsNaN(ms) || ms <= 0.0 || ms > 10000.0)
			{
				skipped++;
				continue;
			}
			string app = appIdx >= 0 ? cells[appIdx].Trim() : "";
			if (!perApp.TryGetValue(app, out List<double>? list))
			{
				perApp[app] = list = new List<double>();
			}
			list.Add(ms);
		}
		if (perApp.Count == 0)
		{
			throw new CaptureFormatException("Nessun fotogramma valido nel file" + (skipped > 0 ? " (" + skipped + " righe incomplete o non numeriche)" : "") + ".");
		}

		// Più programmi nello stesso file (PresentMon senza filtro): si usa quello scelto o quello con più fotogrammi.
		string chosen;
		if (!string.IsNullOrWhiteSpace(application))
		{
			chosen = perApp.Keys.FirstOrDefault((string k) => k.Equals(application, StringComparison.OrdinalIgnoreCase))
				?? throw new CaptureFormatException("Il programma «" + application + "» non è presente nel file.");
		}
		else
		{
			chosen = perApp.OrderByDescending((KeyValuePair<string, List<double>> kv) => kv.Value.Count).First().Key;
		}
		List<double> frames = perApp[chosen];
		var warnings = new List<string>();
		List<string> others = perApp.Keys.Where((string k) => k != chosen).ToList();
		if (others.Count > 0)
		{
			warnings.Add("Il file contiene anche " + string.Join(", ", others.Select((string o) => "«" + (o.Length == 0 ? "senza nome" : o) + "»")) + ": è stato usato «" + chosen + "», il programma con più fotogrammi.");
		}
		if (skipped > 0)
		{
			warnings.Add(skipped + " righe incomplete o non numeriche scartate.");
		}
		if (frames.Count < 2)
		{
			throw new CaptureFormatException("Troppo pochi fotogrammi validi per calcolare qualcosa (" + frames.Count + ").");
		}
		FrameStats stats = Compute(frames);
		if (stats.DurationSeconds < MinSeconds || stats.Frames < MinFrames)
		{
			warnings.Add("Acquisizione troppo breve (" + stats.DurationSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s, " + stats.Frames + " fotogrammi): servono almeno " + MinSeconds + " secondi e " + MinFrames + " fotogrammi per un confronto affidabile.");
		}
		return new FrameCapture
		{
			SourceFile = sourceName,
			Format = format,
			Application = chosen,
			OtherApplications = others,
			FrameTimesMs = frames,
			Stats = stats,
			SkippedRows = skipped,
			Warnings = warnings
		};
	}

	/// <summary>Calcola le statistiche dai tempi dei fotogrammi in millisecondi.</summary>
	public static FrameStats Compute(IReadOnlyList<double> frameTimesMs)
	{
		if (frameTimesMs.Count == 0)
		{
			throw new ArgumentException("Nessun fotogramma.", nameof(frameTimesMs));
		}
		double totalMs = frameTimesMs.Sum();
		double[] sorted = frameTimesMs.OrderBy((double x) => x).ToArray();
		double median = Percentile(sorted, 50.0);
		// «1% low»: media dei tempi dell'1% dei fotogrammi più lenti, convertita in FPS (almeno un fotogramma).
		double Low(double fraction)
		{
			int n = Math.Max(1, (int)Math.Floor(sorted.Length * fraction));
			double avgMs = sorted.Skip(sorted.Length - n).Average();
			return 1000.0 / avgMs;
		}
		return new FrameStats
		{
			Frames = sorted.Length,
			DurationSeconds = totalMs / 1000.0,
			AverageFps = sorted.Length / (totalMs / 1000.0),
			OnePercentLowFps = Low(0.01),
			PointOnePercentLowFps = sorted.Length >= 1000 ? Low(0.001) : null,
			MedianFrameMs = median,
			P95FrameMs = Percentile(sorted, 95.0),
			P99FrameMs = Percentile(sorted, 99.0),
			MaxFrameMs = sorted[^1],
			Stutters = sorted.Count((double x) => x > 2.0 * median)
		};
	}

	/// <summary>Percentile con interpolazione lineare su un vettore già ordinato.</summary>
	public static double Percentile(double[] sorted, double p)
	{
		if (sorted.Length == 1)
		{
			return sorted[0];
		}
		double rank = p / 100.0 * (sorted.Length - 1);
		int lo = (int)Math.Floor(rank);
		int hi = Math.Min(lo + 1, sorted.Length - 1);
		return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
	}

	private static bool TryParseNumber(string s, char sep, out double value)
	{
		// Con separatore «;» (Excel italiano) la virgola è il separatore dei decimali.
		if (sep == ';')
		{
			s = s.Replace(',', '.');
		}
		return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
	}

	/// <summary>Divide una riga CSV rispettando le virgolette.</summary>
	private static string[] Split(string line, char sep)
	{
		if (line.IndexOf('"') < 0)
		{
			return line.Split(sep);
		}
		var cells = new List<string>();
		var cur = new System.Text.StringBuilder();
		bool quoted = false;
		for (int i = 0; i < line.Length; i++)
		{
			char c = line[i];
			if (c == '"')
			{
				if (quoted && i + 1 < line.Length && line[i + 1] == '"')
				{
					cur.Append('"');
					i++;
				}
				else
				{
					quoted = !quoted;
				}
			}
			else if (c == sep && !quoted)
			{
				cells.Add(cur.ToString());
				cur.Clear();
			}
			else
			{
				cur.Append(c);
			}
		}
		cells.Add(cur.ToString());
		return cells.ToArray();
	}
}

/// <summary>Una differenza tra le due acquisizioni.</summary>
public sealed record MetricDelta(string Name, double Before, double After, double ChangePercent, bool HigherIsBetter, string Unit)
{
	public bool Improved => HigherIsBetter ? After > Before : After < Before;
}

public enum ComparisonOutcome
{
	NotComparable,
	Same,
	Better,
	Worse,
	Mixed
}

/// <summary>Confronto tra un'acquisizione «prima» e una «dopo».</summary>
public sealed class CaptureComparison
{
	public FrameCapture Before { get; init; } = new FrameCapture();

	public FrameCapture After { get; init; } = new FrameCapture();

	public List<MetricDelta> Metrics { get; init; } = new List<MetricDelta>();

	/// <summary>Motivi per cui il confronto non è valido (gioco diverso, risoluzione diversa...).</summary>
	public List<string> Blocking { get; init; } = new List<string>();

	/// <summary>Avvisi: acquisizioni brevi, durate diverse, driver diverso...</summary>
	public List<string> Warnings { get; init; } = new List<string>();

	public bool Comparable => Blocking.Count == 0;

	public string Verdict { get; init; } = "";

	/// <summary>Esito in breve, per il titolo del risultato.</summary>
	public ComparisonOutcome Outcome { get; init; }

	/// <summary>Titolo del risultato in poche parole (per esempio «Meglio»).</summary>
	public string Headline => Outcome switch
	{
		ComparisonOutcome.Better => "Meglio dopo la modifica",
		ComparisonOutcome.Worse => "Peggio dopo la modifica",
		ComparisonOutcome.Mixed => "In parte meglio, in parte peggio",
		ComparisonOutcome.Same => "Nessuna differenza misurabile",
		_ => "Le due registrazioni non sono confrontabili"
	};

	/// <summary>Sotto questa variazione (in %) la differenza è considerata nel margine di variabilità tra due prove.</summary>
	public const double NoisePercent = 3.0;

	public static CaptureComparison Compare(FrameCapture before, FrameCapture after)
	{
		var blocking = new List<string>();
		var warnings = new List<string>();
		CaptureInfo a = before.Info;
		CaptureInfo b = after.Info;

		void Same(string what, string x, string y, bool block)
		{
			if (string.IsNullOrWhiteSpace(x) || string.IsNullOrWhiteSpace(y))
			{
				warnings.Add(what + ": non indicato in " + (string.IsNullOrWhiteSpace(x) && string.IsNullOrWhiteSpace(y) ? "nessuna delle due prove" : string.IsNullOrWhiteSpace(x) ? "«prima»" : "«dopo»") + ", non verificabile.");
			}
			else if (!x.Trim().Equals(y.Trim(), StringComparison.OrdinalIgnoreCase))
			{
				(block ? blocking : warnings).Add(what + " diverso: «" + x.Trim() + "» prima, «" + y.Trim() + "» dopo" + (block ? "." : ": la differenza può dipendere anche da questo."));
			}
		}
		Same("Gioco", a.Game, b.Game, block: true);
		Same("Risoluzione", a.Resolution, b.Resolution, block: true);
		Same("Preset grafico", a.Preset, b.Preset, block: true);
		Same("Build di Windows", a.WindowsBuild, b.WindowsBuild, block: false);
		Same("Driver video", a.Driver, b.Driver, block: false);
		if (!string.IsNullOrEmpty(before.Application) && !string.IsNullOrEmpty(after.Application) && !before.Application.Equals(after.Application, StringComparison.OrdinalIgnoreCase))
		{
			blocking.Add("Programma misurato diverso: «" + before.Application + "» prima, «" + after.Application + "» dopo.");
		}
		foreach ((string label, FrameCapture c) in new[] { ("prima", before), ("dopo", after) })
		{
			if (c.Stats.DurationSeconds < FrameCaptureReader.MinSeconds || c.Stats.Frames < FrameCaptureReader.MinFrames)
			{
				warnings.Add("L'acquisizione «" + label + "» è troppo breve (" + c.Stats.DurationSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s, " + c.Stats.Frames + " fotogrammi).");
			}
		}
		double longer = Math.Max(before.Stats.DurationSeconds, after.Stats.DurationSeconds);
		double shorter = Math.Min(before.Stats.DurationSeconds, after.Stats.DurationSeconds);
		if (longer > 0 && (longer - shorter) / longer > 0.25)
		{
			warnings.Add("Le due acquisizioni hanno durate molto diverse (" + before.Stats.DurationSeconds.ToString("0", CultureInfo.InvariantCulture) + " s e " + after.Stats.DurationSeconds.ToString("0", CultureInfo.InvariantCulture) + " s): usa la stessa durata e la stessa scena.");
		}

		// Da zero a qualcosa (per esempio scatti 0 → 5) vale +100%, non +0%.
		static double Change(double x, double y) => x == 0 ? (y == 0 ? 0 : 100.0 * Math.Sign(y)) : (y - x) / x * 100.0;
		FrameStats s1 = before.Stats;
		FrameStats s2 = after.Stats;
		var metrics = new List<MetricDelta>
		{
			new MetricDelta("FPS medi", s1.AverageFps, s2.AverageFps, Change(s1.AverageFps, s2.AverageFps), true, "fps"),
			new MetricDelta("1% low", s1.OnePercentLowFps, s2.OnePercentLowFps, Change(s1.OnePercentLowFps, s2.OnePercentLowFps), true, "fps"),
			new MetricDelta("Tempo fotogramma mediano", s1.MedianFrameMs, s2.MedianFrameMs, Change(s1.MedianFrameMs, s2.MedianFrameMs), false, "ms"),
			new MetricDelta("Tempo fotogramma 99° percentile", s1.P99FrameMs, s2.P99FrameMs, Change(s1.P99FrameMs, s2.P99FrameMs), false, "ms"),
			new MetricDelta("Fotogramma più lento", s1.MaxFrameMs, s2.MaxFrameMs, Change(s1.MaxFrameMs, s2.MaxFrameMs), false, "ms"),
			new MetricDelta("Scatti (fotogrammi oltre il doppio della mediana)", s1.Stutters, s2.Stutters, Change(s1.Stutters, s2.Stutters), false, "")
		};
		if (s1.PointOnePercentLowFps.HasValue && s2.PointOnePercentLowFps.HasValue)
		{
			metrics.Insert(2, new MetricDelta("0,1% low", s1.PointOnePercentLowFps.Value, s2.PointOnePercentLowFps.Value, Change(s1.PointOnePercentLowFps.Value, s2.PointOnePercentLowFps.Value), true, "fps"));
		}

		string verdict;
		ComparisonOutcome outcome = ComparisonOutcome.NotComparable;
		if (blocking.Count > 0)
		{
			verdict = "Le due acquisizioni non sono confrontabili: " + string.Join(" ", blocking);
		}
		else
		{
			MetricDelta avg = metrics[0];
			MetricDelta low = metrics[1];
			bool avgNoise = Math.Abs(avg.ChangePercent) < NoisePercent;
			bool lowNoise = Math.Abs(low.ChangePercent) < NoisePercent;
			bool better = (!avgNoise && avg.Improved) || (!lowNoise && low.Improved);
			bool worse = (!avgNoise && !avg.Improved) || (!lowNoise && !low.Improved);
			outcome = better && worse ? ComparisonOutcome.Mixed : better ? ComparisonOutcome.Better : worse ? ComparisonOutcome.Worse : ComparisonOutcome.Same;
			if (avgNoise && lowNoise)
			{
				verdict = "Nessuna differenza misurabile: FPS medi e 1% low cambiano meno del " + NoisePercent + "%, che è la normale variabilità tra due prove.";
			}
			else
			{
				string Describe(MetricDelta m, bool noise) => noise ? m.Name + " invariati" : m.Name + (m.Improved ? " migliorati" : " peggiorati") + " del " + Math.Abs(m.ChangePercent).ToString("0.#", CultureInfo.GetCultureInfo("it-IT")) + "%";
				verdict = Describe(avg, avgNoise) + ", " + Describe(low, lowNoise) + ".";
			}
			if (warnings.Count > 0)
			{
				verdict += " Attenzione agli avvisi qui sotto: il risultato è meno affidabile.";
			}
			verdict += " Per esserne sicuro ripeti ogni prova almeno 3 volte.";
		}
		return new CaptureComparison { Before = before, After = after, Metrics = metrics, Blocking = blocking, Warnings = warnings, Verdict = verdict, Outcome = outcome };
	}
}

/// <summary>Comandi pronti da incollare per registrare con PresentMon (TurboPC non lo scarica e non lo avvia).</summary>
public static class PresentMonCommand
{
	/// <summary>Nome del file scaricato dalla pagina ufficiale (versione corrente al momento della scrittura).</summary>
	public const string Exe = "PresentMon-2.3.1-x64.exe";

	public const string ReleasesPage = "https://github.com/GameTechDev/PresentMon/releases";

	/// <summary>Nome del processo del gioco con «.exe» («RainbowSix» → «RainbowSix.exe»); un segnaposto se vuoto.</summary>
	public static string GameExe(string? game)
	{
		string g = (game ?? "").Trim().Trim('"');
		g = g.Length == 0 ? "" : System.IO.Path.GetFileName(g);
		if (g.Length == 0)
		{
			return "NomeGioco.exe";
		}
		return g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g : g + ".exe";
	}

	/// <summary>Secondi di attesa prima di registrare: il tempo per tornare nel gioco.</summary>
	public const int DelaySeconds = 10;

	/// <summary>Argomenti per PresentMon: aspetta DelaySeconds, registra per «seconds» secondi e si chiude da solo.</summary>
	public static string Arguments(string? game, string outputFile, int seconds = 60)
	{
		string exe = GameExe(game);
		return "--process_name " + Quote(exe) + " --output_file " + Quote(outputFile) + " --delay " + DelaySeconds + " --timed " + seconds + " --terminate_after_timed";
	}

	/// <summary>
	/// Comando completo da incollare nel Terminale. Con il percorso intero di PresentMon funziona da qualsiasi cartella;
	/// senza, va lanciato nella cartella di PresentMon. Il nome del file cambia a ogni versione (2.3.1, 2.6.1…).
	/// </summary>
	public static string Build(string? game, string outputFile, int seconds = 60, string? exePath = null)
	{
		string start = string.IsNullOrWhiteSpace(exePath) ? ".\\" + Exe
			: System.IO.Path.IsPathRooted(exePath) ? "& \"" + exePath + "\""
			: exePath.Contains(' ') ? "& \".\\" + exePath + "\"" : ".\\" + exePath;
		return start + " " + Arguments(game, outputFile, seconds);
	}

	/// <summary>Nome della sessione di registrazione di TurboPC: così ferma solo la propria, mai quella di altri programmi.</summary>
	public const string SessionName = "TurboPC";

	/// <summary>Argomenti per la registrazione avviata da TurboPC: sessione propria (chiusa se rimasta aperta) e niente statistiche a schermo.</summary>
	public static string AutomaticArguments(string? game, string outputFile, int seconds = 60)
	{
		return Arguments(game, outputFile, seconds) + " --session_name " + SessionName + " --stop_existing_session --no_console_stats";
	}

	/// <summary>Chiude la sessione di TurboPC rimasta aperta (dopo un annullamento) e poi esce.</summary>
	public static string StopSessionArguments => "--session_name " + SessionName + " --terminate_existing_session";

	private static string Quote(string s) => s.Contains(' ') ? "\"" + s + "\"" : s;
}
