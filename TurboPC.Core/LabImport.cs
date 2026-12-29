using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TurboPC.Core;

/// <summary>
/// Importa risultati di altri programmi. Formati riconosciuti: file di TurboPC (.json), catture dei fotogrammi (CSV di PresentMon e simili),
/// testo di CrystalDiskMark (Salva testo) e un CSV generico documentato. Gli altri si rifiutano, spiegando perché: niente numeri indovinati.
/// </summary>
public static class LabImport
{
	/// <summary>Intestazione del CSV generico.</summary>
	public const string CsvHeader = "data;test;metodo;misura;unita;valore;meglio";

	public const string CsvExample = CsvHeader + "\n2026-12-20 18:30;Cinebench 2024;2024.1;Multi Core;punti;1893;alto\n2026-12-20 18:30;Cinebench 2024;2024.1;Single Core;punti;134;alto\n";

	public const long MaxBytes = 300L << 20;

	public static List<LabRun> Load(string path)
	{
		var f = new FileInfo(path);
		if (!f.Exists)
		{
			throw new CaptureFormatException("Il file non esiste.");
		}
		if (f.Length > MaxBytes)
		{
			throw new CaptureFormatException("Il file è troppo grande (" + Fmt.Bytes(f.Length) + ").");
		}
		// Le catture dei fotogrammi possono essere grandi: si guardano solo le prime righe per capire di che file si tratta.
		string head;
		using (var r = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
		{
			char[] buf = new char[8192];
			head = new string(buf, 0, r.ReadBlock(buf, 0, buf.Length));
		}
		string name = f.Name;
		if (head.TrimStart().StartsWith('{'))
		{
			return FromTurboPc(File.ReadAllText(path), name);
		}
		if (head.Contains("CrystalDiskMark", StringComparison.Ordinal))
		{
			return new List<LabRun> { FromCrystalDiskMark(File.ReadAllText(path), name, f.LastWriteTime) };
		}
		if (IsGenericCsv(head))
		{
			return FromCsv(File.ReadAllText(path), name);
		}
		try
		{
			FrameCapture c = FrameCaptureReader.Load(path);
			return new List<LabRun> { LabService.FromFrames(c, DataOrigin.Imported, new List<SensorStat>(), new LabConditions(), f.LastWriteTime) };
		}
		catch (CaptureFormatException ex)
		{
			throw new CaptureFormatException("Formato non riconosciuto. Si possono importare: risultati esportati da TurboPC (.json), catture CSV di PresentMon, OCAT o FrameView, il testo salvato da CrystalDiskMark e il CSV generico di TurboPC. Per gli altri programmi usa «Scrivi a mano».\n\n" + ex.Message);
		}
	}

	// ---------- TurboPC ----------

	public static List<LabRun> FromTurboPc(string json, string file)
	{
		BenchExportFile? e;
		try
		{
			e = JsonSerializer.Deserialize<BenchExportFile>(json);
		}
		catch (JsonException)
		{
			throw new CaptureFormatException("Il file .json non è un risultato esportato da TurboPC.");
		}
		if (e == null || e.App != "TurboPC" || e.Results == null || e.Results.Count == 0 || e.Method <= 0)
		{
			throw new CaptureFormatException("Il file .json non contiene risultati di TurboPC.");
		}
		string pc = e.Pc != null && e.Pc.TryGetValue("Nome", out string? n) ? n : "";
		var list = new List<LabRun>();
		foreach ((string key, BenchSaved s) in e.Results)
		{
			// Il disco di Windows è presente due volte (con la lettera e come «disco di Windows»): ne basta una.
			if (key == BenchMetrics.SysDiskKey && e.Results.Any((KeyValuePair<string, BenchSaved> o) => o.Key != key && o.Key.StartsWith(BenchMetrics.DiskPrefix, StringComparison.Ordinal) && o.Value?.Date == s?.Date))
			{
				continue;
			}
			List<LabMetric> m = s?.Metrics == null ? new List<LabMetric>() : LabService.ToMetrics(key, s.Metrics);
			if (m.Count == 0)
			{
				continue;
			}
			list.Add(new LabRun
			{
				Date = s!.Date,
				TestId = key,
				TestName = BenchMetrics.TestName(key),
				Method = "TurboPC, metodo " + e.Method,
				Origin = DataOrigin.Imported,
				Source = file + (pc.Length > 0 ? " (PC «" + pc + "»)" : ""),
				Metrics = m,
				Spread = s.Spread > 0 ? s.Spread : null,
				Note = string.Join(" ", s.Warnings ?? new List<string>())
			});
		}
		return list.Count > 0 ? list : throw new CaptureFormatException("Il file di TurboPC non contiene misure leggibili (forse è di una versione molto vecchia).");
	}

	// ---------- CrystalDiskMark ----------

	private static readonly Regex CdmLine = new Regex(@"^\s*(SEQ|RND)\s+(\d+)(MiB|KiB)\s+\(Q=\s*(\d+),\s*T=\s*(\d+)\):\s+([\d.,]+)\s+MB/s\s+\[\s*([\d.,]+)\s+IOPS\]\s+<\s*([\d.,]+)\s+us>", RegexOptions.CultureInvariant);

	/// <summary>Il testo salvato da CrystalDiskMark 7 o successivo (righe «SEQ 1MiB (Q= 8, T= 1): … MB/s [… IOPS] &lt;… us&gt;»).</summary>
	public static LabRun FromCrystalDiskMark(string text, string file, DateTime fallbackDate)
	{
		string[] lines = text.Split('\n').Select((string l) => l.TrimEnd('\r')).ToArray();
		string version = Regex.Match(text, @"CrystalDiskMark\s+(\d[\w.]*)").Groups[1].Value;
		string test = Field("Test");
		string profile = Field("Profile");
		string volume = Regex.Match(test, @"\[([A-Z]):").Groups[1].Value;
		// Dimensione e ripetizioni fanno parte del metodo; quanto è pieno il disco no.
		string size = Regex.Replace(test, @"\s*\[.*$", "").Trim();
		var metrics = new List<LabMetric>();
		string section = "";
		foreach (string l in lines)
		{
			Match s = Regex.Match(l.Trim(), @"^\[(Read|Write|Mix)\]");
			if (s.Success)
			{
				section = s.Groups[1].Value;
				continue;
			}
			Match m = CdmLine.Match(l);
			if (!m.Success || section.Length == 0 || !Number(m.Groups[6].Value, out double mb) || mb <= 0) // 0 = prova non eseguita
			{
				continue;
			}
			string what = (section == "Read" ? "Lettura" : section == "Write" ? "Scrittura" : "Misto") + (m.Groups[1].Value == "SEQ" ? " sequenziale " : " casuale ") + m.Groups[2].Value + m.Groups[3].Value + " Q" + m.Groups[4].Value + "T" + m.Groups[5].Value;
			string key = (section + "_" + m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + "_q" + m.Groups[4].Value + "t" + m.Groups[5].Value).ToLowerInvariant();
			metrics.Add(new LabMetric { Key = key, Name = what, Unit = "MB/s", Value = mb });
			if (Number(m.Groups[8].Value, out double us) && us > 0)
			{
				metrics.Add(new LabMetric { Key = key + "_lat", Name = what + ", latenza", Unit = "µs", Value = us, HigherIsBetter = false });
			}
		}
		if (metrics.Count == 0)
		{
			throw new CaptureFormatException("Il file sembra di CrystalDiskMark ma non contiene risultati leggibili: serve il testo salvato dalla versione 7 o successiva.");
		}
		bool dated = DateTime.TryParse(Field("Date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date);
		string mode = Field("Mode").Trim('[', ']', ' ');
		return new LabRun
		{
			Date = dated ? date : fallbackDate,
			TestId = "cdm:" + (volume.Length > 0 ? volume : "?"),
			TestName = "CrystalDiskMark" + (volume.Length > 0 ? " disco " + volume + ":" : ""),
			Method = string.Join(", ", new[] { "CrystalDiskMark " + version, size, profile.Length > 0 ? "profilo " + profile : "", mode }.Where((string x) => x.Trim().Length > 0)),
			Origin = DataOrigin.Imported,
			Source = file,
			Metrics = metrics,
			Note = dated ? "" : "Data del file: il testo non indica quando è stata fatta la prova."
		};

		string Field(string name) => lines.Select((string l) => Regex.Match(l, @"^\s*" + name + @":\s*(.*)$")).Where((Match m) => m.Success).Select((Match m) => m.Groups[1].Value.Trim()).LastOrDefault() ?? "";
	}

	/// <summary>Numero scritto con il punto o con la virgola decimale. Se è ambiguo (tutti e due) decide l'ultimo segno.</summary>
	public static bool Number(string s, out double v)
	{
		s = s.Trim().Replace("\u00A0", "").Replace(" ", "");
		int dot = s.LastIndexOf('.');
		int comma = s.LastIndexOf(',');
		if (dot >= 0 && comma >= 0)
		{
			s = dot > comma ? s.Replace(",", "") : s.Replace(".", "").Replace(',', '.');
		}
		else
		{
			s = s.Replace(',', '.');
		}
		return double.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
	}

	// ---------- CSV generico ----------

	private static bool IsGenericCsv(string head)
	{
		string first = head.TrimStart('\uFEFF', ' ', '\r', '\n').Split('\n')[0].Trim().ToLowerInvariant();
		return first == CsvHeader;
	}

	public static List<LabRun> FromCsv(string text, string file)
	{
		string[] lines = text.TrimStart('\uFEFF').Split('\n').Select((string l) => l.Trim()).ToArray();
		var rows = new List<(DateTime Date, string Test, string Method, LabMetric Metric)>();
		for (int i = Array.FindIndex(lines, (string l) => l.Length > 0) + 1; i < lines.Length; i++)
		{
			if (lines[i].Length == 0)
			{
				continue;
			}
			string[] c = lines[i].Split(';').Select((string x) => x.Trim()).ToArray();
			string where = "Riga " + (i + 1) + ": ";
			if (c.Length != 7)
			{
				throw new CaptureFormatException(where + "servono 7 colonne separate da punto e virgola (" + CsvHeader + ").");
			}
			if (!DateTime.TryParseExact(c[0], new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd", "dd/MM/yyyy HH:mm", "dd/MM/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
			{
				throw new CaptureFormatException(where + "data «" + c[0] + "» non valida (esempio: 2026-12-20 18:30).");
			}
			if (c[1].Length == 0 || c[3].Length == 0)
			{
				throw new CaptureFormatException(where + "mancano il nome del test o della misura.");
			}
			if (!Number(c[5], out double v))
			{
				throw new CaptureFormatException(where + "valore «" + c[5] + "» non numerico.");
			}
			bool high = c[6].Equals("alto", StringComparison.OrdinalIgnoreCase);
			if (!high && !c[6].Equals("basso", StringComparison.OrdinalIgnoreCase))
			{
				throw new CaptureFormatException(where + "nell'ultima colonna scrivi «alto» o «basso» (quale valore è migliore).");
			}
			rows.Add((date, c[1], c[2], new LabMetric { Key = c[3].ToLowerInvariant(), Name = c[3], Unit = c[4], Value = v, HigherIsBetter = high }));
		}
		if (rows.Count == 0)
		{
			throw new CaptureFormatException("Il CSV non contiene righe di dati.");
		}
		// Righe con stessa data, test e metodo sono misure della stessa prova; una misura ripetuta apre una prova nuova.
		var runs = new List<LabRun>();
		foreach ((DateTime date, string test, string method, LabMetric metric) in rows)
		{
			LabRun? run = runs.LastOrDefault((LabRun r) => r.Date == date && r.TestName == test && r.Method == method && r.Metrics.All((LabMetric m) => m.Key != metric.Key));
			if (run == null)
			{
				run = new LabRun { Date = date, TestId = TestId(test), TestName = test, Method = method, Origin = DataOrigin.Imported, Source = file };
				runs.Add(run);
			}
			run.Metrics.Add(metric);
		}
		return runs;
	}

	/// <summary>Risultato scritto a mano dall'utente: resta sempre segnato come tale.</summary>
	public static LabRun Manual(string test, string method, string metric, string unit, string value, bool higherIsBetter, DateTime date)
	{
		if (string.IsNullOrWhiteSpace(test) || string.IsNullOrWhiteSpace(metric))
		{
			throw new CaptureFormatException("Scrivi il nome del test e della misura.");
		}
		if (!Number(value, out double v))
		{
			throw new CaptureFormatException("Il valore «" + value.Trim() + "» non è un numero.");
		}
		return new LabRun
		{
			Date = date,
			TestId = TestId(test.Trim()),
			TestName = test.Trim(),
			Method = method.Trim(),
			Origin = DataOrigin.Manual,
			Source = "scritto a mano",
			Metrics = new List<LabMetric> { new LabMetric { Key = metric.Trim().ToLowerInvariant(), Name = metric.Trim(), Unit = unit.Trim(), Value = v, HigherIsBetter = higherIsBetter } }
		};
	}

	/// <summary>I test esterni hanno un prefisso: non si possono confondere con quelli di TurboPC.</summary>
	private static string TestId(string test) => "ext:" + test.ToLowerInvariant();

	/// <summary>Le prove già presenti (stesso test, data e valori) non si importano due volte.</summary>
	public static List<LabRun> OnlyNew(IEnumerable<LabRun> incoming, IReadOnlyList<LabRun> existing) => incoming.Where((LabRun r) => !existing.Any((LabRun e) =>
		e.TestId == r.TestId && e.Method == r.Method && e.Date == r.Date && e.Metrics.Count == r.Metrics.Count && e.Metrics.Zip(r.Metrics).All(((LabMetric First, LabMetric Second) p) => p.First.Key == p.Second.Key && p.First.Value == p.Second.Value))).ToList();
}
