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
		new PageInfo("diagnosis", "Diagnosi problemi", "", "sistema"),
		new PageInfo("drivers", "Driver e aggiornamenti", "", "sistema"),
		new PageInfo("bench", "Benchmark e salute", "", "sistema"),
		new PageInfo("stress", "Stress test", "", "sistema"),
		new PageInfo("repair", "Protezione e riparazione", "", "strumenti"),
		new PageInfo("network", "Rete", "", "strumenti"),
		new PageInfo("tools", "Strumenti", "", "strumenti"),
		new PageInfo("history", "Cronologia e impostazioni", "", "strumenti")
	};

	/// <summary>Ultima pagina aperta in ogni sezione: cliccando la sezione si torna lì.</summary>
	private readonly Dictionary<string, string> _lastInHub = new Dictionary<string, string>();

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
		BuildHubButtons();
		ApplyThemeLayout();
		ThemeManager.Changed += OnThemeChanged;
		Closed += (object? _, EventArgs _) => ThemeManager.Changed -= OnThemeChanged;
		PreviewKeyDown += Window_PreviewKeyDown;
		_statusTimer.Tick += (object? _, EventArgs _) => UpdateStatus();
		Loaded += (object _, RoutedEventArgs _) =>
		{
			UpdateStatus();
			_statusTimer.Start();
		};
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

	// ---------- Navigazione a sezioni ----------

	private void BuildHubButtons()
	{
		foreach (HubInfo hub in Hubs)
		{
			var top = new RadioButton { Content = hub.Title, Tag = hub.Key, Style = (Style)FindResource("HubTab") };
			top.Checked += Hub_Checked;
			TopHubs.Children.Add(top);
			var rail = new RadioButton { Tag = hub.Icon, CommandParameter = hub.Key, ToolTip = hub.Title, Style = (Style)FindResource("RailButton") };
			rail.Checked += Hub_Checked;
			RailHubs.Children.Add(rail);
		}
	}

	private void Hub_Checked(object sender, RoutedEventArgs e)
	{
		if (_syncingNav || sender is not RadioButton rb)
		{
			return;
		}
		string hub = (rb.CommandParameter as string) ?? (rb.Tag as string) ?? "home";
		string key = _lastInHub.GetValueOrDefault(hub) ?? Pages.First((PageInfo p) => p.Hub == hub).Key;
		Navigate(key);
	}

	private void SubTab_Checked(object sender, RoutedEventArgs e)
	{
		if (!_syncingNav && sender is RadioButton { CommandParameter: string key })
		{
			Navigate(key);
		}
	}

	/// <summary>Apre una pagina per chiave (usato da menu, Home e ricerca).</summary>
	public void Navigate(string key)
	{
		SettingsPopup.IsOpen = false;
		PageInfo page = Pages.FirstOrDefault((PageInfo p) => p.Key == key) ?? Pages[0];
		_lastInHub[page.Hub] = page.Key;
		bool hubChanged = _currentKey.Length == 0 || PageHub(_currentKey) != page.Hub;
		_currentKey = page.Key;
		_syncingNav = true;
		try
		{
			foreach (RadioButton rb in TopHubs.Children.OfType<RadioButton>())
			{
				rb.IsChecked = (rb.Tag as string) == page.Hub;
			}
			foreach (RadioButton rb in RailHubs.Children.OfType<RadioButton>())
			{
				rb.IsChecked = (rb.CommandParameter as string) == page.Hub;
			}
			if (hubChanged || SubTabs.Children.Count == 0)
			{
				BuildSubTabs(page.Hub);
			}
			foreach (RadioButton rb in SubTabs.Children.OfType<RadioButton>())
			{
				rb.IsChecked = (rb.CommandParameter as string) == page.Key;
			}
		}
		finally
		{
			_syncingNav = false;
		}
		ApplySubBarVisibility();
		Show(page.Key);
	}

	private static string PageHub(string key)
	{
		return Pages.FirstOrDefault((PageInfo p) => p.Key == key)?.Hub ?? "home";
	}

	private void BuildSubTabs(string hub)
	{
		SubTabs.Children.Clear();
		HubTitle.Text = Hubs.First((HubInfo h) => h.Key == hub).Title;
		foreach (PageInfo p in Pages.Where((PageInfo p) => p.Hub == hub))
		{
			var rb = new RadioButton { Content = p.Title, Tag = p.Icon, CommandParameter = p.Key, Style = (Style)FindResource("SubTab") };
			rb.Checked += SubTab_Checked;
			SubTabs.Children.Add(rb);
		}
	}

	private void ApplySubBarVisibility()
	{
		// La Home non ha schede; nel tema Grafite la barra mostra comunque il titolo e la ricerca.
		bool home = PageHub(_currentKey) == "home";
		SubBar.Visibility = home && UseTopBar ? Visibility.Collapsed : Visibility.Visible;
		SubTabs.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
	}

	// ---------- Tema ----------

	/// <summary>
	/// Disposizione del menu. Entrambi i temi usano la barra di icone a sinistra con le schede in alto;
	/// la barra con le sezioni in alto resta disponibile cambiando <see cref="UseTopBar"/>.
	/// </summary>
	private static bool UseTopBar => false;

	private void ApplyThemeLayout()
	{
		bool topBar = UseTopBar;
		TopBar.Visibility = topBar ? Visibility.Visible : Visibility.Collapsed;
		Rail.Visibility = topBar ? Visibility.Collapsed : Visibility.Visible;
		HubTitle.Visibility = topBar ? Visibility.Collapsed : Visibility.Visible;
		SubSearch.Visibility = topBar ? Visibility.Collapsed : Visibility.Visible;
		ApplySubBarVisibility();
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
	/// Trasparenza (con qualsiasi stile): la finestra diventa trasparente e Windows ci mette dietro lo sfondo
	/// sfocato (acrilico). Se Windows non lo accetta si usa lo sfondo pieno dello stile, così il testo resta leggibile.
	/// </summary>
	private void ApplyBackdrop(IntPtr hwnd)
	{
		System.Windows.Interop.HwndSource? src = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
		if (src?.CompositionTarget == null)
		{
			return;
		}
		// Si parte sempre senza effetti di Windows, poi si attiva quello scelto.
		int noBackdrop = 1;
		Native.DwmSetWindowAttribute(hwnd, 38, ref noBackdrop, 4);
		Native.SetBlurBehind(hwnd, on: false);
		if (ThemeManager.IsTransparent)
		{
			src.CompositionTarget.BackgroundColor = System.Windows.Media.Colors.Transparent;
			Native.MARGINS all = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
			Native.DwmExtendFrameIntoClientArea(hwnd, ref all);
			// Sfocatura semplice: lascia vedere davvero cosa c'è dietro. Se non è disponibile, acrilico (Windows 11 22H2+).
			int acrylic = 3;
			bool ok = Native.SetBlurBehind(hwnd, on: true, blur: ThemeManager.IsBlur) || (Environment.OSVersion.Version.Build >= 22621 && Native.DwmSetWindowAttribute(hwnd, 38, ref acrylic, 4) == 0);
			if (ok)
			{
				SetResourceReference(BackgroundProperty, "WindowBgBrush");
				return;
			}
		}
		Native.MARGINS none = default;
		Native.DwmExtendFrameIntoClientArea(hwnd, ref none);
		src.CompositionTarget.BackgroundColor = ThemeManager.IsLight ? System.Windows.Media.Colors.White : System.Windows.Media.Colors.Black;
		if (ThemeManager.IsTransparent && ThemeManager.OpaqueWindowBackground != null)
		{
			// Trasparenza chiesta ma Windows non applica l'acrilico: sfondo pieno dello stile.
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
		TransparencySlider.Value = Math.Clamp(AppSettings.Current.TransparencyLevel, 10, 100);
		BlurSwitch.IsChecked = ThemeManager.IsBlur;
		BlurSwitch.IsEnabled = ThemeManager.IsTransparent;
		TransparencySlider.IsEnabled = ThemeManager.IsTransparent;
		TransparencyValue.Text = (int)TransparencySlider.Value + "%";
		TransparencyDetail.Text = ThemeManager.TransparencySupported ? "Mostra, sfocato, ciò che c'è dietro la finestra" : "Richiede Windows 11 (22H2 o successivo)";
		_syncingNav = false;
		ThemeAutoDetail.Text = "Ora Windows è " + (ThemeManager.WindowsUsesLight() ? "chiaro → tema Chiaro" : "scuro → tema Grafite");
		SettingsPopup.PlacementTarget = (UIElement)sender;
		if (UseTopBar)
		{
			SettingsPopup.Placement = PlacementMode.Bottom;
			SettingsPopup.HorizontalOffset = -264;
			SettingsPopup.VerticalOffset = 8;
		}
		else
		{
			// Sopra l'ingranaggio, a destra della barra di icone, con il bordo inferiore allineato.
			SettingsPopup.Placement = PlacementMode.Top;
			SettingsPopup.HorizontalOffset = 60;
			SettingsPopup.VerticalOffset = 44;
		}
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
			BlurSwitch.IsEnabled = ThemeManager.IsTransparent;
			TransparencySlider.IsEnabled = ThemeManager.IsTransparent;
		}
	}

	private void Blur_Click(object sender, RoutedEventArgs e)
	{
		if (sender is System.Windows.Controls.Primitives.ToggleButton t)
		{
			ThemeManager.SetTransparencyBlur(t.IsChecked == true);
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
		list.Add(Entry("\uE790", "Trasparenza: attiva o disattiva", "Finestra trasparente con lo sfondo sfocato, con qualsiasi tema", "Tema", "theme:transparency", "trasparente vetro sfocato acrilico mica blur glass"));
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
