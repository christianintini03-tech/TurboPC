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
			Title = "Scegli i risultati dell'altro PC",
			Filter = "Risultati TurboPC (*.json)|*.json",
			InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
		};
		if (dlg.ShowDialog() != true)
		{
			return;
		}
		ExportFile? other;
		try
		{
			other = JsonSerializer.Deserialize<ExportFile>(File.ReadAllText(dlg.FileName));
		}
		catch
		{
			other = null;
		}
		if (other == null || other.App != "TurboPC")
		{
			MessageBox.Show("Il file non contiene risultati di TurboPC.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
			return;
		}
		if (other.Method != Benchmark.MethodVersion)
		{
			MessageBox.Show($"Questi risultati sono stati misurati con un'altra versione dei test (TurboPC {other.Version}), quindi i numeri non sono confrontabili.\n\nAggiorna TurboPC anche sull'altro PC, ripeti i test lì ed esporta di nuovo.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}
		await ShowComparisonAsync(other);
	}

	private async Task ShowComparisonAsync(ExportFile other)
	{
		List<CompareRow> rows = new List<CompareRow>();
		foreach (Metric m in Metrics)
		{
			bool hasMine = _saved.TryGetValue(m.Key, out var mineS) && mineS.Metrics.ContainsKey(m.Name);
			bool hasOther = other.Results.TryGetValue(m.Key, out var otherS) && otherS.Metrics.ContainsKey(m.Name);
			if (!hasMine && !hasOther)
			{
				continue;
			}
			double mine = hasMine ? mineS!.Metrics[m.Name] : 0;
			double oth = hasOther ? otherS!.Metrics[m.Name] : 0;
			string diff = "";
			Brush brush = Palette.Accent;
			if (hasMine && hasOther && oth > 0 && mine > 0)
			{
				// "Quanto è più veloce questo PC": per la latenza conta il rapporto inverso.
				double ratio = m.HigherBetter ? (mine / oth) : (oth / mine);
				double pct = (ratio - 1) * 100;
				double noise = Math.Max(3, (mineS!.Spread + otherS!.Spread) * 1.5);
				if (Math.Abs(pct) < noise)
				{
					diff = "uguale";
					brush = (Brush)FindResource("SubBrush");
				}
				else
				{
					diff = pct > 0 ? $"+{pct:0}% questo PC" : $"+{-pct:0}% altro PC";
					brush = pct > 0 ? Palette.Ok : Palette.Warn;
				}
			}
			rows.Add(new CompareRow
			{
				Label = m.Label,
				Mine = hasMine ? Fmt(m, mine) : "—",
				Other = hasOther ? Fmt(m, oth) : "—",
				Diff = diff,
				DiffBrush = brush
			});
		}
		Dictionary<string, string> me = await PcInfoAsync();
		CompareMine.Text = "Questo PC: " + Describe(me);
		CompareOther.Text = "Altro PC: " + Describe(other.Pc) + $"\nTest del {other.Date:dd/MM/yyyy}, TurboPC {other.Version}";
		CompareList.ItemsSource = rows;
		bool mineWarn = Metrics.Select((Metric m) => m.Key).Distinct().Any((string k) => _saved.TryGetValue(k, out var x) && x.Warnings.Count > 0);
		bool otherWarn = other.Results.Values.Any((Saved x) => x.Warnings.Count > 0);
		CompareNote.Text = (mineWarn || otherWarn) ? ("⚠ Alcuni test " + ((mineWarn && otherWarn) ? "su entrambi i PC" : (mineWarn ? "di questo PC" : "dell'altro PC")) + " sono stati fatti in condizioni non ideali (programmi aperti, batteria o risparmio energetico): ripetili per un confronto corretto.") : "";
		CompareNote.Visibility = (CompareNote.Text.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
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
}
