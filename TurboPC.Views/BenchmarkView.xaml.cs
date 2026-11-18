using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class BenchmarkView : UserControl, IPage
{
	private const string PageTitle = "Benchmark e salute";

	private class Saved
	{
		public string Text { get; set; } = "";

		public double Value { get; set; }

		public DateTime Date { get; set; }
	}

	private CancellationTokenSource? _cts;

	private bool _busy;

	private bool _shown;

	private Dictionary<string, Saved> _saved = new Dictionary<string, Saved>();

	private static string StoreFile => Path.Combine(History.DataDir, "benchmark.json");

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
		ShowSaved("cpu2", CpuResult);
		ShowSaved("ram", RamResult);
		ShowSaved("gpu", GpuResult);
		try
		{
			HardwareSpecs h = await HardwareInfo.LoadAsync();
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

	private string DiskKey => "disk_" + ((DiskCombo.SelectedItem as string) ?? "").TrimEnd(':');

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
		if (Math.Abs(delta) < 3)
		{
			return "\nRispetto al test del " + s.Date.ToString("dd/MM") + ": praticamente uguale.";
		}
		bool better = higherIsBetter ? (delta > 0) : (delta < 0);
		return $"\nRispetto al test del {s.Date:dd/MM}: {(delta > 0 ? "+" : "")}{delta:0}% ({(better ? "meglio" : "peggio")}).";
	}

	private void Save(string key, string text, double value)
	{
		_saved[key] = new Saved
		{
			Text = text,
			Value = value,
			Date = DateTime.Now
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
	}

	private void Progress(string msg)
	{
		Dispatcher.InvokeAsync(() => StatusText.Text = msg);
	}

	private async Task RunAsync(Func<CancellationToken, Task> work)
	{
		if (_busy)
		{
			return;
		}
		SetBusy(busy: true);
		_cts = new CancellationTokenSource();
		try
		{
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
		string text = $"Processore testato: {name}\nSingle-core: {r.Single:N0} punti ({r.Single / 1000.0 * 100.0:0}% del {Benchmark.CpuRefName})\nMulti-core: {r.Multi:N0} punti ({r.Multi / Benchmark.CpuRefMulti * 100.0:0}% del {Benchmark.CpuRefName}, {r.Threads} thread)\nFascia: {Benchmark.CpuTier(r.Single)}  •  i core insieme rendono {r.Multi / Math.Max(1, r.Single):0.0}× un core solo";
		string cmp = Compare("cpu2", r.Single);
		Save("cpu2", text, r.Single);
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
		string text = $"Lettura: {r.ReadGBs:0.0} GB/s\nScrittura: {r.WriteGBs:0.0} GB/s\nCopia: {r.CopyGBs:0.0} GB/s\nLatenza: {r.LatencyNs:0.0} ns";
		string cmp = Compare("ram", r.ReadGBs);
		Save("ram", text, r.ReadGBs);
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
		string text = (list.Count == 0) ? "Nessuna scheda video trovata." : string.Join("\n\n", list.Select((GpuResult g) => (g.Error != null) ? (g.Name + ": test non riuscito (" + g.Error + ")") : $"{g.Name}\nCalcolo: {g.Tflops:0.00} TFLOPS  •  memoria video: {g.BandwidthGBs:N0} GB/s"));
		double main = list.Where((GpuResult g) => g.Error == null).Select((GpuResult g) => g.Tflops).DefaultIfEmpty(0).Max();
		string cmp = Compare("gpu", main);
		Save("gpu", text, main);
		GpuResult.Text = text + cmp;
		History.Add(PageTitle, $"Benchmark GPU: {main:0.00} TFLOPS");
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
		string text = $"Sequenziale: lettura {r.SeqReadMBs:N0} MB/s  •  scrittura {r.SeqWriteMBs:N0} MB/s\nCasuale 4K, 1 richiesta: lettura {r.Rnd4kReadMBs:0.0} MB/s ({r.Rnd4kReadIops:N0} IOPS)\nCasuale 4K, 16 richieste: lettura {r.Rnd4kQdReadMBs:N0} MB/s ({r.Rnd4kQdReadIops:N0} IOPS)\nCasuale 4K: scrittura {r.Rnd4kWriteMBs:0.0} MB/s ({r.Rnd4kWriteIops:N0} IOPS)";
		string cmp = Compare(key, r.SeqReadMBs);
		Save(key, text, r.SeqReadMBs);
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
		await RunAsync((CancellationToken _) => HealthAsync());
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
