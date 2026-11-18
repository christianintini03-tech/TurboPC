using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class BenchmarkView : UserControl, IPage
{
	private const string PageTitle = "Benchmark e salute";

	public class Saved
	{
		public string Text { get; set; } = "";

		public double Value { get; set; }

		public DateTime Date { get; set; }

		public Dictionary<string, double> Metrics { get; set; } = new Dictionary<string, double>();

		public double Spread { get; set; }

		// Avvisi sulle condizioni del PC durante il test (programmi aperti, batteria…).
		public List<string> Warnings { get; set; } = new List<string>();
	}

	// File scambiabile tra PC: risultati + descrizione del PC su cui sono stati misurati.
	public class ExportFile
	{
		public string App { get; set; } = "TurboPC";

		public string Version { get; set; } = "";

		public int Method { get; set; }

		public DateTime Date { get; set; }

		public Dictionary<string, string> Pc { get; set; } = new Dictionary<string, string>();

		public Dictionary<string, Saved> Results { get; set; } = new Dictionary<string, Saved>();
	}

	public class CompareRow
	{
		public string Label { get; init; } = "";

		public string Mine { get; init; } = "";

		public string Other { get; init; } = "";

		public string Diff { get; init; } = "";

		public Brush DiffBrush { get; init; } = Palette.Accent;
	}

	private record Metric(string Key, string Name, string Label, string Unit, bool HigherBetter, string Format);

	// Chiavi con il numero del metodo di misura: i risultati dei test vecchi non vengono mescolati.
	private const string CpuKey = "cpu3";
	private const string RamKey = "ram3";
	private const string GpuKey = "gpu3";
	private const string SysDiskKey = "disk3_sys";

	private static readonly Metric[] Metrics =
	{
		new Metric(CpuKey, "single", "CPU single-core", "punti", true, "N0"),
		new Metric(CpuKey, "multi", "CPU multi-core", "punti", true, "N0"),
		new Metric(RamKey, "read", "RAM lettura", "GB/s", true, "0.0"),
		new Metric(RamKey, "write", "RAM scrittura", "GB/s", true, "0.0"),
		new Metric(RamKey, "copy", "RAM copia", "GB/s", true, "0.0"),
		new Metric(RamKey, "latency", "RAM latenza", "ns", false, "0.0"),
		new Metric(GpuKey, "tflops", "GPU calcolo", "TFLOPS", true, "0.00"),
		new Metric(GpuKey, "bandwidth", "GPU memoria video", "GB/s", true, "N0"),
		new Metric(SysDiskKey, "seqread", "Disco di Windows: lettura sequenziale", "MB/s", true, "N0"),
		new Metric(SysDiskKey, "seqwrite", "Disco di Windows: scrittura sequenziale", "MB/s", true, "N0"),
		new Metric(SysDiskKey, "rnd1", "Disco di Windows: lettura casuale 4K", "IOPS", true, "N0"),
		new Metric(SysDiskKey, "rndq16", "Disco di Windows: lettura 4K, 16 richieste", "IOPS", true, "N0"),
		new Metric(SysDiskKey, "rndw", "Disco di Windows: scrittura casuale 4K", "IOPS", true, "N0")
	};

	private CancellationTokenSource? _cts;

	private bool _busy;

	private bool _shown;

	private Dictionary<string, Saved> _saved = new Dictionary<string, Saved>();

	private BenchConditions? _conditions;

	private static string StoreFile => Path.Combine(History.DataDir, "benchmark.json");

	private static string AppVersion => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "";

	public BenchmarkView()
	{
		InitializeComponent();
	}

	public async void OnShown()
	{
		if (_shown)
		{
			return;
		}
		_shown = true;
		try
		{
			if (File.Exists(StoreFile))
			{
				_saved = JsonSerializer.Deserialize<Dictionary<string, Saved>>(File.ReadAllText(StoreFile)) ?? new Dictionary<string, Saved>();
			}
		}
		catch
		{
		}
		ShowSaved(CpuKey, CpuResult);
		ShowSaved(RamKey, RamResult);
		ShowSaved(GpuKey, GpuResult);
		LoadHistory();
		UpdateScore();
		InitHistoryUi();
		try
		{
			HardwareSpecs h = await HardwareInfo.LoadAsync();
			CpuName.Text = "Processore: " + h.CpuShortName;
			List<string> letters = h.Disks.SelectMany((DiskInfo d) => d.Volumes).Where((VolumeInfo v) => v.Size > 0).Select((VolumeInfo v) => v.Letter + ":").ToList();
			string sys = SystemInfo.SystemDrive.TrimEnd('\\');
			DiskCombo.ItemsSource = letters;
			DiskCombo.SelectedItem = letters.FirstOrDefault((string l) => l.Equals(sys, StringComparison.OrdinalIgnoreCase)) ?? letters.FirstOrDefault();
		}
		catch
		{
		}
		DiskCombo.SelectionChanged += (object _, SelectionChangedEventArgs _) => ShowSaved(DiskKey, DiskResult);
		ShowSaved(DiskKey, DiskResult);
	}

	private string DiskKey => "disk3_" + ((DiskCombo.SelectedItem as string) ?? "").TrimEnd(':');

	private void ShowSaved(string key, TextBlock target)
	{
		if (_saved.TryGetValue(key, out var s))
		{
			target.Text = s.Text + "\n\nUltimo test: " + s.Date.ToString("dd/MM/yyyy HH:mm");
		}
		else
		{
			target.Text = "Non ancora eseguito.";
		}
	}

	private string Compare(string key, double value, bool higherIsBetter = true)
	{
		if (!_saved.TryGetValue(key, out var s) || s.Value <= 0)
		{
			return "";
		}
		double delta = (value - s.Value) / s.Value * 100.0;
		// Differenze entro la variazione normale delle misure non sono significative.
		if (Math.Abs(delta) < Math.Max(3, s.Spread * 2))
		{
			return "\nRispetto al test del " + s.Date.ToString("dd/MM") + ": praticamente uguale.";
		}
		bool better = higherIsBetter ? (delta > 0) : (delta < 0);
		return $"\nRispetto al test del {s.Date:dd/MM}: {(delta > 0 ? "+" : "")}{delta:0}% ({(better ? "meglio" : "peggio")}).";
	}

	private static string Reliability(double spread)
	{
		if (spread < 3)
		{
			return $"\nAffidabilità della misura: ottima (±{spread:0.0}%)";
		}
		if (spread < 6)
		{
			return $"\nAffidabilità della misura: buona (±{spread:0.0}%)";
		}
		return $"\nAffidabilità della misura: bassa (±{spread:0}%): chiudi gli altri programmi e ripeti il test.";
	}

	private string ConditionsNote()
	{
		if (_conditions == null || _conditions.Warnings.Count == 0)
		{
			return "";
		}
		return "\n⚠ Misurato in condizioni non ideali: " + string.Join(" ", _conditions.Warnings);
	}

	private void Save(string key, string text, double value, Dictionary<string, double> metrics, double spread)
	{
		_saved[key] = new Saved
		{
			Text = text,
			Value = value,
			Date = DateTime.Now,
			Metrics = metrics,
			Spread = spread,
			Warnings = _conditions?.Warnings.ToList() ?? new List<string>()
		};
		try
		{
			File.WriteAllText(StoreFile, JsonSerializer.Serialize(_saved));
		}
		catch
		{
		}
		AppendHistory(key, metrics);
	}

	private void SetBusy(bool busy)
	{
		_busy = busy;
		BusyPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
		CancelBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
		AllBtn.IsEnabled = !busy;
		CpuBtn.IsEnabled = !busy;
		RamBtn.IsEnabled = !busy;
		GpuBtn.IsEnabled = !busy;
		DiskBtn.IsEnabled = !busy;
		HealthBtn.IsEnabled = !busy;
		ExportBtn.IsEnabled = !busy;
		CompareBtn.IsEnabled = !busy;
		CopyBtn.IsEnabled = !busy;
	}

	private void Progress(string msg)
	{
		Dispatcher.InvokeAsync(() => StatusText.Text = msg);
	}

	private async Task RunAsync(Func<CancellationToken, Task> work, bool checkConditions = true)
	{
		if (_busy)
		{
			return;
		}
		SetBusy(busy: true);
		_cts = new CancellationTokenSource();
		try
		{
			if (checkConditions)
			{
				StatusText.Text = "Controllo che il PC sia pronto per misure affidabili…";
				_conditions = await Task.Run(Benchmark.CheckConditions);
				ConditionsText.Text = (_conditions.Warnings.Count > 0) ? ("⚠ " + string.Join("\n⚠ ", _conditions.Warnings)) : "";
				ConditionsText.Visibility = (_conditions.Warnings.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
			}
			await work(_cts.Token);
		}
		catch (Exception ex)
		{
			MessageBox.Show("Il test non è riuscito:\n\n" + ex.Message, PageTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
		finally
		{
			SetBusy(busy: false);
		}
	}

	private async Task CpuAsync(CancellationToken ct)
	{
		CpuResult r = await Task.Run(() => Benchmark.RunCpu(Progress, ct));
		if (ct.IsCancellationRequested)
		{
			return;
		}
		string name = "questo processore";
		try
		{
			name = (await HardwareInfo.LoadAsync()).CpuShortName;
		}
		catch
		{
		}
		string text = $"Processore testato: {name}\nSingle-core: {r.Single:N0} punti ({r.Single / 1000.0 * 100.0:0}% del {Benchmark.CpuRefName})\nMulti-core: {r.Multi:N0} punti ({r.Multi / Benchmark.CpuRefMulti * 100.0:0}% del {Benchmark.CpuRefName}, {r.Threads} thread)\nFascia: {Benchmark.CpuTier(r.Single)}  •  i core insieme rendono {r.Multi / Math.Max(1, r.Single):0.0}× un core solo" + Reliability(r.Spread) + ConditionsNote();
		string cmp = Compare(CpuKey, r.Single);
		Save(CpuKey, text, r.Single, new Dictionary<string, double>
		{
			["single"] = r.Single,
			["multi"] = r.Multi
		}, r.Spread);
		CpuResult.Text = text + cmp;
		History.Add(PageTitle, $"Benchmark CPU: {r.Single:N0} single-core, {r.Multi:N0} multi-core");
	}

	private async Task RamAsync(CancellationToken ct)
	{
		RamResult r = await Task.Run(() => Benchmark.RunRam(Progress, ct));
		if (ct.IsCancellationRequested)
		{
			return;
		}
		string text = $"Lettura: {r.ReadGBs:0.0} GB/s\nScrittura: {r.WriteGBs:0.0} GB/s\nCopia: {r.CopyGBs:0.0} GB/s\nLatenza: {r.LatencyNs:0.0} ns" + Reliability(r.Spread) + ConditionsNote();
		string cmp = Compare(RamKey, r.ReadGBs);
		Save(RamKey, text, r.ReadGBs, new Dictionary<string, double>
		{
			["read"] = r.ReadGBs,
			["write"] = r.WriteGBs,
			["copy"] = r.CopyGBs,
			["latency"] = r.LatencyNs
		}, r.Spread);
		RamResult.Text = text + cmp;
		History.Add(PageTitle, $"Benchmark RAM: lettura {r.ReadGBs:0.0} GB/s, latenza {r.LatencyNs:0.0} ns");
	}

	private async Task GpuAsync(CancellationToken ct)
	{
		List<GpuResult> list = await Task.Run(() => Benchmark.RunGpus(Progress, ct));
		if (ct.IsCancellationRequested)
		{
			return;
		}
		string text = (list.Count == 0) ? "Nessuna scheda video trovata." : string.Join("\n\n", list.Select((GpuResult g) => (g.Error != null) ? (g.Name + ": test non riuscito (" + g.Error + ")") : ($"{g.Name}\nCalcolo: {g.Tflops:0.00} TFLOPS  •  memoria video: {g.BandwidthGBs:N0} GB/s" + Reliability(g.Spread))));
		text += ConditionsNote();
		GpuResult? main = list.Where((GpuResult g) => g.Error == null).OrderByDescending((GpuResult g) => g.Tflops).FirstOrDefault();
		double tflops = main?.Tflops ?? 0;
		string cmp = Compare(GpuKey, tflops);
		Dictionary<string, double> metrics = new Dictionary<string, double>();
		if (main != null)
		{
			metrics["tflops"] = main.Tflops;
			metrics["bandwidth"] = main.BandwidthGBs;
		}
		Save(GpuKey, text, tflops, metrics, main?.Spread ?? 0);
		GpuResult.Text = text + cmp;
		History.Add(PageTitle, $"Benchmark GPU: {tflops:0.00} TFLOPS");
	}

	private async Task DiskAsync(CancellationToken ct)
	{
		string? letter = (DiskCombo.SelectedItem as string)?.TrimEnd(':');
		if (string.IsNullOrEmpty(letter))
		{
			return;
		}
		string key = DiskKey;
		DiskBenchResult r = await Task.Run(() => Benchmark.RunDisk(letter, Progress, ct));
		if (ct.IsCancellationRequested)
		{
			return;
		}
		string text = $"Sequenziale: lettura {r.SeqReadMBs:N0} MB/s  •  scrittura {r.SeqWriteMBs:N0} MB/s\nCasuale 4K, 1 richiesta: lettura {r.Rnd4kReadMBs:0.0} MB/s ({r.Rnd4kReadIops:N0} IOPS)\nCasuale 4K, 16 richieste: lettura {r.Rnd4kQdReadMBs:N0} MB/s ({r.Rnd4kQdReadIops:N0} IOPS)\nCasuale 4K: scrittura {r.Rnd4kWriteMBs:0.0} MB/s ({r.Rnd4kWriteIops:N0} IOPS)" + Reliability(r.Spread) + ConditionsNote();
		string cmp = Compare(key, r.SeqReadMBs);
		Dictionary<string, double> metrics = new Dictionary<string, double>
		{
			["seqread"] = r.SeqReadMBs,
			["seqwrite"] = r.SeqWriteMBs,
			["rnd1"] = r.Rnd4kReadIops,
			["rndq16"] = r.Rnd4kQdReadIops,
			["rndw"] = r.Rnd4kWriteIops
		};
		Save(key, text, r.SeqReadMBs, metrics, r.Spread);
		// Il disco di Windows c'è su ogni PC: è quello usato per il confronto tra PC.
		if (letter.Equals(SystemInfo.SystemDrive.TrimEnd(':', '\\'), StringComparison.OrdinalIgnoreCase))
		{
			Save(SysDiskKey, text, r.SeqReadMBs, new Dictionary<string, double>(metrics), r.Spread);
		}
		DiskResult.Text = text + cmp;
		History.Add(PageTitle, $"Benchmark disco {letter}: lettura {r.SeqReadMBs:N0} MB/s, scrittura {r.SeqWriteMBs:N0} MB/s");
	}

	private async Task HealthAsync()
	{
		Progress("Lettura dei dati SMART dei dischi…");
		HealthStatus.Text = "Lettura dei dati di salute…";
		List<DiskHealthReport> list = await DiskHealth.CheckAsync();
		HealthList.ItemsSource = list;
		int bad = list.Count((DiskHealthReport d) => d.Level == 2);
		int warn = list.Count((DiskHealthReport d) => d.Level == 1);
		HealthStatus.Text = (list.Count == 0) ? "Nessun disco trovato." : ((bad > 0) ? $"Attenzione: {bad} dischi con problemi seri." : ((warn > 0) ? ((warn == list.Count) ? "Tutti i dischi funzionano, ma ci sono avvisi da leggere." : $"{warn} dischi da tenere d'occhio, gli altri sono sani.") : $"Tutti i {list.Count} dischi sono in buona salute.")) + "  Controllato alle " + DateTime.Now.ToString("HH:mm") + ".";
		History.Add(PageTitle, "Controllo salute dischi: " + string.Join(", ", list.Select((DiskHealthReport d) => d.Name + " " + d.LifeText + " vita, " + d.Verdict.ToLowerInvariant())));
	}

	// ---------------- Esporta / confronta ----------------

	private async Task<Dictionary<string, string>> PcInfoAsync()
	{
		Dictionary<string, string> pc = new Dictionary<string, string>
		{
			["Nome"] = Environment.MachineName,
			["Windows"] = SystemInfo.OsName
		};
		try
		{
			HardwareSpecs h = await HardwareInfo.LoadAsync();
			pc["Processore"] = h.CpuShortName + ((h.Cores > 0) ? $" ({h.Cores} core, {h.Threads} thread)" : "");
			pc["RAM"] = h.RamSpec.Replace("\n", " • ");
			DiskInfo? sys = h.Disks.FirstOrDefault((DiskInfo d) => d.IsSystem);
			if (sys != null)
			{
				pc["Disco di Windows"] = sys.Name + " (" + sys.Kind + ")";
			}
		}
		catch
		{
		}
		try
		{
			pc["Schede video"] = string.Join(", ", GpuMonitor.Adapters.Select((GpuAdapter a) => a.Name.Replace("(TM)", "").Replace("(R)", "")));
		}
		catch
		{
		}
		string plan = await Task.Run(Benchmark.ActivePowerPlan);
		if (plan.Length > 0)
		{
			pc["Piano energetico"] = plan;
		}
		return pc;
	}

	private static string Fmt(Metric m, double v)
	{
		return v.ToString(m.Format, CultureInfo.CurrentCulture) + " " + m.Unit;
	}

	private async Task<string> SummaryTextAsync()
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine($"TurboPC {AppVersion} — risultati benchmark (metodo {Benchmark.MethodVersion})");
		foreach (KeyValuePair<string, string> kv in await PcInfoAsync())
		{
			sb.AppendLine(kv.Key + ": " + kv.Value);
		}
		sb.AppendLine();
		BenchScoreResult? score = BenchScore.Compute(_saved);
		if (score != null)
		{
			sb.AppendLine("Punteggio complessivo: " + score.Score.ToString("N0", CultureInfo.CurrentCulture) + " (riferimento 1000)" + ((score.Missing.Count > 0) ? (" — parziale, mancano: " + string.Join(", ", score.Missing)) : ""));
		}
		foreach (Metric m in Metrics)
		{
			if (_saved.TryGetValue(m.Key, out var s) && s.Metrics.TryGetValue(m.Name, out double v))
			{
				sb.AppendLine($"{m.Label}: {Fmt(m, v)}  (test del {s.Date:dd/MM/yyyy}, ±{s.Spread:0.0}%)");
			}
		}
		return sb.ToString();
	}

	private bool HasResults => Metrics.Any((Metric m) => _saved.TryGetValue(m.Key, out var s) && s.Metrics.ContainsKey(m.Name));

	private async void Export_Click(object sender, RoutedEventArgs e)
	{
		if (!HasResults)
		{
			MessageBox.Show("Esegui prima almeno un test (meglio «Avvia tutti i test»).", PageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}
		SaveFileDialog dlg = new SaveFileDialog
		{
			Title = "Esporta i risultati del benchmark",
			Filter = "Risultati TurboPC (*.json)|*.json",
			FileName = $"Benchmark {Environment.MachineName} {DateTime.Now:yyyy-MM-dd}.json",
			InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
		};
		if (dlg.ShowDialog() != true)
		{
			return;
		}
		ExportFile file = new ExportFile
		{
			Version = AppVersion,
			Method = Benchmark.MethodVersion,
			Date = DateTime.Now,
			Pc = await PcInfoAsync(),
			Results = Metrics.Select((Metric m) => m.Key).Distinct().Where(_saved.ContainsKey).ToDictionary((string k) => k, (string k) => _saved[k])
		};
		try
		{
			File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
			StatusLine.Text = "Risultati salvati in " + dlg.FileName + ". Apri TurboPC sull'altro PC e usa «Confronta con un altro PC…».";
			StatusLine.Visibility = Visibility.Visible;
		}
		catch (Exception ex)
		{
			MessageBox.Show("Salvataggio non riuscito:\n\n" + ex.Message, PageTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private async void Copy_Click(object sender, RoutedEventArgs e)
	{
		if (!HasResults)
		{
			MessageBox.Show("Esegui prima almeno un test.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}
		try
		{
			Clipboard.SetText(await SummaryTextAsync());
			StatusLine.Text = "Risultati copiati: puoi incollarli in un messaggio o in un documento.";
			StatusLine.Visibility = Visibility.Visible;
		}
		catch (Exception ex)
		{
			MessageBox.Show("Copia non riuscita:\n\n" + ex.Message, PageTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private async void Compare_Click(object sender, RoutedEventArgs e)
	{
		OpenFileDialog dlg = new OpenFileDialog
		{
			Title = "Scegli i risultati degli altri PC (puoi sceglierne più di uno)",
			Filter = "Risultati TurboPC (*.json)|*.json",
			Multiselect = true,
			InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
		};
		if (dlg.ShowDialog() != true)
		{
			return;
		}
		List<ExportFile> others = new List<ExportFile>();
		List<string> rejected = new List<string>();
		foreach (string path in dlg.FileNames)
		{
			ExportFile? other;
			try
			{
				other = JsonSerializer.Deserialize<ExportFile>(File.ReadAllText(path));
			}
			catch
			{
				other = null;
			}
			if (other == null || other.App != "TurboPC")
			{
				rejected.Add(Path.GetFileName(path) + ": non contiene risultati di TurboPC");
			}
			else if (other.Method != Benchmark.MethodVersion)
			{
				rejected.Add(Path.GetFileName(path) + $": misurato con un'altra versione dei test (TurboPC {other.Version}), non confrontabile. Aggiorna TurboPC su quel PC e ripeti i test");
			}
			else
			{
				others.Add(other);
			}
		}
		if (rejected.Count > 0)
		{
			MessageBox.Show("Alcuni file sono stati esclusi:\n\n" + string.Join("\n\n", rejected), PageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
		}
		if (others.Count > 0)
		{
			await ShowComparisonAsync(others);
		}
	}

	private class Column
	{
		public string Title { get; init; } = "";

		public string Sub { get; init; } = "";

		public string Description { get; init; } = "";

		public Dictionary<string, Saved> Results { get; init; } = new Dictionary<string, Saved>();
	}

	private TextBlock Cell(string text, int row, int col, bool right = true, Brush? brush = null, bool bold = false, double size = 13)
	{
		TextBlock t = new TextBlock
		{
			Text = text,
			FontSize = size,
			Margin = new Thickness(col == 0 ? 0 : 10, 5, 0, 0),
			HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
			TextWrapping = TextWrapping.Wrap,
			FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
		};
		if (brush != null)
		{
			t.Foreground = brush;
		}
		Grid.SetRow(t, row);
		Grid.SetColumn(t, col);
		return t;
	}

	// Tabella: una colonna per PC (questo PC per primo). Il migliore di ogni riga è in verde.
	private async Task ShowComparisonAsync(List<ExportFile> others)
	{
		Dictionary<string, string> me = await PcInfoAsync();
		List<Column> cols = new List<Column>
		{
			new Column
			{
				Title = "Questo PC",
				Sub = me.TryGetValue("Nome", out string? n) ? n : "",
				Description = "Questo PC: " + Describe(me),
				Results = _saved
			}
		};
		foreach (ExportFile o in others)
		{
			cols.Add(new Column
			{
				Title = o.Pc.TryGetValue("Nome", out string? on) ? on : "Altro PC",
				Sub = $"test del {o.Date:dd/MM/yyyy}",
				Description = Describe(o.Pc) + $"\nTest del {o.Date:dd/MM/yyyy}, TurboPC {o.Version}",
				Results = o.Results
			});
		}
		bool pair = cols.Count == 2;
		Brush sub = (Brush)FindResource("SubBrush");
		Grid g = new Grid();
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
		foreach (Column _ in cols)
		{
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		}
		if (pair)
		{
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
		}
		int row = 0;
		g.RowDefinitions.Add(new RowDefinition());
		g.Children.Add(Cell("Test", row, 0, right: false, brush: sub, size: 12));
		for (int c = 0; c < cols.Count; c++)
		{
			g.Children.Add(Cell(cols[c].Title + "\n" + cols[c].Sub, row, c + 1, brush: sub, size: 12));
		}
		if (pair)
		{
			g.Children.Add(Cell("Più veloce", row, cols.Count + 1, brush: sub, size: 12));
		}

		void AddRow(string label, List<double?> values, Func<double, string> fmt, bool higherBetter, List<double> spreads, bool bold)
		{
			row++;
			g.RowDefinitions.Add(new RowDefinition());
			g.Children.Add(Cell(label, row, 0, right: false, bold: bold));
			List<double> present = values.Where((double? v) => v > 0).Select((double? v) => v!.Value).ToList();
			double? best = (present.Count > 1) ? (higherBetter ? present.Max() : present.Min()) : null;
			for (int c = 0; c < values.Count; c++)
			{
				double? v = values[c];
				bool isBest = best.HasValue && v == best;
				g.Children.Add(Cell((v > 0) ? fmt(v!.Value) : "—", row, c + 1, brush: isBest ? Palette.Ok : null, bold: isBest || bold));
			}
			if (pair && values[0] > 0 && values[1] > 0)
			{
				double ratio = higherBetter ? (values[0]!.Value / values[1]!.Value) : (values[1]!.Value / values[0]!.Value);
				double pct = (ratio - 1) * 100;
				double noise = Math.Max(3, spreads.Sum() * 1.5);
				if (Math.Abs(pct) < noise)
				{
					g.Children.Add(Cell("uguale", row, 3, brush: sub, bold: true));
				}
				else
				{
					g.Children.Add(Cell(pct > 0 ? $"+{pct:0}% questo PC" : $"+{-pct:0}% {cols[1].Title}", row, 3, brush: pct > 0 ? Palette.Ok : Palette.Warn, bold: true));
				}
			}
		}

		// Punteggio calcolato solo sui test che tutti i PC hanno fatto, così il confronto è equo.
		HashSet<string> shared = BenchScore.Present(cols[0].Results);
		foreach (Column c in cols.Skip(1))
		{
			shared.IntersectWith(BenchScore.Present(c.Results));
		}
		List<BenchScoreResult?> scores = cols.Select((Column c) => BenchScore.Compute(c.Results)).ToList();
		if (shared.Count > 0)
		{
			List<BenchScoreResult?> sharedScores = cols.Select((Column c) => BenchScore.Compute(c.Results, shared)).ToList();
			bool partialShared = sharedScores.Any((BenchScoreResult? s) => s != null && s.Missing.Count > 0);
			AddRow(partialShared ? "Punteggio complessivo (solo test in comune)" : "Punteggio complessivo", sharedScores.Select((BenchScoreResult? s) => s?.Score).ToList(), (double v) => v.ToString("N0", CultureInfo.CurrentCulture), true, new List<double> { 1, 1 }, bold: true);
		}
		foreach (Metric m in Metrics)
		{
			List<double?> values = cols.Select((Column c) => (c.Results.TryGetValue(m.Key, out var s) && s.Metrics.TryGetValue(m.Name, out double v)) ? v : (double?)null).ToList();
			if (values.All((double? v) => v == null))
			{
				continue;
			}
			List<double> spreads = cols.Take(2).Select((Column c) => c.Results.TryGetValue(m.Key, out var s) ? s.Spread : 0).ToList();
			AddRow(m.Label, values, (double v) => Fmt(m, v), m.HigherBetter, spreads, bold: false);
		}
		CompareHost.Content = g;

		CompareDescriptions.Children.Clear();
		foreach (Column c in cols)
		{
			CompareDescriptions.Children.Add(new TextBlock
			{
				Text = c.Description,
				Foreground = sub,
				TextWrapping = TextWrapping.Wrap,
				LineHeight = 19,
				Width = 280,
				Margin = new Thickness(0, 0, 16, 10)
			});
		}
		List<string> partial = cols.Zip(scores, (Column c, BenchScoreResult? s) => (c, s)).Where(((Column c, BenchScoreResult? s) x) => x.s != null && x.s.Missing.Count > 0).Select(((Column c, BenchScoreResult? s) x) => x.c.Title + " (mancano: " + string.Join(", ", x.s!.Missing) + ")").ToList();
		List<string> warned = cols.Where((Column c) => Metrics.Select((Metric m) => m.Key).Distinct().Any((string k) => c.Results.TryGetValue(k, out var x) && x.Warnings.Count > 0)).Select((Column c) => c.Title).ToList();
		List<string> notes = new List<string>();
		if (warned.Count > 0)
		{
			notes.Add("⚠ Test fatti in condizioni non ideali (programmi aperti, batteria o risparmio energetico) su: " + string.Join(", ", warned) + ". Ripetili per un confronto corretto.");
		}
		if (partial.Count > 0)
		{
			notes.Add("⚠ Punteggio complessivo parziale per: " + string.Join("; ", partial) + ". Fai «Avvia tutti i test» per un punteggio completo.");
		}
		CompareNote.Text = string.Join("\n", notes);
		CompareNote.Visibility = (notes.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
		CompareCard.Visibility = Visibility.Visible;
		CompareCard.BringIntoView();
	}

	private static string Describe(Dictionary<string, string> pc)
	{
		string Get(string k) => pc.TryGetValue(k, out string? v) ? v : "";
		return string.Join("\n", new string[]
		{
			Get("Nome"),
			Get("Processore"),
			Get("RAM"),
			Get("Schede video"),
			Get("Disco di Windows"),
			(Get("Piano energetico").Length > 0) ? ("piano energetico: " + Get("Piano energetico")) : ""
		}.Where((string s) => s.Length > 0));
	}

	private void CloseCompare_Click(object sender, RoutedEventArgs e)
	{
		CompareCard.Visibility = Visibility.Collapsed;
	}

	// ---------------- Pulsanti ----------------

	private async void Cpu_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync(CpuAsync);
	}

	private async void Ram_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync(RamAsync);
	}

	private async void Gpu_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync(GpuAsync);
	}

	private async void Disk_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync(DiskAsync);
	}

	private async void Health_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync((CancellationToken _) => HealthAsync(), checkConditions: false);
	}

	private async void All_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync(async (CancellationToken ct) =>
		{
			await CpuAsync(ct);
			if (!ct.IsCancellationRequested)
			{
				await RamAsync(ct);
			}
			if (!ct.IsCancellationRequested)
			{
				await GpuAsync(ct);
			}
			if (!ct.IsCancellationRequested)
			{
				string sys = SystemInfo.SystemDrive.TrimEnd('\\');
				if (DiskCombo.ItemsSource is List<string> letters && letters.Contains(sys, StringComparer.OrdinalIgnoreCase))
				{
					DiskCombo.SelectedItem = letters.First((string l) => l.Equals(sys, StringComparison.OrdinalIgnoreCase));
				}
				await DiskAsync(ct);
			}
			if (!ct.IsCancellationRequested)
			{
				await HealthAsync();
			}
		});
	}

	private void Cancel_Click(object sender, RoutedEventArgs e)
	{
		_cts?.Cancel();
		StatusText.Text = "Annullamento…";
	}

	// ---------------- Punteggio e cronologia ----------------

	public class HistoryEntry
	{
		public DateTime Date { get; set; }

		public string Key { get; set; } = "";

		public Dictionary<string, double> Metrics { get; set; } = new Dictionary<string, double>();
	}

	private const string ScoreKey = "score";

	private List<HistoryEntry> _history = new List<HistoryEntry>();

	private static string HistoryFile => Path.Combine(History.DataDir, "benchmark-storico.json");

	private void LoadHistory()
	{
		try
		{
			if (File.Exists(HistoryFile))
			{
				_history = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(HistoryFile)) ?? new List<HistoryEntry>();
			}
		}
		catch
		{
			_history = new List<HistoryEntry>();
		}
	}

	// Ogni test salvato finisce nello storico; quando ci sono tutti i test anche il punteggio complessivo.
	private void AppendHistory(string key, Dictionary<string, double> metrics)
	{
		if (!Metrics.Any((Metric m) => m.Key == key))
		{
			return;
		}
		DateTime now = DateTime.Now;
		_history.Add(new HistoryEntry { Date = now, Key = key, Metrics = new Dictionary<string, double>(metrics) });
		BenchScoreResult? score = BenchScore.Compute(_saved);
		if (score != null && score.Missing.Count == 0)
		{
			// Un solo punto per sessione di test: se l'ultimo punteggio è di meno di 30 minuti fa, lo aggiorna.
			HistoryEntry? lastScore = _history.LastOrDefault((HistoryEntry h) => h.Key == ScoreKey);
			if (lastScore != null && now - lastScore.Date < TimeSpan.FromMinutes(30))
			{
				_history.Remove(lastScore);
			}
			_history.Add(new HistoryEntry { Date = now, Key = ScoreKey, Metrics = new Dictionary<string, double> { ["score"] = score.Score } });
		}
		if (_history.Count > 1000)
		{
			_history.RemoveRange(0, _history.Count - 1000);
		}
		try
		{
			File.WriteAllText(HistoryFile, JsonSerializer.Serialize(_history));
		}
		catch
		{
		}
		UpdateScore();
		RefreshHistoryChart();
	}

	private void UpdateScore()
	{
		BenchScoreResult? s = BenchScore.Compute(_saved);
		if (s == null)
		{
			ScoreValue.Text = "—";
			ScoreNote.Text = "Fai «Avvia tutti i test» per ottenere il punteggio complessivo di questo PC.";
			return;
		}
		ScoreValue.Text = s.Score.ToString("N0", CultureInfo.CurrentCulture);
		ScoreNote.Text = (s.Missing.Count > 0) ? ("Parziale: mancano " + string.Join(", ", s.Missing) + ". Fai «Avvia tutti i test» per il punteggio completo.") : "Media pesata di tutti i test: processore 30%, scheda video 30%, dischi 25%, RAM 15%.";
	}

	private void InitHistoryUi()
	{
		List<string> items = new List<string> { "Punteggio complessivo" };
		items.AddRange(Metrics.Select((Metric m) => m.Label));
		HistoryMetric.ItemsSource = items;
		HistoryMetric.SelectedIndex = 0;
		HistoryMetric.SelectionChanged += (object _, SelectionChangedEventArgs _) => RefreshHistoryChart();
		HistoryChart.XFormat = (double x) => DateTime.FromOADate(x).ToString("dd/MM", CultureInfo.CurrentCulture);
		HistoryChart.EmptyText = "Nessun test ancora: lo storico si riempie ogni volta che fai un test";
		RefreshHistoryChart();
	}

	private void RefreshHistoryChart()
	{
		int idx = HistoryMetric.SelectedIndex;
		if (idx < 0)
		{
			return;
		}
		string key;
		string name;
		string unit;
		string format;
		bool higherBetter = true;
		if (idx == 0)
		{
			key = ScoreKey;
			name = "score";
			unit = "punti";
			format = "N0";
		}
		else
		{
			Metric m = Metrics[idx - 1];
			key = m.Key;
			name = m.Name;
			unit = m.Unit;
			format = m.Format;
			higherBetter = m.HigherBetter;
		}
		List<(DateTime Date, double Value)> pts = _history.Where((HistoryEntry h) => h.Key == key && h.Metrics.ContainsKey(name)).Select((HistoryEntry h) => (h.Date, h.Metrics[name])).ToList();
		ChartSeries series = new ChartSeries { Name = (string)HistoryMetric.SelectedItem, Brush = Palette.Accent, Unit = unit, Format = format };
		foreach (var p in pts)
		{
			series.Points.Add(new Point(p.Date.ToOADate(), p.Value));
		}
		HistoryChart.Series.Clear();
		HistoryChart.Series.Add(series);
		HistoryChart.YFormat = format;
		HistoryChart.Refresh();
		if (pts.Count == 0)
		{
			HistoryInfo.Text = "";
		}
		else if (pts.Count == 1)
		{
			HistoryInfo.Text = $"Un solo test, del {pts[0].Date:dd/MM/yyyy}. Ripeti i test nel tempo (ad esempio dopo aggiornamenti o pulizie) per vedere l'andamento.";
		}
		else
		{
			double first = pts[0].Value;
			double last = pts[^1].Value;
			double pct = (first > 0) ? ((last - first) / first * 100) : 0;
			bool better = higherBetter ? (pct > 0) : (pct < 0);
			string trend = (Math.Abs(pct) < 3) ? "stabile" : ($"{(pct > 0 ? "+" : "")}{pct:0}% ({(better ? "migliorato" : "peggiorato")})");
			HistoryInfo.Text = $"{pts.Count} test dal {pts[0].Date:dd/MM/yyyy} al {pts[^1].Date:dd/MM/yyyy}: dal primo all'ultimo {trend}.";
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
	public static HashSet<string> Present(Dictionary<string, BenchmarkView.Saved> results)
	{
		return Parts.Where((Part p) => results.TryGetValue(p.Key, out var s) && s.Metrics.TryGetValue(p.Name, out double v) && v > 0).Select((Part p) => p.Key + "/" + p.Name).ToHashSet();
	}

	// only: se indicato, usa solo questi test (per confrontare PC con test diversi in modo equo).
	public static BenchScoreResult? Compute(Dictionary<string, BenchmarkView.Saved> results, HashSet<string>? only = null)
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
