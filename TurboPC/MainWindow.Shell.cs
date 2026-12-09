using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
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
	private const double SidebarWide = 248;

	private const double SidebarNarrow = 68;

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
		ApplySidebar(AppSettings.Current.SidebarCollapsed, animate: false);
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

	// ---------- Menu laterale richiudibile ----------

	private void Collapse_Click(object sender, RoutedEventArgs e) => ToggleSidebar();

	private void LogoTile_Click(object sender, MouseButtonEventArgs e) => ToggleSidebar();

	private void ToggleSidebar()
	{
		bool collapsed = !AppSettings.Current.SidebarCollapsed;
		AppSettings.Current.SidebarCollapsed = collapsed;
		AppSettings.Current.Save();
		ApplySidebar(collapsed, animate: true);
	}

	private void ApplySidebar(bool collapsed, bool animate)
	{
		SideCol.Width = new GridLength(collapsed ? SidebarNarrow : SidebarWide);
		Visibility hide = collapsed ? Visibility.Collapsed : Visibility.Visible;
		LogoText.Visibility = hide;
		CollapseBtn.Visibility = hide;
		OsText.Visibility = hide;
		SearchBtn.Tag = collapsed ? "collapsed" : null;
		foreach (UIElement child in NavPanel.Children)
		{
			if (child is TextBlock label)
			{
				label.Visibility = hide;
			}
			else if (child is RadioButton rb)
			{
				rb.ToolTip = collapsed ? rb.Content : null;
			}
		}
		if (animate)
		{
			AnimatePageIn();
		}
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

			UpdateStatusGpu();

			if (_statusTick++ % 15 == 0)
			{
				var drive = new DriveInfo(SystemInfo.SystemDrive + Path.DirectorySeparatorChar);
				double freePct = 100.0 * drive.AvailableFreeSpace / Math.Max(1L, drive.TotalSize);
				StDisk.Text = Fmt.Bytes(drive.AvailableFreeSpace) + " liberi";
				StDisk.Foreground = freePct < 10 ? Palette.Danger : (freePct < 20 ? Palette.Warn : (Brush)FindResource("TextBrush"));
			}
		}
		catch
		{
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
		return (Brush)FindResource("TextBrush");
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
		else if (e.Key == Key.Escape && PaletteOverlay.Visibility == Visibility.Visible)
		{
			ClosePalette();
			e.Handled = true;
		}
	}

	private void Search_Click(object sender, RoutedEventArgs e) => OpenPalette();

	private void OpenPalette()
	{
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
		foreach (RadioButton rb in NavPanel.Children.OfType<RadioButton>())
		{
			string key = rb.CommandParameter as string ?? "";
			string title = rb.Content as string ?? key;
			pageTitles[key] = title;
			list.Add(Entry(rb.Tag as string ?? "", title, "Apri la pagina", "Pagina", key, PageKeywords.GetValueOrDefault(key, "")));
		}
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
