using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class HomeView : UserControl, IPage, IComponentConnector, IStyleConnector
{
	private const string IconOk = "\ue73e";

	private const string IconWarn = "\ue7ba";

	private readonly DispatcherTimer _timer = new DispatcherTimer
	{
		Interval = TimeSpan.FromSeconds(2L)
	};

	private bool _analyzing;

	private int _tick;

	private bool _tempBusy;

	private List<DiskInfo>? _disks;

	private (long Junk, int Startup, int Todo)? _lastAnalysis;

	private bool _ssdHot;

	public event Action<string>? NavigateRequested;

	public HomeView()
	{
		//IL_0001: Unknown result type (might be due to invalid IL or missing references)
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		//IL_0018: Expected Obj, but got Unknown
		InitializeComponent();
		SysText.Text = SystemInfo.OsName + "  •  " + SystemInfo.CpuName;
		CpuDetail.Text = $"{Environment.ProcessorCount} processori logici";
		_timer.Tick += (object? _, EventArgs _) =>
		{
			UpdateLive();
			// Temperatura degli SSD ogni 20 secondi.
			if (++_tick % 10 == 0)
			{
				_ = UpdateDiskTempsAsync();
			}
		};
		ApplyLayout();
		Loaded += (object _, RoutedEventArgs _) =>
		{
			ApplyLayout();
			ThemeManager.Changed += ApplyLayout;
			LiveUpdates.Changed += ApplyLiveRate;
			ApplyLiveRate();
		};
		Unloaded += (object _, RoutedEventArgs _) =>
		{
			ThemeManager.Changed -= ApplyLayout;
			LiveUpdates.Changed -= ApplyLiveRate;
			_timer.Stop();
		};
	}

	/// <summary>Aggiorna ogni 2 secondi in primo piano, ogni 5 dietro altre finestre, si ferma con la finestra ridotta a icona.</summary>
	private void ApplyLiveRate()
	{
		_timer.Interval = LiveUpdates.Interval;
		if (LiveUpdates.Paused)
		{
			_timer.Stop();
		}
		else if (!_timer.IsEnabled)
		{
			UpdateLive();
			_timer.Start();
		}
	}

	private bool _hasGpu = true;

	/// <summary>
	/// Tema Chiaro: riquadro principale largo e una fila di riquadri sotto.
	/// Tema Grafite: riquadro principale alto a sinistra e riquadri piccoli a destra.
	/// </summary>
	private void ApplyLayout()
	{
		bool tiles = !ThemeManager.IsLight;
		List<FrameworkElement> stats = new List<FrameworkElement> { RamCard, CpuCard };
		if (_hasGpu)
		{
			stats.Add(GpuCard);
		}
		stats.Add(DiskCard);
		stats.Add(JunkCard);
		Bento.ColumnDefinitions.Clear();
		Bento.RowDefinitions.Clear();
		Bento.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		Bento.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		if (!tiles)
		{
			foreach (FrameworkElement _ in stats)
			{
				Bento.ColumnDefinitions.Add(new ColumnDefinition());
			}
			Place(Hero, 0, 0, 1, stats.Count);
			for (int i = 0; i < stats.Count; i++)
			{
				Place(stats[i], 1, i, 1, 1);
			}
		}
		else
		{
			Bento.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
			for (int c = 0; c < 3; c++)
			{
				Bento.ColumnDefinitions.Add(new ColumnDefinition());
			}
			Place(Hero, 0, 0, 2, 1);
			for (int i = 0; i < stats.Count; i++)
			{
				int row = i / 3;
				int col = 1 + i % 3;
				// L'ultimo riquadro occupa lo spazio rimasto nella seconda fila.
				int span = (i == stats.Count - 1) ? 4 - col : 1;
				Place(stats[i], row, col, 1, span);
			}
		}
		ApplyHeroLayout(vertical: tiles);
	}

	private static void Place(UIElement e, int row, int col, int rowSpan, int colSpan)
	{
		Grid.SetRow(e, row);
		Grid.SetColumn(e, col);
		Grid.SetRowSpan(e, rowSpan);
		Grid.SetColumnSpan(e, colSpan);
	}

	/// <summary>Riquadro principale: in orizzontale (anello, testo, Boost) o in verticale.</summary>
	private void ApplyHeroLayout(bool vertical)
	{
		HeroGrid.ColumnDefinitions.Clear();
		HeroGrid.RowDefinitions.Clear();
		if (vertical)
		{
			HeroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			HeroGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
			HeroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			Place(HeroRing, 0, 0, 1, 1);
			Place(HeroText, 1, 0, 1, 1);
			Place(BoostBtn, 2, 0, 1, 1);
			HeroRing.HorizontalAlignment = HorizontalAlignment.Left;
			HeroText.Margin = new Thickness(0, 18, 0, 18);
			HeroText.VerticalAlignment = VerticalAlignment.Top;
			BoostBtn.HorizontalAlignment = HorizontalAlignment.Left;
			Hero.CornerRadius = new CornerRadius(18);
		}
		else
		{
			HeroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			HeroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
			HeroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			Place(HeroRing, 0, 0, 1, 1);
			Place(HeroText, 0, 1, 1, 1);
			Place(BoostBtn, 0, 2, 1, 1);
			HeroRing.HorizontalAlignment = HorizontalAlignment.Center;
			HeroText.Margin = new Thickness(24, 0, 24, 0);
			HeroText.VerticalAlignment = VerticalAlignment.Center;
			BoostBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
			Hero.CornerRadius = new CornerRadius(16);
		}
	}

	public async void OnShown()
	{
		UpdateLive();
		_ = LoadSpecsAsync();
		await AnalyzeAsync();
	}

	private async Task LoadSpecsAsync()
	{
		try
		{
			HardwareSpecs h = await HardwareInfo.LoadAsync();
			RamSpec.Text = h.RamSpec;
			if (h.CpuName.Length > 0)
			{
				CpuDetail.Text = h.CpuSpec;
			}
			DiskInfo? sys = h.Disks.FirstOrDefault((DiskInfo d) => d.IsSystem);
			if (sys != null)
			{
				DiskSpec.Text = sys.Kind + "  •  " + sys.HealthText.Replace("Salute: ", "salute ");
				DiskSpec.Foreground = sys.HealthBrush;
			}
			DisksList.ItemsSource = h.Disks;
			DisksSection.Visibility = (h.Disks.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
			_disks = h.Disks;
			_ = UpdateDiskTempsAsync();
		}
		catch
		{
		}
	}

	private async Task UpdateDiskTempsAsync()
	{
		List<DiskInfo>? disks = _disks;
		if (disks == null || _tempBusy)
		{
			return;
		}
		_tempBusy = true;
		try
		{
			List<DiskInfo> nvme = disks.Where((DiskInfo d) => d.Bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase)).ToList();
			List<int?> temps = await Task.Run(() => nvme.Select((DiskInfo d) => DiskHealth.ReadNvmeTemp(d.Number)).ToList());
			for (int i = 0; i < nvme.Count; i++)
			{
				nvme[i].LiveTemp = temps[i];
			}
			// Isteresi: l'avviso compare a 70 °C e sparisce solo sotto i 67 °C, così non lampeggia.
			bool hot = _ssdHot ? disks.Any((DiskInfo d) => d.LiveTemp >= DiskInfo.SsdHotC - 3) : disks.Any((DiskInfo d) => d.LiveTemp >= DiskInfo.SsdHotC);
			if (hot != _ssdHot)
			{
				_ssdHot = hot;
				if (_lastAnalysis.HasValue)
				{
					BuildHealth(_lastAnalysis.Value.Junk, _lastAnalysis.Value.Startup, _lastAnalysis.Value.Todo);
				}
			}
		}
		catch
		{
		}
		finally
		{
			_tempBusy = false;
		}
	}

	private static (long Total, long Free) SystemDisk()
	{
		try
		{
			DriveInfo driveInfo = new DriveInfo(SystemInfo.SystemDrive + Path.DirectorySeparatorChar);
			return (Total: driveInfo.TotalSize, Free: driveInfo.AvailableFreeSpace);
		}
		catch
		{
			return (Total: 0L, Free: 0L);
		}
	}

	private void UpdateLive()
	{
		(long, long, int) memory = SystemInfo.GetMemory();
		RamValue.Text = memory.Item3 + "%";
		RamBar.Value = memory.Item3;
		RamSpark.Add(memory.Item3);
		RamDetail.Text = Fmt.Bytes(memory.Item1 - memory.Item2) + " usati di " + Fmt.Bytes(memory.Item1);
		double cpuUsage = SystemInfo.GetCpuUsage();
		CpuValue.Text = cpuUsage.ToString("0") + "%";
		CpuBar.Value = cpuUsage;
		CpuSpark.Add(cpuUsage);
		double? cpuTemp = CpuTemperature.Read();
		if (cpuTemp.HasValue)
		{
			CpuTemp.Text = cpuTemp.Value.ToString("0") + " °C";
			CpuTemp.Foreground = cpuTemp >= 90 ? Palette.Danger : (cpuTemp >= 80 ? Palette.Warn : Palette.Ok);
			CpuTemp.ToolTip = "Temperatura letta da " + CpuTemperature.Source;
			CpuTemp.Visibility = Visibility.Visible;
		}
		else
		{
			CpuTemp.Visibility = Visibility.Collapsed;
		}
		UpdateGpu();
		(long, long) tuple = SystemDisk();
		if (tuple.Item1 > 0)
		{
			double value = 100.0 * (double)(tuple.Item1 - tuple.Item2) / (double)tuple.Item1;
			DiskValue.Text = value.ToString("0") + "%";
			DiskBar.Value = value;
			DiskDetail.Text = Fmt.Bytes(tuple.Item2) + " liberi di " + Fmt.Bytes(tuple.Item1);
		}
	}

	private void UpdateGpu()
	{
		List<GpuSample> samples;
		try
		{
			samples = GpuMonitor.Sample();
		}
		catch
		{
			samples = new List<GpuSample>();
		}
		if (samples.Count == 0)
		{
			GpuCard.Visibility = Visibility.Collapsed;
			if (_hasGpu)
			{
				_hasGpu = false;
				ApplyLayout();
			}
			return;
		}
		GpuSample main = samples[0];
		GpuValue.Text = main.Util.ToString("0") + "%";
		GpuBar.Value = main.Util;
		List<string> head = new List<string>();
		if (main.TempC.HasValue)
		{
			head.Add(main.TempC + " °C");
		}
		if (main.PowerW.HasValue)
		{
			head.Add(main.PowerW.Value.ToString("0") + " W");
		}
		if (main.FanPct.HasValue)
		{
			head.Add("ventola " + main.FanPct + "%");
		}
		if (head.Count == 0 && main.Util < 0.5)
		{
			head.Add("A riposo");
		}
		GpuTemp.Text = string.Join("  •  ", head);
		GpuTemp.Foreground = (main.TempC >= 85) ? Palette.Danger : ((main.TempC >= 75) ? Palette.Warn : Palette.Ok);
		List<string> lines = new List<string> { main.Adapter.ShortName.Replace("NVIDIA GeForce ", "").Replace("AMD Radeon ", "Radeon ") };
		if (main.Adapter.IsIntegrated)
		{
			lines.Add("Memoria condivisa " + Fmt.Bytes(main.SharedUsed));
		}
		else
		{
			lines.Add("Memoria video " + Fmt.Bytes(main.DedicatedUsed) + " di " + Fmt.Bytes(main.Adapter.DedicatedTotal));
		}
		foreach (GpuSample other in samples.Skip(1))
		{
			lines.Add(other.Adapter.ShortName + (other.Adapter.IsIntegrated ? " (integrata)" : "") + ": " + other.Util.ToString("0") + "%");
		}
		GpuDetail.Text = string.Join("\n", lines);
	}

	private async Task AnalyzeAsync()
	{
		if (_analyzing)
		{
			return;
		}
		_analyzing = true;
		try
		{
			(long, int, int) tuple = await Task.Run(() =>
			{
				long num = 0L;
				foreach (CleanCategory item3 in Cleaner.BuildCategories())
				{
					if (item3.DefaultSelected)
					{
						num += Cleaner.Scan(item3).Size;
					}
				}
				int item = Enumerable.Count(StartupManager.Load(), (StartupItem i) => i.IsEnabled);
				int item2 = Enumerable.Count(TweakCatalog.All, (Tweak t) => t.Recommended && t.IsAvailable && !t.Check());
				return (Junk: num, Startup: item, Todo: item2);
			});
			JunkValue.Text = Fmt.Bytes(tuple.Item1);
			BuildHealth(tuple.Item1, tuple.Item2, tuple.Item3);
		}
		catch
		{
			StatusTitle.Text = "Analisi non riuscita";
		}
		finally
		{
			_analyzing = false;
		}
	}

	private void BuildHealth(long junk, int startup, int todo)
	{
		_lastAnalysis = (junk, startup, todo);
		List<HealthItem> list = new List<HealthItem>();
		int num = 100;
		if (junk > 314572800)
		{
			num -= ((junk > 2147483648u) ? 12 : 6);
			list.Add(new HealthItem
			{
				Icon = "\ue7ba",
				StateBrush = Palette.Warn,
				Title = Fmt.Bytes(junk) + " di file inutili da eliminare",
				Detail = "File temporanei, cache e log che occupano spazio senza servire a nulla.",
				ButtonText = "Pulisci",
				Target = "clean"
			});
		}
		else
		{
			list.Add(new HealthItem
			{
				Title = "Disco pulito",
				Detail = "Pochi file temporanei: nessuna pulizia necessaria."
			});
		}
		if (startup > 6)
		{
			num -= ((startup > 12) ? 12 : 6);
			list.Add(new HealthItem
			{
				Icon = "\ue7ba",
				StateBrush = Palette.Warn,
				Title = $"{startup} app si avviano insieme a Windows",
				Detail = "Ogni app in avvio automatico allunga l'accensione e occupa memoria anche se non la usi.",
				ButtonText = "Gestisci",
				Target = "startup"
			});
		}
		else
		{
			list.Add(new HealthItem
			{
				Title = "Avvio leggero",
				Detail = $"{startup} app in avvio automatico: un numero che non rallenta l'accensione.",
				ButtonText = "Vedi",
				Target = "startup"
			});
		}
		if (todo > 0)
		{
			num -= Math.Min(10, todo);
			list.Add(new HealthItem
			{
				Icon = "\ue7ba",
				StateBrush = Palette.Accent,
				Title = $"{todo} ottimizzazioni consigliate non ancora attive",
				Detail = "Modifiche sicure e reversibili per prestazioni e privacy, ognuna spiegata in dettaglio.",
				ButtonText = "Vedi",
				Target = "tweaks"
			});
		}
		else
		{
			list.Add(new HealthItem
			{
				Title = "Ottimizzazioni consigliate attive",
				Detail = "Tutte le modifiche consigliate sono già applicate."
			});
		}
		(long, long) tuple = SystemDisk();
		if (tuple.Item1 > 0)
		{
			double num2 = 100.0 * (double)tuple.Item2 / (double)tuple.Item1;
			if (num2 < 15.0)
			{
				num -= ((num2 < 8.0) ? 20 : 10);
				list.Add(new HealthItem
				{
					Icon = "\ue7ba",
					StateBrush = Palette.Danger,
					Title = "Spazio sul disco di sistema quasi esaurito",
					Detail = "Restano " + Fmt.Bytes(tuple.Item2) + ". Sotto il 15% Windows rallenta e gli aggiornamenti possono fallire.",
					ButtonText = "Libera spazio",
					Target = "storage"
				});
			}
		}
		int item = SystemInfo.GetMemory().LoadPercent;
		if (item >= 85)
		{
			num -= 12;
			list.Add(new HealthItem
			{
				Icon = "\ue7ba",
				StateBrush = Palette.Danger,
				Title = $"Memoria RAM quasi piena ({item}%)",
				Detail = "Chiudi i programmi che non usi o premi Boost per liberare memoria.",
				ButtonText = "Vedi processi",
				Target = "processes"
			});
		}
		else if (item >= 70)
		{
			num -= 5;
		}
		DiskInfo? hotDisk = !_ssdHot ? null : _disks?.Where((DiskInfo d) => d.LiveTemp.HasValue).OrderByDescending((DiskInfo d) => d.LiveTemp).FirstOrDefault();
		if (hotDisk != null)
		{
			bool veryHot = hotDisk.LiveTemp >= DiskInfo.SsdHotC + 10;
			num -= veryHot ? 10 : 5;
			list.Add(new HealthItem
			{
				Icon = "",
				StateBrush = veryHot ? Palette.Danger : Palette.Warn,
				Title = $"SSD caldo: {hotDisk.Name} a {hotDisk.LiveTemp} °C",
				Detail = "Sopra i 70 °C l'SSD rallenta per proteggersi e invecchia prima. Aggiungi un dissipatore sull'SSD (spesso la scheda madre ne ha uno da montare) o migliora il ricircolo d'aria nel case.",
				ButtonText = "Salute dischi",
				Target = "bench"
			});
		}
		StressInterruption? stress = StressMarker.Interrupted();
		if (stress != null && stress.PowerLoss)
		{
			num -= 15;
			list.Add(new HealthItem
			{
				Icon = "",
				StateBrush = Palette.Danger,
				Title = "Il PC si è spento all'improvviso durante lo stress test",
				Detail = $"Il test del {stress.Data.Start:dd/MM HH:mm} si è interrotto dopo {(int)(stress.Data.ElapsedSec / 60)} minuti. Con il PC sotto sforzo la causa più probabile è l'alimentatore o il calore: apri la pagina per i dettagli.",
				ButtonText = "Dettagli",
				Target = "stress"
			});
		}
		int? hot = GpuMonitor.HottestRecent;
		if (hot >= 85)
		{
			num -= 10;
			list.Add(new HealthItem
			{
				Icon = "",
				StateBrush = Palette.Danger,
				Title = $"Scheda video troppo calda ({hot} °C)",
				Detail = "Sopra gli 85 °C la scheda rallenta per proteggersi e può causare blocchi o spegnimenti. Pulisci le ventole dalla polvere e controlla che il case sia ben aerato.",
				ButtonText = "Diagnosi",
				Target = "diagnosis"
			});
		}
		List<string> integrated = (GpuMonitor.Adapters.Any((GpuAdapter a) => !a.IsIntegrated) ? GpuMonitor.Adapters.Where((GpuAdapter a) => a.IsIntegrated).Select((GpuAdapter a) => a.ShortName) : Enumerable.Empty<string>()).ToList();
		DisplayDriver? oldDriver = GpuMonitor.DisplayDrivers().Where((DisplayDriver d) => d.AgeDays > 180 && !integrated.Any((string n) => string.Equals(n, d.Name, StringComparison.OrdinalIgnoreCase))).OrderByDescending((DisplayDriver d) => d.AgeDays).FirstOrDefault();
		if (oldDriver != null)
		{
			num -= 3;
			list.Add(new HealthItem
			{
				Icon = "",
				StateBrush = Palette.Accent,
				Title = $"Driver di «{oldDriver.Name}» vecchio di {oldDriver.AgeDays / 30} mesi",
				Detail = "I driver aggiornati correggono bug e crash e migliorano le prestazioni nei giochi e nelle app.",
				ButtonText = "Aggiorna",
				Target = "drivers"
			});
		}
		else
		{
			list.Add(new HealthItem
			{
				Title = "Driver della scheda video recenti",
				Detail = "Il driver video è stato aggiornato negli ultimi 6 mesi.",
				ButtonText = "Vedi driver",
				Target = "drivers"
			});
		}
		num = Math.Clamp(num, 30, 100);
		ScoreText.Text = num.ToString();
		ScoreArc.Data = Arc(66.0, 66.0, 58.0, (double)num / 100.0);
		TextBlock statusTitle = StatusTitle;
		string text;
		if (num >= 85)
		{
			text = "Il PC è in ottima forma";
		}
		else
		{
			text = ((num >= 65) ? "Qualcosa si può migliorare" : "Il PC ha bisogno di attenzione");
		}
		statusTitle.Text = text;
		HealthList.ItemsSource = list;
	}

	private static Geometry Arc(double cx, double cy, double radius, double fraction)
	{
		//IL_0036: Unknown result type (might be due to invalid IL or missing references)
		//IL_0051: Unknown result type (might be due to invalid IL or missing references)
		//IL_005c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0070: Unknown result type (might be due to invalid IL or missing references)
		//IL_0073: Unknown result type (might be due to invalid IL or missing references)
		fraction = Math.Clamp(fraction, 0.001, 0.999);
		double num = fraction * 2.0 * Math.PI;
		Point startPoint = new Point(cx, cy - radius);
		Point point = new Point(cx + radius * Math.Sin(num), cy - radius * Math.Cos(num));
		PathFigure pathFigure = new PathFigure
		{
			StartPoint = startPoint,
			IsClosed = false
		};
		pathFigure.Segments.Add(new ArcSegment(point, new Size(radius, radius), 0.0, num > Math.PI, SweepDirection.Clockwise, isStroked: true));
		return new PathGeometry
		{
			Figures = { pathFigure }
		};
	}

	private async void Boost_Click(object sender, RoutedEventArgs e)
	{
		BoostBtn.IsEnabled = false;
		BoostResult.Text = "Ottimizzazione in corso…";
		try
		{
			(long, long) tuple = await BoostService.RunAsync(cleanTemp: true);
			string text = $"liberati {Fmt.Bytes(tuple.Item1)} di RAM e {Fmt.Bytes(tuple.Item2)} di file temporanei";
			BoostResult.Text = "Fatto: " + text + ".";
			History.Add("Boost", "Boost manuale: " + text);
		}
		catch (Exception ex)
		{
			BoostResult.Text = "Boost non riuscito: " + ex.Message;
		}
		BoostBtn.IsEnabled = true;
		UpdateLive();
		await AnalyzeAsync();
	}

	private void Go_Click(object sender, RoutedEventArgs e)
	{
		if (sender is Button { Tag: string { Length: >0 } tag })
		{
			NavigateRequested?.Invoke(tag);
		}
	}
}
