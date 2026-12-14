using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TurboPC.Core;

namespace TurboPC.Views;

public sealed record MetricRow(string Name, string Before, string After, string Change, Brush ChangeBrush);

public sealed record SavedRow(string Title, string Detail);

/// <summary>Pagina «Confronto FPS»: importa due acquisizioni e le confronta.</summary>
public partial class FpsCompareView : UserControl, IPage
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private readonly ComparisonStore _store = new ComparisonStore();

	public FpsCompareView()
	{
		InitializeComponent();
		BeforePanel.Changed += UpdateButton;
		AfterPanel.Changed += UpdateButton;
	}

	public async void OnShown()
	{
		(string build, string driver) = await Task.Run(() => (SystemFacts.WindowsBuild(), SystemFacts.GpuDriver()));
		BeforePanel.Prefill(build, driver);
		AfterPanel.Prefill(build, driver);
		ShowHistory();
	}

	private void UpdateButton()
	{
		CompareButton.IsEnabled = BeforePanel.Capture != null && AfterPanel.Capture != null;
		if (BeforePanel.Capture != null)
		{
			AfterPanel.CopyFrom(BeforePanel);
		}
	}

	private void OpenPresentMon_Click(object sender, RoutedEventArgs e)
	{
		// Solo la pagina ufficiale; niente download automatici.
		Cmd.Open("https://github.com/GameTechDev/PresentMon/releases");
	}

	private void Compare_Click(object sender, RoutedEventArgs e)
	{
		if (BeforePanel.Capture == null || AfterPanel.Capture == null)
		{
			return;
		}
		BeforePanel.Capture.Info = BeforePanel.ReadInfo();
		AfterPanel.Capture.Info = AfterPanel.ReadInfo();
		CaptureComparison c = CaptureComparison.Compare(BeforePanel.Capture, AfterPanel.Capture);
		ResultCard.Visibility = Visibility.Visible;
		VerdictText.Text = c.Verdict;
		VerdictBox.SetResourceReference(Border.BackgroundProperty, c.Comparable ? "AccentSoftBrush" : "BadgeBgBrush");
		ProblemList.ItemsSource = c.Blocking.Concat(c.Warnings).ToList();
		Brush good = Palette.Ok;
		Brush bad = Palette.Warn;
		Brush neutral = Palette.Sub;
		MetricList.ItemsSource = c.Metrics.Select((MetricDelta m) => new MetricRow(
			m.Name,
			Num(m.Before, m.Unit),
			Num(m.After, m.Unit),
			(m.ChangePercent >= 0 ? "+" : "") + m.ChangePercent.ToString("0.0", It) + "%",
			Math.Abs(m.ChangePercent) < CaptureComparison.NoisePercent ? neutral : m.Improved ? good : bad)).ToList();
		try
		{
			_store.Add(c);
		}
		catch
		{
		}
		ShowHistory();
	}

	private static string Num(double v, string unit) => unit == "" ? v.ToString("0", It) : v.ToString("0.0", It) + " " + unit;

	private void ShowHistory()
	{
		List<SavedRow> rows = _store.Load().Take(10).Select((SavedComparison s) => new SavedRow(
			s.Date.ToString("d MMM yyyy HH:mm", It) + "  •  " + (s.Before.Info.Game.Length > 0 ? s.Before.Info.Game : s.Before.Application) + " " + s.Before.Info.Resolution + " " + s.Before.Info.Preset,
			(s.Comparable ? "" : "Non confrontabile. ") + s.Before.Stats.AverageFps.ToString("0.0", It) + " → " + s.After.Stats.AverageFps.ToString("0.0", It) + " FPS medi, 1% low " + s.Before.Stats.OnePercentLowFps.ToString("0.0", It) + " → " + s.After.Stats.OnePercentLowFps.ToString("0.0", It)
			+ (s.After.Info.Note.Length > 0 ? "  •  " + s.After.Info.Note : ""))).ToList();
		HistoryList.ItemsSource = rows;
		HistoryEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
	}
}
