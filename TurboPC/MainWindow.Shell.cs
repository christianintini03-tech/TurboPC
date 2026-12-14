using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TurboPC.Core;

namespace TurboPC;

/// <summary>Una voce della ricerca rapida (Ctrl+K).</summary>
public sealed class PaletteEntry
{
	public string Icon { get; init; } = "";

	public string Title { get; init; } = "";

	public string Detail { get; init; } = "";

	public string Where { get; init; } = "";

	public string Key { get; init; } = "";

	internal string Haystack { get; init; } = "";

	internal string TitleNorm { get; init; } = "";
}

/// <summary>Cornice della finestra: ricerca, menu richiudibile, barra di stato, animazione tra le pagine.</summary>
public partial class MainWindow
{
	/// <summary>Parole in più per trovare le pagine anche con termini diversi dal titolo.</summary>
	private static readonly Dictionary<string, string> PageKeywords = new Dictionary<string, string>
	{
		["home"] = "stato boost panoramica riepilogo ram cpu gpu",
		["clean"] = "file temporanei cache cestino spazio log pulire",
		["tweaks"] = "ottimizzazioni registro servizi privacy gaming prestazioni impostazioni windows",
		["startup"] = "esecuzione automatica programmi all'avvio accensione lenta",
		["processes"] = "task manager programmi aperti chiudi memoria",
		["apps"] = "programmi installati disinstalla winget reinstallare formattazione",
		["storage"] = "dischi spazio ssd partizioni",
		["folder"] = "file grandi duplicati riorganizza cartelle",
		["diagnosis"] = "errori registro eventi crash schermata blu problemi",
		["drivers"] = "windows update aggiornamenti driver",
		["bench"] = "benchmark test velocità salute ssd punteggio confronto",
		["stress"] = "temperatura stabilità alimentatore surriscaldamento",
		["repair"] = "sfc dism antivirus defender ripara stampa spooler punto di ripristino",
		["network"] = "internet wifi dns connessione ip",
		["tools"] = "strumenti pannello di controllo gestione dispositivi",
		["history"] = "cronologia impostazioni boost intelligente"
	};

	private readonly DispatcherTimer _statusTimer = new DispatcherTimer
	{
		Interval = TimeSpan.FromSeconds(2.0)
	};

	private List<PaletteEntry>? _index;

	private long _stPrevIdle;

	private long _stPrevTotal;

	private int _statusTick;

	/// <summary>Una pagina del programma: chiave usata da Create(), titolo, icona e sezione.</summary>
	private sealed record PageInfo(string Key, string Title, string Icon, string Hub);

	/// <summary>Una sezione: raggruppa più pagine sotto un'unica voce.</summary>
	private sealed record HubInfo(string Key, string Title, string Icon);

	private static readonly HubInfo[] Hubs =
	{
		new HubInfo("home", "Home", ""),
		new HubInfo("pulizia", "Pulizia", ""),
		new HubInfo("ottimizza", "Ottimizza", ""),
		new HubInfo("sistema", "Sistema", ""),
		new HubInfo("strumenti", "Strumenti", "")
	};

	private static readonly PageInfo[] Pages =
	{
		new PageInfo("home", "Home", "", "home"),
		new PageInfo("clean", "Pulizia", "", "pulizia"),
		new PageInfo("storage", "Archiviazione", "", "pulizia"),
		new PageInfo("folder", "Analisi cartella", "", "pulizia"),
		new PageInfo("apps", "App installate", "", "pulizia"),
		new PageInfo("tweaks", "Ottimizzazioni", "", "ottimizza"),
		new PageInfo("startup", "Avvio automatico", "", "ottimizza"),
		new PageInfo("processes", "Processi", "", "ottimizza"),
		new PageInfo("game", "Modalit\u00E0 gioco", "\uE7FC", "ottimizza"),
		new PageInfo("gameprofiles", "Profili per gioco", "\uE713", "ottimizza"),
		new PageInfo("fps", "Confronto FPS", "\uE9D2", "ottimizza"),
		new PageInfo("slow", "Cosa rallenta il PC", "\uE9D9", "sistema"),
		new PageInfo("diagnosis", "Diagnosi problemi", "", "sistema"),
		new PageInfo("drivers", "Driver e aggiornamenti", "", "sistema"),
		new PageInfo("bench", "Benchmark e salute", "", "sistema"),
		new PageInfo("stress", "Stress test", "", "sistema"),
		new PageInfo("repair", "Protezione e riparazione", "", "strumenti"),
		new PageInfo("network", "Rete", "", "strumenti"),
		new PageInfo("tools", "Strumenti", "", "strumenti"),
		new PageInfo("history", "Cronologia e impostazioni", "", "strumenti")
	};

	private string _currentKey = "";

	private bool _syncingNav;

	private void InitShell()
	{
		string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
		int plus = version.IndexOf('+');
		if (plus > 0)
		{
			version = version.Substring(0, plus);
		}
		StVersion.Text = "TurboPC " + version;
		StDiskLabel.Text = "Disco " + SystemInfo.SystemDrive;
		BuildSideItems();
		ApplyThemeLayout();
		ThemeManager.Changed += OnThemeChanged;
		Closed += (object? _, EventArgs _) => ThemeManager.Changed -= OnThemeChanged;
		PreviewKeyDown += Window_PreviewKeyDown;
		_statusTimer.Tick += (object? _, EventArgs _) => UpdateStatus();
		Loaded += (object _, RoutedEventArgs _) =>
		{
			UpdateStatus();
			_statusTimer.Start();
			StartUpdateChecks();
		};
		Host.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((object _, ScrollChangedEventArgs _) => UpdateHeaderTitle()));
		SizeChanged += (object _, SizeChangedEventArgs _) => UpdateNarrow();
		InitLiveUpdates();
	}

	// ---------- Animazione tra le pagine ----------

	private void AnimatePageIn()
	{
		var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
		Host.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
		if (Host.RenderTransform is TranslateTransform t)
		{
			t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10.0, 0.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
		}
	}

	// ---------- Menu laterale ----------

	private const double SidebarWide = 236.0;

	private const double SidebarNarrow = 64.0;

	/// <summary>Riempie il menu laterale: tutte le pagine con icona e nome, raggruppate per sezione con uno spazio tra i gruppi.</summary>
	private void BuildSideItems()
	{
		SideItems.Children.Clear();
		string? lastHub = null;
		foreach (PageInfo p in Pages)
		{
			if (lastHub != null && p.Hub != lastHub)
			{
				var line = new Border { Height = 1, Margin = new Thickness(21, 8, 21, 8) };
				line.SetResourceReference(Border.BackgroundProperty, "LineBrush");
				SideItems.Children.Add(line);
			}
			lastHub = p.Hub;
			var rb = new RadioButton { Content = p.Title, Uid = p.Title, Tag = p.Icon, CommandParameter = p.Key, Style = (Style)FindResource("SideItem") };
			rb.Checked += SideItem_Checked;
			SideItems.Children.Add(rb);
		}
		ApplySidebarState(AppSettings.Current.SidebarCollapsed, animate: false);
	}

	private void SideItem_Checked(object sender, RoutedEventArgs e)
	{
		if (!_syncingNav && sender is RadioButton { CommandParameter: string key })
		{
			Navigate(key);
		}
	}

	/// <summary>Sotto questa larghezza della finestra il menu si riduce da solo a icone.</summary>
	private const double NarrowWindow = 1180.0;

	private bool _narrow;

	/// <summary>Scelta fatta a mano mentre la finestra è stretta (non viene salvata).</summary>
	private bool? _narrowChoice;

	private bool _sidebarCollapsed;

	private void SidebarToggle_Click(object sender, RoutedEventArgs e) => ToggleSidebar();

	/// <summary>Espande o riduce il menu (pulsante in alto, Ctrl+B o ricerca rapida).</summary>
	private void ToggleSidebar()
	{
		bool collapse = !_sidebarCollapsed;
		if (_narrow)
		{
			_narrowChoice = collapse;
		}
		else
		{
			AppSettings.Current.SidebarCollapsed = collapse;
			AppSettings.Current.Save();
		}
		ApplySidebarState(collapse, animate: true);
	}

	/// <summary>Finestra stretta: menu a icone per lasciare spazio alla pagina; tornando larga si ripristina la scelta salvata.</summary>
	private void UpdateNarrow()
	{
		bool narrow = ActualWidth > 0 && ActualWidth < NarrowWindow;
		if (narrow == _narrow)
		{
			return;
		}
		_narrow = narrow;
		_narrowChoice = null;
		bool collapse = narrow || AppSettings.Current.SidebarCollapsed;
		if (collapse != _sidebarCollapsed)
		{
			ApplySidebarState(collapse, animate: IsLoaded);
		}
	}

	/// <summary>Menu espanso (icone e nomi) o ridotto (solo icone, il nome compare passandoci sopra).</summary>
	private void ApplySidebarState(bool collapsed, bool animate)
	{
		_sidebarCollapsed = collapsed;
		SidebarToggle.Content = collapsed ? "\uE8A0" : "\uE89F";
		SidebarToggle.ToolTip = collapsed ? "Espandi il menu" : "Riduci il menu a icone";
		double target = collapsed ? SidebarNarrow : SidebarWide;
		// Riducendo, i nomi spariscono subito; espandendo, ricompaiono a fine animazione (così non vanno a capo).
		if (collapsed)
		{
			SetSideLabels(visible: false);
		}
		if (!animate)
		{
			Sidebar.BeginAnimation(WidthProperty, null);
			Sidebar.Width = target;
			SetSideLabels(!collapsed);
			return;
		}
		var anim = new DoubleAnimation(Sidebar.ActualWidth, target, TimeSpan.FromMilliseconds(200))
		{
			EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
		};
		anim.Completed += (object? _, EventArgs _) =>
		{
			Sidebar.BeginAnimation(WidthProperty, null);
			Sidebar.Width = target;
			if (!collapsed)
			{
				SetSideLabels(visible: true);
			}
		};
		Sidebar.BeginAnimation(WidthProperty, anim);
	}

	private void SetSideLabels(bool visible)
	{
		SideTitle.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
		foreach (ContentControl item in SideItems.Children.OfType<ContentControl>().Concat(SideActions.Children.OfType<ContentControl>()))
		{
			string title = item.Uid;
			item.Content = visible ? title : null;
			if (item is RadioButton)
			{
				item.ToolTip = visible ? null : title;
			}
		}
	}

	/// <summary>Apre una pagina per chiave (usato da menu, Home e ricerca).</summary>
	public void Navigate(string key)
	{
		SettingsPopup.IsOpen = false;
		PageInfo page = Pages.FirstOrDefault((PageInfo p) => p.Key == key) ?? Pages[0];
		_currentKey = page.Key;
		_syncingNav = true;
		try
		{
			foreach (RadioButton rb in SideItems.Children.OfType<RadioButton>())
			{
				rb.IsChecked = (rb.CommandParameter as string) == page.Key;
			}
		}
		finally
		{
			_syncingNav = false;
		}
		PageTitle.Text = page.Title;
		Show(page.Key);
		// Il nome nella barra in alto compare solo quando il titolo grande della pagina esce dalla vista.
		_pageH1 = null;
		SetHeaderTitle(false);
		Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
		{
			_pageH1 = FindH1(Host);
			UpdateHeaderTitle();
		});
	}

	// ---------- Titolo nella barra in alto ----------

	private TextBlock? _pageH1;

	private bool _headerTitleShown;

	private TextBlock? FindH1(DependencyObject root)
	{
		Style? h1 = TryFindResource("H1") as Style;
		var queue = new Queue<DependencyObject>();
		queue.Enqueue(root);
		while (queue.Count > 0)
		{
			DependencyObject d = queue.Dequeue();
			if (d is TextBlock tb && h1 != null && tb.Style == h1)
			{
				return tb;
			}
			int n = VisualTreeHelper.GetChildrenCount(d);
			for (int i = 0; i < n; i++)
			{
				queue.Enqueue(VisualTreeHelper.GetChild(d, i));
			}
		}
		return null;
	}

	private void UpdateHeaderTitle()
	{
		bool show;
		if (_pageH1 == null || !_pageH1.IsVisible)
		{
			show = _pageH1 == null;
		}
		else
		{
			show = _pageH1.TranslatePoint(new Point(0.0, _pageH1.ActualHeight), Host).Y < 2.0;
		}
		SetHeaderTitle(show);
	}

	private void SetHeaderTitle(bool show)
	{
		if (show == _headerTitleShown)
		{
			return;
		}
		_headerTitleShown = show;
		PageTitle.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1.0 : 0.0, TimeSpan.FromMilliseconds(150)));
	}

	// ---------- Tema ----------

	private void ApplyThemeLayout()
	{
		ApplyTitleBar();
	}

	private void OnThemeChanged()
	{
		ApplyThemeLayout();
		// I grafici disegnano i colori a mano: vanno ridisegnati, anche nelle pagine non visibili.
		foreach (UserControl page in _pages.Values)
		{
			InvalidateCharts(page);
		}
	}

	private static void InvalidateCharts(DependencyObject root)
	{
		foreach (object child in LogicalTreeHelper.GetChildren(root))
		{
			if (child is TurboPC.Views.LineChart or TurboPC.Views.Sparkline)
			{
				((UIElement)child).InvalidateVisual();
			}
			if (child is DependencyObject d)
			{
				InvalidateCharts(d);
			}
		}
	}

	/// <summary>Barra del titolo di Windows chiara o scura come il tema.</summary>
	private void ApplyTitleBar()
	{
		try
		{
			IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
			if (hwnd != IntPtr.Zero)
			{
				int dark = ThemeManager.IsLight ? 0 : 1;
				Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
				ApplyBackdrop(hwnd);
			}
		}
		catch
		{
		}
	}

	/// <summary>
	/// Trasparenza (con qualsiasi stile): la finestra diventa trasparente pixel per pixel e si vede cosa c'è dietro,
	/// quanto lo decide il cursore Intensità. Se Windows non lo accetta si usa lo sfondo pieno dello stile.
	/// </summary>
	private void ApplyBackdrop(IntPtr hwnd)
	{
		System.Windows.Interop.HwndSource? src = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
		if (src?.CompositionTarget == null)
		{
			return;
		}
		// Nessun effetto di Windows (acrilico o mica): coprirebbe la trasparenza con la sua tinta.
		int noBackdrop = 1;
		Native.DwmSetWindowAttribute(hwnd, 38, ref noBackdrop, 4);
		if (ThemeManager.IsTransparent && Native.SetSeeThrough(hwnd, on: true))
		{
			src.CompositionTarget.BackgroundColor = System.Windows.Media.Colors.Transparent;
			SetResourceReference(BackgroundProperty, "WindowBgBrush");
			return;
		}
		Native.SetSeeThrough(hwnd, on: false);
		src.CompositionTarget.BackgroundColor = ThemeManager.IsLight ? System.Windows.Media.Colors.White : System.Windows.Media.Colors.Black;
		if (ThemeManager.IsTransparent && ThemeManager.OpaqueWindowBackground != null)
		{
			// Trasparenza chiesta ma Windows non la applica: sfondo pieno dello stile.
			Background = ThemeManager.OpaqueWindowBackground;
		}
		else
		{
			SetResourceReference(BackgroundProperty, "WindowBgBrush");
		}
	}

	private void Gear_Click(object sender, RoutedEventArgs e)
	{
		string pref = ThemeManager.Preference;
		_syncingNav = true;
		ThemeAuto.IsChecked = pref == ThemeManager.Auto;
		ThemeLight.IsChecked = pref == ThemeManager.Light;
		ThemeDark.IsChecked = pref == ThemeManager.Dark;
		ThemeGlass.IsChecked = pref == ThemeManager.Glass;
		TransparencySwitch.IsChecked = ThemeManager.IsTransparent;
		TransparencySwitch.IsEnabled = ThemeManager.TransparencySupported;
		TransparencySlider.Value = Math.Clamp(AppSettings.Current.TransparencyLevel, 0, 100);
		TransparencySlider.IsEnabled = ThemeManager.IsTransparent;
		TransparencyValue.Text = (int)TransparencySlider.Value + "%";
		TransparencyDetail.Text = ThemeManager.TransparencySupported ? "Mostra ciò che c'è dietro la finestra; quanto lo decidi con Intensità" : "Richiede Windows 10 (1809) o successivo";
		_syncingNav = false;
		ThemeAutoDetail.Text = "Ora Windows è " + (ThemeManager.WindowsUsesLight() ? "chiaro → tema Chiaro" : "scuro → tema Grafite");
		SettingsPopup.PlacementTarget = (UIElement)sender;
		// A destra del pulsante, con il bordo inferiore allineato al pulsante.
		FrameworkElement target = (FrameworkElement)sender;
		SettingsPopup.Placement = PlacementMode.Top;
		SettingsPopup.HorizontalOffset = target.ActualWidth + 8;
		SettingsPopup.VerticalOffset = target.ActualHeight;
		SettingsPopup.IsOpen = true;
	}

	private void ThemeOption_Checked(object sender, RoutedEventArgs e)
	{
		if (!_syncingNav && sender is RadioButton { Tag: string pref })
		{
			ThemeManager.SetPreference(pref);
			SettingsPopup.IsOpen = false;
		}
	}

	private void Transparency_Click(object sender, RoutedEventArgs e)
	{
		if (sender is System.Windows.Controls.Primitives.ToggleButton t)
		{
			ThemeManager.SetTransparency(t.IsChecked == true);
			TransparencySlider.IsEnabled = ThemeManager.IsTransparent;
		}
	}

	private System.Windows.Threading.DispatcherTimer? _levelTimer;

	/// <summary>Il cursore aggiorna il valore subito e applica la trasparenza poco dopo, per non ridisegnare a ogni passo.</summary>
	private void TransparencySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
	{
		if (TransparencyValue == null || _syncingNav)
		{
			return;
		}
		int level = (int)Math.Round(e.NewValue / 5.0) * 5;
		TransparencyValue.Text = level + "%";
		if (_levelTimer == null)
		{
			_levelTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
			_levelTimer.Tick += (object? _, EventArgs _) =>
			{
				_levelTimer!.Stop();
				ThemeManager.SetTransparencyLevel((int)Math.Round(TransparencySlider.Value / 5.0) * 5);
			};
		}
		_levelTimer.Stop();
		_levelTimer.Start();
	}

	private void OpenHistory_Click(object sender, RoutedEventArgs e)
	{
		SettingsPopup.IsOpen = false;
		Navigate("history");
	}

	// ---------- Barra di stato ----------

	private void UpdateStatus()
	{
		try
		{
			(long total, long avail, int load) = SystemInfo.GetMemory();
			StRam.Text = load + "%";
			StRamBar.Value = load;
			StRam.Foreground = Level(load, 80, 92);
			StRam.ToolTip = Fmt.Bytes(total - avail) + " usati di " + Fmt.Bytes(total);

			double cpu = CpuSample();
			StCpu.Text = cpu.ToString("0") + "%";
			StCpuBar.Value = cpu;
			StCpu.Foreground = Level(cpu, 80, 95);
			UpdateStatusCpuTemp();

			UpdateStatusGpu();

			if (_statusTick++ % 15 == 0)
			{
				var drive = new DriveInfo(SystemInfo.SystemDrive + Path.DirectorySeparatorChar);
				double freePct = 100.0 * drive.AvailableFreeSpace / Math.Max(1L, drive.TotalSize);
				StDisk.Text = Fmt.Bytes(drive.AvailableFreeSpace) + " liberi";
				StDisk.Foreground = freePct < 10 ? Palette.Danger : (freePct < 20 ? Palette.Warn : Palette.Text);
			}
			if (_statusTick % 10 == 1)
			{
				UpdateStatusDiskTemp();
			}
		}
		catch
		{
		}
	}

	private int? _sysDisk;

	private bool _diskTempBusy;

	/// <summary>Temperatura CPU letta da MSI Afterburner, se è aperto; altrimenti la voce resta nascosta.</summary>
	private void UpdateStatusCpuTemp()
	{
		double? t = CpuTemperature.Read();
		if (!t.HasValue)
		{
			StCpuTemp.Visibility = Visibility.Collapsed;
			StCpuItem.ToolTip = "Uso del processore. Per vedere anche la temperatura tieni aperto MSI Afterburner: Windows da solo non la rende disponibile ai programmi.";
			return;
		}
		StCpuTemp.Text = t.Value.ToString("0") + " °C";
		StCpuTemp.Foreground = t >= 90 ? Palette.Danger : (t >= 80 ? Palette.Warn : Palette.Ok);
		StCpuTemp.Visibility = Visibility.Visible;
		StCpuItem.ToolTip = "Uso e temperatura del processore (temperatura letta da " + CpuTemperature.Source + ")";
	}

	/// <summary>Temperatura dell'SSD di sistema (solo NVMe), letta in background ogni 20 secondi.</summary>
	private async void UpdateStatusDiskTemp()
	{
		if (_diskTempBusy)
		{
			return;
		}
		_diskTempBusy = true;
		try
		{
			if (!_sysDisk.HasValue)
			{
				HardwareSpecs h = await HardwareInfo.LoadAsync();
				DiskInfo? sys = h.Disks.FirstOrDefault((DiskInfo d) => d.IsSystem);
				if (sys == null || !sys.Bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase))
				{
					return;
				}
				_sysDisk = sys.Number;
			}
			int disk = _sysDisk.Value;
			int? t = await System.Threading.Tasks.Task.Run(() => DiskHealth.ReadNvmeTemp(disk));
			if (!t.HasValue)
			{
				StDiskTemp.Visibility = Visibility.Collapsed;
				return;
			}
			StDiskTemp.Text = t + " °C";
			StDiskTemp.Foreground = t >= DiskInfo.SsdHotC + 5 ? Palette.Danger : (t >= DiskInfo.SsdHotC ? Palette.Warn : Palette.Ok);
			StDiskTemp.Visibility = Visibility.Visible;
			StDiskItem.ToolTip = "Spazio libero e temperatura dell'SSD di sistema";
		}
		catch
		{
		}
		finally
		{
			_diskTempBusy = false;
		}
	}

	private void UpdateStatusGpu()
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
			StGpuItem.Visibility = Visibility.Collapsed;
			return;
		}
		GpuSample main = samples[0];
		StGpu.Text = main.Util.ToString("0") + "%";
		if (main.TempC.HasValue)
		{
			StGpuTemp.Text = main.TempC + " °C";
			StGpuTemp.Foreground = main.TempC >= 85 ? Palette.Danger : (main.TempC >= 75 ? Palette.Warn : Palette.Ok);
		}
		else
		{
			StGpuTemp.Text = "";
		}
	}

	/// <summary>Uso CPU con contatori propri, per non disturbare la misura della Home.</summary>
	private double CpuSample()
	{
		if (!Native.GetSystemTimes(out long idle, out long kernel, out long user))
		{
			return 0.0;
		}
		long total = kernel + user;
		long dIdle = idle - _stPrevIdle;
		long dTotal = total - _stPrevTotal;
		bool first = _stPrevTotal == 0;
		_stPrevIdle = idle;
		_stPrevTotal = total;
		if (first || dTotal <= 0)
		{
			return 0.0;
		}
		return Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0.0, 100.0);
	}

	private Brush Level(double value, double warn, double danger)
	{
		if (value >= danger)
		{
			return Palette.Danger;
		}
		if (value >= warn)
		{
			return Palette.Warn;
		}
		return Palette.Text;
	}

	// ---------- Ricerca rapida (Ctrl+K) ----------

	private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
	{
		bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
		if (ctrl && (e.Key == Key.K || e.Key == Key.F))
		{
			OpenPalette();
			e.Handled = true;
		}
		else if (ctrl && e.Key == Key.B)
		{
			ToggleSidebar();
			e.Handled = true;
		}
		else if (e.Key == Key.Escape && SettingsPopup.IsOpen)
		{
			SettingsPopup.IsOpen = false;
			e.Handled = true;
		}
		else if (e.Key == Key.Escape && PaletteOverlay.Visibility == Visibility.Visible)
		{
			ClosePalette();
			e.Handled = true;
		}
	}

	private void Search_Click(object sender, RoutedEventArgs e) => OpenPalette();

	private void OpenPalette()
	{
		SettingsPopup.IsOpen = false;
		_index ??= BuildIndex();
		PaletteBox.Text = "";
		RefreshPalette();
		PaletteOverlay.Visibility = Visibility.Visible;
		PaletteCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(120)));
		Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
		{
			PaletteBox.Focus();
			Keyboard.Focus(PaletteBox);
		});
	}

	private void ClosePalette()
	{
		PaletteOverlay.Visibility = Visibility.Collapsed;
	}

	private void PaletteOverlay_MouseDown(object sender, MouseButtonEventArgs e) => ClosePalette();

	private void PaletteCard_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

	private void PaletteBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshPalette();

	private void PaletteBox_PreviewKeyDown(object sender, KeyEventArgs e)
	{
		int count = PaletteList.Items.Count;
		switch (e.Key)
		{
		case Key.Down:
			if (count > 0)
			{
				PaletteList.SelectedIndex = (PaletteList.SelectedIndex + 1) % count;
				PaletteList.ScrollIntoView(PaletteList.SelectedItem);
			}
			e.Handled = true;
			break;
		case Key.Up:
			if (count > 0)
			{
				PaletteList.SelectedIndex = (PaletteList.SelectedIndex - 1 + count) % count;
				PaletteList.ScrollIntoView(PaletteList.SelectedItem);
			}
			e.Handled = true;
			break;
		case Key.Return:
			OpenSelected();
			e.Handled = true;
			break;
		}
	}

	private void PaletteList_MouseUp(object sender, MouseButtonEventArgs e)
	{
		if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(PaletteList, d) is ListBoxItem)
		{
			OpenSelected();
		}
	}

	private void OpenSelected()
	{
		if (PaletteList.SelectedItem is PaletteEntry entry)
		{
			ClosePalette();
			if (entry.Key == "theme:transparency")
			{
				ThemeManager.SetTransparency(!ThemeManager.IsTransparent);
				return;
			}
			if (entry.Key == "ui:game")
			{
				_ = App.Current.ToggleGameModeAsync(this);
				return;
			}
			if (entry.Key == "ui:sidebar")
			{
				ToggleSidebar();
				return;
			}
			if (entry.Key == "ui:update")
			{
				_ = CheckForUpdateAsync(manual: true);
				return;
			}
			if (entry.Key.StartsWith("theme:", StringComparison.Ordinal))
			{
				ThemeManager.SetPreference(entry.Key.Substring(6));
				return;
			}
			Navigate(entry.Key);
		}
	}

	private void RefreshPalette()
	{
		string q = Norm(PaletteBox.Text.Trim());
		PaletteHint.Visibility = PaletteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		List<PaletteEntry> all = _index ?? new List<PaletteEntry>();
		List<PaletteEntry> results;
		if (q.Length == 0)
		{
			results = all.Where((PaletteEntry x) => x.Where == "Pagina").ToList();
		}
		else
		{
			string[] words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			results = (from x in all
				where words.All((string w) => x.Haystack.Contains(w))
				orderby x.TitleNorm.StartsWith(q) ? 0 : (x.TitleNorm.Contains(q) ? 1 : (words.All((string w) => x.TitleNorm.Contains(w)) ? 2 : 3)), x.Where == "Pagina" ? 0 : 1
				select x).Take(40).ToList();
		}
		PaletteList.ItemsSource = results;
		PaletteList.SelectedIndex = results.Count > 0 ? 0 : -1;
		PaletteEmpty.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	private List<PaletteEntry> BuildIndex()
	{
		var list = new List<PaletteEntry>();
		var pageTitles = new Dictionary<string, string>();
		foreach (PageInfo p in Pages)
		{
			pageTitles[p.Key] = p.Title;
			string hub = Hubs.First((HubInfo h) => h.Key == p.Hub).Title;
			list.Add(Entry(p.Icon, p.Title, "Apri la pagina · sezione " + hub, "Pagina", p.Key, hub + " " + PageKeywords.GetValueOrDefault(p.Key, "")));
		}
		list.Add(Entry("\uE790", "Tema Chiaro", "Bianco e blu", "Tema", "theme:light", "aspetto colori luce bianco"));
		list.Add(Entry("\uE790", "Tema Grafite", "Nero e lime", "Tema", "theme:dark", "aspetto colori scuro nero dark"));
		list.Add(Entry("\uE790", "Tema: segui Windows", "Chiaro o Grafite come la modalità di Windows", "Tema", "theme:auto", "aspetto colori automatico sistema"));
		list.Add(Entry("\uE790", "Tema Vetro", "Riquadri di vetro e blu, chiaro o scuro come Windows", "Tema", "theme:glass", "aspetto colori vetro trasparente glass liquid apple"));
		list.Add(Entry("\uE790", "Trasparenza: attiva o disattiva", "Finestra trasparente, con qualsiasi tema", "Tema", "theme:transparency", "trasparente vetro sfocato acrilico mica blur glass"));
		list.Add(Entry("\uE89F", "Menu laterale: espandi o riduci", "Anche con Ctrl+B", "Menu", "ui:sidebar", "menu barra laterale sidebar comprimi riduci espandi icone nomi"));
		list.Add(Entry("\uE895", "Cerca aggiornamenti di TurboPC", "Controlla su GitHub se c'\u00E8 una versione nuova", "TurboPC", "ui:update", "aggiorna aggiornamento versione nuova update github turbopc"));
		list.Add(Entry("\uE7FC", "Modalit\u00E0 gioco: attiva o disattiva", "Piano energetico al massimo, aggiornamenti in pausa, RAM liberata", "Gioco", "ui:game", "gioco giochi gaming game partita prestazioni fps"));
		void AddActions(string key, IEnumerable<ActionItem> items)
		{
			string where = pageTitles.GetValueOrDefault(key, key);
			foreach (ActionItem a in items)
			{
				list.Add(Entry(a.Icon, a.Title, a.WhatItDoes, where, key, a.Benefit));
			}
		}
		try
		{
			AddActions("repair", ActionCatalog.Repair());
			AddActions("network", ActionCatalog.Network());
			AddActions("tools", ActionCatalog.Tools());
		}
		catch
		{
		}
		try
		{
			foreach (Tweak t in TweakCatalog.All)
			{
				list.Add(Entry("", t.Title, t.WhatItDoes, "Ottimizzazioni · " + t.Category, "tweaks", t.Benefit));
			}
		}
		catch
		{
		}
		return list;
	}

	private static PaletteEntry Entry(string icon, string title, string detail, string where, string key, string extra)
	{
		return new PaletteEntry
		{
			Icon = icon,
			Title = title,
			Detail = detail,
			Where = where,
			Key = key,
			TitleNorm = Norm(title),
			Haystack = Norm(title + " " + detail + " " + where + " " + extra)
		};
	}

	/// <summary>Minuscole e senza accenti, così "velocita" trova "velocità".</summary>
	private static string Norm(string s)
	{
		string d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
		var sb = new StringBuilder(d.Length);
		foreach (char c in d)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				sb.Append(c);
			}
		}
		return sb.ToString();
	}
}
