using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class StressView : UserControl, IPage
{
	private const string PageTitle = "Stress test";

	private const int GpuStopC = 92;

	private const int SsdStopC = 85;

	private const double WindowSec = 5;

	private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

	private readonly CpuSensors _cpu = new CpuSensors();

	private CancellationTokenSource? _cts;

	private Thread[]? _cpuThreads;

	private Task? _gpuTask;

	private bool _running;

	private DateTime _start;

	private int _minutes;

	private bool _useCpu;

	private bool _useGpu;

	private long _rounds;

	private long _lastRounds;

	private double _lastWindowAt;

	private readonly List<double> _gpuReports = new List<double>();

	private readonly List<(double T, double Cpu, double Gpu)> _perf = new List<(double, double, double)>();

	private readonly List<(double T, double Mhz)> _freq = new List<(double, double)>();

	private int? _ssdDisk;

	private int? _ssdTemp;

	private bool _ssdBusy;

	private int _tick;

	private string? _gpuName;

	private string? _gpuError;

	private CpuSensorSample _lastCpu = new CpuSensorSample();

	private GpuSample? _lastGpu;

	private int? _maxGpuTemp;

	private int? _maxSsdTemp;

	private double? _maxAcpi;

	private double? _maxGpuWatt;

	private string? _stopReason;

	private readonly ChartSeries _gpuTempSeries = new ChartSeries { Name = "Scheda video", Brush = Palette.Danger, Unit = "°C" };

	private readonly ChartSeries _ssdTempSeries = new ChartSeries { Name = "SSD", Brush = Palette.Warn, Unit = "°C" };

	private readonly ChartSeries _acpiSeries = new ChartSeries { Name = "Sensore di sistema", Brush = Palette.Accent, Unit = "°C" };

	private readonly ChartSeries _cpuPerfSeries = new ChartSeries { Name = "Processore", Brush = Palette.Accent, Unit = "%" };

	private readonly ChartSeries _gpuPerfSeries = new ChartSeries { Name = "Scheda video", Brush = Palette.Danger, Unit = "%" };

	public StressView()
	{
		InitializeComponent();
		_timer.Tick += (object? _, EventArgs _) => Tick();
		// Chiusura normale di TurboPC durante il test: ferma il carico e toglie il segnaposto,
		// così al prossimo avvio non sembra uno spegnimento improvviso.
		Dispatcher.ShutdownStarted += (object? _, EventArgs _) =>
		{
			if (_running)
			{
				_running = false;
				_cts?.Cancel();
				StressMarker.Running = false;
				StressMarker.Clear();
			}
		};
		Loaded += (object _, RoutedEventArgs _) => _timer.Start();
		Unloaded += (object _, RoutedEventArgs _) =>
		{
			if (!_running)
			{
				_timer.Stop();
			}
		};
		TempChart.Series.AddRange(new ChartSeries[] { _gpuTempSeries, _ssdTempSeries, _acpiSeries });
		TempChart.XFormat = MinLabel;
		TempChart.YMin = 20;
		TempChart.YMax = 90;
		TempChart.EmptyText = "Il grafico si riempie durante il test";
		PerfChart.Series.AddRange(new ChartSeries[] { _cpuPerfSeries, _gpuPerfSeries });
		PerfChart.XFormat = MinLabel;
		PerfChart.YMin = 80;
		PerfChart.YMax = 105;
		PerfChart.EmptyText = "Il grafico si riempie dopo il primo minuto";
	}

	private static string MinLabel(double minutes)
	{
		return minutes.ToString("0.#", CultureInfo.CurrentCulture) + " min";
	}

	public async void OnShown()
	{
		ShowInterrupted();
		_gpuName = await Task.Run(Benchmark.MainGpuName);
		UseGpu.Content = (_gpuName != null) ? ("Scheda video (" + _gpuName + ")") : "Scheda video";
		UseGpu.IsEnabled = _gpuName != null;
		if (_gpuName == null)
		{
			UseGpu.IsChecked = false;
		}
		try
		{
			HardwareSpecs h = await HardwareInfo.LoadAsync();
			DiskInfo? sys = h.Disks.FirstOrDefault((DiskInfo d) => d.IsSystem);
			if (sys != null && sys.Bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase))
			{
				_ssdDisk = sys.Number;
			}
			else
			{
				SsdSub.Text = "disponibile solo per SSD NVMe";
			}
		}
		catch
		{
		}
	}

	private void ShowInterrupted()
	{
		StressInterruption? i = StressMarker.Interrupted();
		if (i == null)
		{
			InterruptedCard.Visibility = Visibility.Collapsed;
			return;
		}
		StressMarkerData d = i.Data;
		TimeSpan at = TimeSpan.FromSeconds(d.ElapsedSec);
		string when = $"{(int)at.TotalMinutes} min {at.Seconds} s";
		List<string> last = new List<string>();
		if (d.GpuTemp.HasValue)
		{
			last.Add($"scheda video {d.GpuTemp:0} °C" + (d.GpuWatt.HasValue ? $" e {d.GpuWatt:0} W" : ""));
		}
		if (d.SsdTemp.HasValue)
		{
			last.Add($"SSD {d.SsdTemp:0} °C");
		}
		if (d.CpuMhz > 0)
		{
			last.Add($"processore a {d.CpuMhz / 1000:0.00} GHz");
		}
		if (d.AcpiTemp.HasValue)
		{
			last.Add($"sensore di sistema {d.AcpiTemp:0} °C");
		}
		string lastText = (last.Count > 0) ? ("\n\nUltimi valori registrati: " + string.Join(", ", last) + ".") : "";
		Brush color = Palette.Warn;
		if (i.PowerLoss)
		{
			// Solo con un evento di spegnimento improvviso (Kernel-Power 41 / 6008) diamo la colpa all'hardware.
			color = Palette.Danger;
			InterruptedTitle.Text = $"Durante lo stress test del {d.Start:dd/MM/yyyy HH:mm} il PC si è spento all'improvviso dopo {when}.";
			string cause = "Windows ha registrato uno spegnimento improvviso: il PC si è spento o riavviato da solo, senza un normale arresto. Con il PC sotto sforzo, la causa più probabile è l'alimentatore: potenza insufficiente per processore e scheda video insieme, alimentatore vecchio o difettoso, oppure presa/ciabatta che non regge. Controlla anche che i cavi di alimentazione della scheda video siano ben inseriti. Altre cause possibili: temperature troppo alte o instabilità (overclock, profilo EXPO/XMP della RAM).";
			if (d.GpuTemp >= 88 || d.SsdTemp >= 80)
			{
				cause += " Le temperature registrate erano molto alte: anche il calore può essere la causa.";
			}
			InterruptedText.Text = cause + lastText;
		}
		else if (i.Rebooted)
		{
			InterruptedTitle.Text = $"Lo stress test del {d.Start:dd/MM/yyyy HH:mm} non è arrivato alla fine (dopo {when}).";
			InterruptedText.Text = "Il PC è stato riavviato o spento normalmente prima della fine del test (Windows non ha registrato spegnimenti improvvisi). Se l'hai fatto tu, ignora questo avviso." + lastText;
		}
		else
		{
			InterruptedTitle.Text = $"Lo stress test del {d.Start:dd/MM/yyyy HH:mm} non è finito normalmente (dopo {when}).";
			InterruptedText.Text = "Il PC non si è spento: TurboPC si è chiuso o si è bloccato durante il test. Se l'hai chiuso tu, ignora questo avviso." + lastText;
		}
		InterruptedTitle.Foreground = color;
		InterruptedCard.BorderBrush = color;
		InterruptedCard.Visibility = Visibility.Visible;
	}

	private void DismissInterrupted_Click(object sender, RoutedEventArgs e)
	{
		StressMarker.Clear();
		InterruptedCard.Visibility = Visibility.Collapsed;
	}

	private GpuSample? MainGpu(List<GpuSample> samples)
	{
		return samples.Where((GpuSample s) => !s.Adapter.IsIntegrated).OrderByDescending((GpuSample s) => s.Adapter.DedicatedTotal).FirstOrDefault() ?? samples.OrderByDescending((GpuSample s) => s.Adapter.DedicatedTotal).FirstOrDefault();
	}

	private void Tick()
	{
		_tick++;
		_lastCpu = _cpu.Sample();
		CpuFreq.Text = (_lastCpu.FreqMhz > 0) ? ((_lastCpu.FreqMhz / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " GHz") : "—";
		CpuSub.Text = $"frequenza media • carico {_lastCpu.LoadPct:0}%";
		AcpiTemp.Text = _lastCpu.AcpiTempC.HasValue ? $"{_lastCpu.AcpiTempC:0} °C" : "n.d.";
		if (!_lastCpu.AcpiTempC.HasValue)
		{
			AcpiSub.Text = "questo PC non lo rende disponibile a Windows";
		}
		try
		{
			_lastGpu = MainGpu(GpuMonitor.Sample());
		}
		catch
		{
			_lastGpu = null;
		}
		if (_lastGpu != null)
		{
			GpuTemp.Text = _lastGpu.TempC.HasValue ? $"{_lastGpu.TempC} °C" : "n.d.";
			GpuSub.Text = $"carico {_lastGpu.Util:0}%" + (_lastGpu.PowerW.HasValue ? $" • {_lastGpu.PowerW:0} W" : "") + (_lastGpu.TempC.HasValue ? "" : " • temperatura disponibile solo per NVIDIA");
		}
		if (_ssdDisk.HasValue && !_ssdBusy && _tick % 3 == 0)
		{
			_ssdBusy = true;
			int disk = _ssdDisk.Value;
			Task.Run(() => DiskHealth.ReadNvmeTemp(disk)).ContinueWith((Task<int?> t) =>
			{
				_ssdTemp = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
				_ssdBusy = false;
			});
		}
		SsdTemp.Text = _ssdTemp.HasValue ? $"{_ssdTemp} °C" : (_ssdDisk.HasValue ? "…" : "n.d.");
		SsdTemp.Foreground = (_ssdTemp >= 75) ? Palette.Danger : ((_ssdTemp >= DiskInfo.SsdHotC) ? Palette.Warn : (Brush)FindResource("TextBrush"));
		GpuTemp.Foreground = (_lastGpu?.TempC >= 85) ? Palette.Danger : ((_lastGpu?.TempC >= 80) ? Palette.Warn : (Brush)FindResource("TextBrush"));
		if (_running)
		{
			RunningTick();
		}
	}

	private void RunningTick()
	{
		double elapsed = (DateTime.Now - _start).TotalSeconds;
		double total = _minutes * 60;
		double min = elapsed / 60;
		ProgressBar.Value = Math.Min(100, elapsed / total * 100);
		TimeSpan left = TimeSpan.FromSeconds(Math.Max(0, total - elapsed));
		ProgressTime.Text = $"{(int)(elapsed / 60)}:{(int)elapsed % 60:00} di {_minutes}:00 • mancano {(int)left.TotalMinutes}:{left.Seconds:00}";
		if (_gpuError != null)
		{
			ProgressText.Text = "Scheda video: " + _gpuError;
		}

		int? gpuT = _useGpu ? _lastGpu?.TempC : _lastGpu?.TempC;
		if (gpuT.HasValue)
		{
			_gpuTempSeries.Points.Add(new Point(min, gpuT.Value));
			_maxGpuTemp = Math.Max(_maxGpuTemp ?? 0, gpuT.Value);
		}
		if (_lastGpu?.PowerW is double w)
		{
			_maxGpuWatt = Math.Max(_maxGpuWatt ?? 0, w);
		}
		if (_ssdTemp.HasValue)
		{
			_ssdTempSeries.Points.Add(new Point(min, _ssdTemp.Value));
			_maxSsdTemp = Math.Max(_maxSsdTemp ?? 0, _ssdTemp.Value);
		}
		if (_lastCpu.AcpiTempC is double a)
		{
			_acpiSeries.Points.Add(new Point(min, a));
			_maxAcpi = Math.Max(_maxAcpi ?? 0, a);
		}
		if (_lastCpu.FreqMhz > 0)
		{
			_freq.Add((elapsed, _lastCpu.FreqMhz));
		}

		// Finestre di 5 secondi per le prestazioni.
		if (elapsed - _lastWindowAt >= WindowSec)
		{
			long rounds = Interlocked.Read(ref _rounds);
			double cpuRate = (rounds - _lastRounds) / (elapsed - _lastWindowAt);
			double gpuRate;
			lock (_gpuReports)
			{
				gpuRate = (_gpuReports.Count > 0) ? _gpuReports.Average() : 0;
				_gpuReports.Clear();
			}
			_lastRounds = rounds;
			_lastWindowAt = elapsed;
			_perf.Add((elapsed, cpuRate, gpuRate));
			RebuildPerf();
		}
		TempChart.XMax = _minutes;
		PerfChart.XMax = _minutes;
		TempChart.Refresh();
		PerfChart.Refresh();

		if (_tick % 5 == 0)
		{
			StressMarker.Write(new StressMarkerData
			{
				Start = _start,
				Minutes = _minutes,
				Cpu = _useCpu,
				Gpu = _useGpu,
				ElapsedSec = elapsed,
				CpuMhz = (_lastCpu.FreqMhz > 0) ? _lastCpu.FreqMhz : null,
				AcpiTemp = _lastCpu.AcpiTempC,
				GpuTemp = _lastGpu?.TempC,
				GpuWatt = _lastGpu?.PowerW,
				SsdTemp = _ssdTemp
			});
		}

		if (gpuT >= GpuStopC)
		{
			_ = FinishAsync($"fermato per sicurezza: la scheda video ha raggiunto {gpuT} °C");
		}
		else if (_ssdTemp >= SsdStopC)
		{
			_ = FinishAsync($"fermato per sicurezza: l'SSD ha raggiunto {_ssdTemp} °C");
		}
		else if (elapsed >= total)
		{
			_ = FinishAsync(null);
		}
	}

	// Media delle finestre tra 20 e 80 secondi (dopo il riscaldamento): è il 100%.
	private (double Cpu, double Gpu) Baseline()
	{
		List<(double T, double Cpu, double Gpu)> first = _perf.Where(((double T, double Cpu, double Gpu) p) => p.T > 20 && p.T <= 80).ToList();
		if (first.Count < 3)
		{
			return (0, 0);
		}
		return (first.Average(((double T, double Cpu, double Gpu) p) => p.Cpu), first.Average(((double T, double Cpu, double Gpu) p) => p.Gpu));
	}

	private void RebuildPerf()
	{
		var (cpuBase, gpuBase) = Baseline();
		_cpuPerfSeries.Points.Clear();
		_gpuPerfSeries.Points.Clear();
		if (cpuBase <= 0 && gpuBase <= 0)
		{
			return;
		}
		foreach (var p in _perf.Where(((double T, double Cpu, double Gpu) p) => p.T > 20))
		{
			if (_useCpu && cpuBase > 0)
			{
				_cpuPerfSeries.Points.Add(new Point(p.T / 60, p.Cpu / cpuBase * 100));
			}
			if (_useGpu && gpuBase > 0 && p.Gpu > 0)
			{
				_gpuPerfSeries.Points.Add(new Point(p.T / 60, p.Gpu / gpuBase * 100));
			}
		}
	}

	// Calo di prestazioni nell'ultimo minuto rispetto al primo (in %, positivo = più lento).
	private (double? Cpu, double? Gpu) Drop()
	{
		var (cpuBase, gpuBase) = Baseline();
		if (_perf.Count == 0)
		{
			return (null, null);
		}
		double end = _perf[^1].T;
		List<(double T, double Cpu, double Gpu)> last = _perf.Where(((double T, double Cpu, double Gpu) p) => p.T > end - 60 && p.T > 80).ToList();
		if (last.Count < 3)
		{
			return (null, null);
		}
		double? cpu = (_useCpu && cpuBase > 0) ? ((1 - last.Average(((double T, double Cpu, double Gpu) p) => p.Cpu) / cpuBase) * 100) : null;
		double? gpu = (_useGpu && gpuBase > 0) ? ((1 - last.Average(((double T, double Cpu, double Gpu) p) => p.Gpu) / gpuBase) * 100) : null;
		return (cpu, gpu);
	}

	private void Start_Click(object sender, RoutedEventArgs e)
	{
		_useCpu = UseCpu.IsChecked == true;
		_useGpu = UseGpu.IsChecked == true && _gpuName != null;
		if (!_useCpu && !_useGpu)
		{
			MessageBox.Show("Scegli almeno il processore o la scheda video.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}
		_minutes = (Min5.IsChecked == true) ? 5 : ((Min15.IsChecked == true) ? 15 : 10);
		foreach (ChartSeries s in new ChartSeries[] { _gpuTempSeries, _ssdTempSeries, _acpiSeries, _cpuPerfSeries, _gpuPerfSeries })
		{
			s.Points.Clear();
		}
		_perf.Clear();
		_freq.Clear();
		lock (_gpuReports)
		{
			_gpuReports.Clear();
		}
		_rounds = 0;
		_lastRounds = 0;
		_lastWindowAt = 0;
		_maxGpuTemp = null;
		_maxSsdTemp = null;
		_maxAcpi = null;
		_maxGpuWatt = null;
		_stopReason = null;
		_gpuError = null;
		ResultCard.Visibility = Visibility.Collapsed;
		InterruptedCard.Visibility = Visibility.Collapsed;
		StressMarker.Clear();

		_cts = new CancellationTokenSource();
		CancellationToken ct = _cts.Token;
		_start = DateTime.Now;
		_running = true;
		StressMarker.Running = true;
		StressMarker.Write(new StressMarkerData { Start = _start, Minutes = _minutes, Cpu = _useCpu, Gpu = _useGpu });
		if (_useCpu)
		{
			_cpuThreads = Benchmark.StartCpuStress(ct, () => Interlocked.Increment(ref _rounds));
		}
		if (_useGpu)
		{
			_gpuTask = Task.Run(() =>
			{
				try
				{
					Benchmark.RunGpuStress(ct, (double tflops) =>
					{
						lock (_gpuReports)
						{
							_gpuReports.Add(tflops);
						}
					});
				}
				catch (Exception ex)
				{
					_gpuError = "non è stato possibile caricarla (" + ex.Message + ")";
				}
			});
		}
		ProgressText.Text = "Stress test in corso: " + string.Join(" e ", new string[] { _useCpu ? "processore" : "", _useGpu ? "scheda video" : "" }.Where((string s) => s.Length > 0)) + " al massimo";
		ProgressPanel.Visibility = Visibility.Visible;
		StartBtn.Visibility = Visibility.Collapsed;
		StopBtn.Visibility = Visibility.Visible;
		Min5.IsEnabled = Min10.IsEnabled = Min15.IsEnabled = UseCpu.IsEnabled = UseGpu.IsEnabled = false;
		_timer.Start();
	}

	private async void Stop_Click(object sender, RoutedEventArgs e)
	{
		await FinishAsync("fermato da te");
	}

	private async Task FinishAsync(string? stopReason)
	{
		if (!_running)
		{
			return;
		}
		_running = false;
		_stopReason = stopReason;
		_cts?.Cancel();
		StopBtn.IsEnabled = false;
		ProgressText.Text = "Arresto del test…";
		Thread[]? threads = _cpuThreads;
		Task? gpu = _gpuTask;
		await Task.Run(() =>
		{
			if (threads != null)
			{
				foreach (Thread t in threads)
				{
					t.Join(5000);
				}
			}
			gpu?.Wait(10000);
		});
		_cpuThreads = null;
		_gpuTask = null;
		StressMarker.Running = false;
		StressMarker.Clear();
		ProgressPanel.Visibility = Visibility.Collapsed;
		StopBtn.Visibility = Visibility.Collapsed;
		StopBtn.IsEnabled = true;
		StartBtn.Visibility = Visibility.Visible;
		Min5.IsEnabled = Min10.IsEnabled = Min15.IsEnabled = UseCpu.IsEnabled = true;
		UseGpu.IsEnabled = _gpuName != null;
		ShowResult();
	}

	private static string DropText(double drop)
	{
		double r = Math.Round(drop);
		return (r == 0) ? "uguali all'inizio" : ((r > 0) ? $"-{r:0}% rispetto all'inizio" : $"+{-r:0}% rispetto all'inizio");
	}

	private void ShowResult()
	{
		double elapsed = (DateTime.Now - _start).TotalSeconds;
		TimeSpan dur = TimeSpan.FromSeconds(elapsed);
		var (cpuDrop, gpuDrop) = Drop();
		List<string> problems = new List<string>();
		List<string> facts = new List<string>();
		if (_maxGpuTemp.HasValue)
		{
			facts.Add($"Scheda video: massimo {_maxGpuTemp} °C" + (_maxGpuWatt.HasValue ? $", consumo massimo {_maxGpuWatt:0} W" : ""));
			if (_maxGpuTemp >= 85)
			{
				problems.Add($"La scheda video è arrivata a {_maxGpuTemp} °C: oltre gli 85 °C rallenta e si rovina prima. Pulisci le ventole dalla polvere e migliora il ricircolo d'aria nel case.");
			}
		}
		if (_maxSsdTemp.HasValue)
		{
			facts.Add($"SSD di Windows: massimo {_maxSsdTemp} °C");
			if (_maxSsdTemp >= DiskInfo.SsdHotC)
			{
				problems.Add($"L'SSD è arrivato a {_maxSsdTemp} °C, anche se il test non lo usa: è scaldato dagli altri componenti. Monta un dissipatore sull'SSD o migliora il flusso d'aria.");
			}
		}
		if (_maxAcpi.HasValue)
		{
			facts.Add($"Sensore di sistema: massimo {_maxAcpi:0} °C");
		}
		if (_freq.Count > 10)
		{
			double startF = _freq.Where(((double T, double Mhz) f) => f.T > 10 && f.T <= 70).Select(((double T, double Mhz) f) => f.Mhz).DefaultIfEmpty(0).Average();
			double endF = _freq.Where(((double T, double Mhz) f) => f.T > elapsed - 60).Select(((double T, double Mhz) f) => f.Mhz).DefaultIfEmpty(0).Average();
			if (startF > 0 && endF > 0)
			{
				facts.Add($"Frequenza del processore: {startF / 1000:0.00} GHz nel primo minuto, {endF / 1000:0.00} GHz nell'ultimo");
			}
		}
		if (cpuDrop.HasValue)
		{
			facts.Add($"Prestazioni del processore nell'ultimo minuto: {DropText(cpuDrop.Value)}");
			if (cpuDrop > 8)
			{
				problems.Add($"Il processore ha perso il {cpuDrop:0}% delle prestazioni col passare dei minuti: si scalda troppo (dissipatore, pasta termica, ventole) o la scheda madre limita la potenza.");
			}
		}
		if (gpuDrop.HasValue)
		{
			facts.Add($"Prestazioni della scheda video nell'ultimo minuto: {DropText(gpuDrop.Value)}");
			if (gpuDrop > 8)
			{
				problems.Add($"La scheda video ha perso il {gpuDrop:0}% delle prestazioni col passare dei minuti: rallenta per il calore o per il limite di potenza.");
			}
		}
		if (_gpuError != null)
		{
			problems.Add("Scheda video: " + _gpuError + ".");
		}
		string title;
		Brush brush;
		if (_stopReason != null && _stopReason.StartsWith("fermato per sicurezza"))
		{
			title = "Test " + _stopReason + ".";
			brush = Palette.Danger;
		}
		else if (_stopReason != null)
		{
			title = $"Test {_stopReason} dopo {(int)dur.TotalMinutes} min {dur.Seconds} s.";
			brush = (Brush)FindResource("TextBrush");
		}
		else if (problems.Count == 0)
		{
			title = $"Superato: il PC è rimasto stabile per {_minutes} minuti al massimo del carico.";
			brush = Palette.Ok;
		}
		else
		{
			title = $"Completato ({_minutes} minuti), ma con alcuni avvisi.";
			brush = Palette.Warn;
		}
		ResultTitle.Text = title;
		ResultTitle.Foreground = brush;
		string text = string.Join("\n", facts.Select((string f) => "• " + f));
		if (problems.Count > 0)
		{
			text += "\n\nDa sapere:\n" + string.Join("\n", problems.Select((string p) => "• " + p));
		}
		else if (_stopReason == null)
		{
			text += "\n\nNessuno spegnimento, temperature nella norma e prestazioni costanti: alimentatore e raffreddamento reggono il carico.";
		}
		if (_maxAcpi.HasValue)
		{
			text += "\n\nNota: il «sensore di sistema» è quello che Windows rende disponibile (di solito la scheda madre), non la temperatura interna del processore.";
		}
		ResultText.Text = text;
		ResultCard.Visibility = Visibility.Visible;
		History.Add(PageTitle, title + (_maxGpuTemp.HasValue ? $" GPU max {_maxGpuTemp} °C." : "") + (_maxSsdTemp.HasValue ? $" SSD max {_maxSsdTemp} °C." : ""));
	}
}
