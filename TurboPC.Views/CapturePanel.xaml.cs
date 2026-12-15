using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Una delle due registrazioni del confronto («prima» o «dopo»): registrata da TurboPC o scelta da file.</summary>
public partial class CapturePanel : UserControl
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	public FrameCapture? Capture { get; private set; }

	public event Action? Changed;

	public CapturePanel()
	{
		InitializeComponent();
	}

	public string Title
	{
		get => PanelTitle.Text;
		set => PanelTitle.Text = value;
	}

	public string Hint
	{
		get => PanelHint.Text;
		set => PanelHint.Text = value;
	}

	private void Choose_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new Microsoft.Win32.OpenFileDialog
		{
			Title = Title + ": scegli il file CSV registrato",
			Filter = "File CSV (*.csv)|*.csv|Tutti i file (*.*)|*.*"
		};
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		try
		{
			Show(FrameCaptureReader.Load(dlg.FileName));
		}
		catch (Exception ex)
		{
			Capture = null;
			EmptyState.Visibility = Visibility.Visible;
			LoadedState.Visibility = Visibility.Collapsed;
			WarningList.ItemsSource = new List<string> { System.IO.Path.GetFileName(dlg.FileName) + " non si può usare: " + ex.Message };
			Changed?.Invoke();
		}
	}

	/// <summary>Mostra una registrazione (appena fatta da TurboPC o scelta da file).</summary>
	public void Show(FrameCapture capture)
	{
		Capture = capture;
		FrameStats s = capture.Stats;
		FpsText.Text = s.AverageFps.ToString("0", It);
		LowText.Text = "1% low (momenti peggiori): " + s.OnePercentLowFps.ToString("0", It) + " FPS";
		FileText.Text = capture.SourceFile + "  •  " + s.DurationSeconds.ToString("0", It) + " secondi, " + s.Frames.ToString("N0", It) + " fotogrammi"
			+ (capture.Application.Length > 0 ? "  •  " + capture.Application : "");
		WarningList.ItemsSource = capture.Warnings;
		EmptyState.Visibility = Visibility.Collapsed;
		LoadedState.Visibility = Visibility.Visible;
		Changed?.Invoke();
	}
}
