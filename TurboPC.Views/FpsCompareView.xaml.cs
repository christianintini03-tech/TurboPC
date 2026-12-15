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

/// <summary>Pagina «Confronto FPS»: guida alla registrazione, due file, un risultato chiaro.</summary>
public partial class FpsCompareView : UserControl, IPage
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private readonly ComparisonStore _store = new ComparisonStore();

	private bool _systemRead;

	public FpsCompareView()
	{
		InitializeComponent();
		PmExeRun.Text = PresentMonCommand.Exe;
		BeforePanel.Changed += OnCaptureChanged;
		AfterPanel.Changed += OnCaptureChanged;
		UpdateCommands();
	}

	public async void OnShown()
	{
		List<SavedComparison> saved = _store.Load();
		ShowHistory(saved);
		if (GameExeBox.Text.Length == 0 && saved.Count > 0 && saved[0].Before.Application.Length > 0)
		{
			GameExeBox.Text = saved[0].Before.Application;
		}
		HowToExpander.IsExpanded = saved.Count == 0;
		if (!_systemRead)
		{
			_systemRead = true;
			(string build, string driver, string res) = await Task.Run(() =>
			{
				Display.Info? d = Display.ForWindow(0);
				return (SystemFacts.WindowsBuild(), SystemFacts.GpuDriver(), d == null ? "" : d.Width + "x" + d.Height);
			});
			if (ResolutionBox.Text.Length == 0)
			{
				ResolutionBox.Text = res;
			}
			BuildBeforeBox.Text = BuildAfterBox.Text = build;
			DriverBeforeBox.Text = DriverAfterBox.Text = driver;
			SystemSummary.Text = "Windows e driver video: " + (build.Length > 0 ? "Windows " + build : "Windows non letto") + ", " + (driver.Length > 0 ? driver : "driver non letto") + " (rilevati adesso)";
		}
	}

	// ---------- Guida a PresentMon ----------

	private void GameExe_Changed(object sender, TextChangedEventArgs e)
	{
		UpdateCommands();
	}

	private void UpdateCommands()
	{
		CmdBeforeBox.Text = PresentMonCommand.Build(GameExeBox.Text, "prima.csv");
		CmdAfterBox.Text = PresentMonCommand.Build(GameExeBox.Text, "dopo.csv");
	}

	private void CopyCmd_Click(object sender, RoutedEventArgs e)
	{
		bool before = (sender as Button)?.Tag as string == "before";
		try
		{
			Clipboard.SetText(before ? CmdBeforeBox.Text : CmdAfterBox.Text);
			CopyStatus.Text = "Comando «" + (before ? "prima" : "dopo") + "» copiato: incollalo nel Terminale con Ctrl+V.";
		}
		catch
		{
			CopyStatus.Text = "Non sono riuscito a copiare: seleziona il comando e premi Ctrl+C.";
		}
	}

	private void OpenPresentMon_Click(object sender, RoutedEventArgs e)
	{
		// Solo la pagina ufficiale; niente download automatici.
		Cmd.Open(PresentMonCommand.ReleasesPage);
	}

	// ---------- File e confronto ----------

	private void OnCaptureChanged()
	{
		bool both = BeforePanel.Capture != null && AfterPanel.Capture != null;
		CompareButton.IsEnabled = both;
		CompareHint.Text = both ? "" : BeforePanel.Capture == null && AfterPanel.Capture == null ? "Carica prima i due file." : BeforePanel.Capture == null ? "Manca il file «prima»." : "Manca il file «dopo».";
		FrameCapture? any = BeforePanel.Capture ?? AfterPanel.Capture;
		if (GameBox.Text.Length == 0 && any != null && any.Application.Length > 0)
		{
			GameBox.Text = System.IO.Path.GetFileNameWithoutExtension(any.Application);
		}
	}

	private CaptureInfo Info(bool before) => new CaptureInfo
	{
		Game = GameBox.Text.Trim(),
		Resolution = ResolutionBox.Text.Trim(),
		Preset = (PresetBox.SelectedItem as ComboBoxItem)?.Content as string ?? "",
		WindowsBuild = (before ? BuildBeforeBox : BuildAfterBox).Text.Trim(),
		Driver = (before ? DriverBeforeBox : DriverAfterBox).Text.Trim(),
		Note = before ? "" : NoteBox.Text.Trim()
	};

	private void Compare_Click(object sender, RoutedEventArgs e)
	{
		if (BeforePanel.Capture == null || AfterPanel.Capture == null)
		{
			return;
		}
		BeforePanel.Capture.Info = Info(before: true);
		AfterPanel.Capture.Info = Info(before: false);
		CaptureComparison c = CaptureComparison.Compare(BeforePanel.Capture, AfterPanel.Capture);
		ShowResult(c);
		try
		{
			_store.Add(c);
		}
		catch
		{
		}
		ShowHistory(_store.Load());
		ResultCard.BringIntoView();
	}

	private void ShowResult(CaptureComparison c)
	{
		ResultCard.Visibility = Visibility.Visible;
		(string icon, Brush brush) = c.Outcome switch
		{
			ComparisonOutcome.Better => ("✓", (Brush)Palette.Ok),
			ComparisonOutcome.Worse => ("✗", Palette.Warn),
			ComparisonOutcome.Mixed => ("±", Palette.Warn),
			ComparisonOutcome.Same => ("=", Palette.Sub),
			_ => ("!", Palette.Warn)
		};
		OutcomeIcon.Text = icon;
		OutcomeIcon.Foreground = brush;
		OutcomeTitle.Text = c.Headline;
		OutcomeTitle.Foreground = brush;
		VerdictText.Text = c.Comparable ? Explain(c) : string.Join(" ", c.Blocking) + " Rifai le due registrazioni con gli stessi valori.";

		MetricDelta avg = c.Metrics[0];
		MetricDelta low = c.Metrics[1];
		Tiles.Visibility = c.Comparable ? Visibility.Visible : Visibility.Collapsed;
		AvgValues.Text = avg.Before.ToString("0", It) + "  →  " + avg.After.ToString("0", It);
		LowValues.Text = low.Before.ToString("0", It) + "  →  " + low.After.ToString("0", It);
		SetChange(AvgChange, avg);
		SetChange(LowChange, low);

		List<string> problems = c.Comparable ? c.Warnings : c.Warnings.Where((string w) => !c.Blocking.Contains(w)).ToList();
		ProblemPanel.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		ProblemList.ItemsSource = problems;
		MetricList.ItemsSource = c.Metrics.Select((MetricDelta m) => new MetricRow(m.Name, Num(m.Before, m.Unit), Num(m.After, m.Unit), Pct(m.ChangePercent), Color(m))).ToList();
	}

	/// <summary>La spiegazione in una frase, senza ripetere i numeri già nei riquadri.</summary>
	private static string Explain(CaptureComparison c)
	{
		string s = c.Outcome switch
		{
			ComparisonOutcome.Better => "La modifica ha aiutato.",
			ComparisonOutcome.Worse => "La modifica ha peggiorato le cose: puoi annullarla.",
			ComparisonOutcome.Mixed => "Una misura è migliorata e l'altra è peggiorata: guarda soprattutto l'1% low, è quello che si sente.",
			_ => "Le differenze sono sotto il 3%, cioè dentro la normale variabilità tra due prove: la modifica non ha cambiato niente di misurabile."
		};
		if (c.Warnings.Count > 0)
		{
			s += " Controlla però i punti qui sotto: il risultato è meno sicuro.";
		}
		return s;
	}

	private static void SetChange(TextBlock t, MetricDelta m)
	{
		bool noise = Math.Abs(m.ChangePercent) < CaptureComparison.NoisePercent;
		t.Text = Pct(m.ChangePercent) + (noise ? "  (nessuna differenza reale)" : m.Improved ? "  meglio" : "  peggio");
		t.Foreground = Color(m);
	}

	private static Brush Color(MetricDelta m) => Math.Abs(m.ChangePercent) < CaptureComparison.NoisePercent ? Palette.Sub : m.Improved ? Palette.Ok : Palette.Warn;

	private static string Pct(double v) => (v >= 0 ? "+" : "") + v.ToString("0.0", It) + "%";

	private static string Num(double v, string unit) => unit == "" ? v.ToString("0", It) : v.ToString("0.0", It) + " " + unit;

	private void ShowHistory(List<SavedComparison> saved)
	{
		List<SavedRow> rows = saved.Take(10).Select((SavedComparison s) => new SavedRow(
			s.Date.ToString("d MMM yyyy, HH:mm", It) + "  •  " + (s.Before.Info.Game.Length > 0 ? s.Before.Info.Game : s.Before.Application)
				+ (s.Before.Info.Resolution.Length > 0 ? ", " + s.Before.Info.Resolution : "") + (s.Before.Info.Preset.Length > 0 ? ", " + s.Before.Info.Preset : ""),
			(s.After.Info.Note.Length > 0 ? "Modifica: " + s.After.Info.Note + "  •  " : "")
				+ (s.Comparable ? "" : "Non confrontabili  •  ")
				+ "FPS medi " + s.Before.Stats.AverageFps.ToString("0", It) + " → " + s.After.Stats.AverageFps.ToString("0", It)
				+ ", 1% low " + s.Before.Stats.OnePercentLowFps.ToString("0", It) + " → " + s.After.Stats.OnePercentLowFps.ToString("0", It))).ToList();
		HistoryList.ItemsSource = rows;
		HistoryEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
	}
}
