using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Metà della pagina di confronto: un'acquisizione («prima» o «dopo») e i dati della prova.</summary>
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

	/// <summary>Riempie i campi di Windows e driver con i valori di adesso (solo se vuoti).</summary>
	public void Prefill(string build, string driver)
	{
		if (BuildBox.Text.Length == 0)
		{
			BuildBox.Text = build;
		}
		if (DriverBox.Text.Length == 0)
		{
			DriverBox.Text = driver;
		}
	}

	/// <summary>Copia gioco, risoluzione e preset dall'altra prova, se qui sono vuoti.</summary>
	public void CopyFrom(CapturePanel other)
	{
		if (GameBox.Text.Length == 0)
		{
			GameBox.Text = other.GameBox.Text;
		}
		if (ResolutionBox.Text.Length == 0)
		{
			ResolutionBox.Text = other.ResolutionBox.Text;
		}
		if (PresetBox.Text.Length == 0)
		{
			PresetBox.Text = other.PresetBox.Text;
		}
	}

	public CaptureInfo ReadInfo() => new CaptureInfo
	{
		Game = GameBox.Text.Trim(),
		Resolution = ResolutionBox.Text.Trim(),
		Preset = PresetBox.Text.Trim(),
		WindowsBuild = BuildBox.Text.Trim(),
		Driver = DriverBox.Text.Trim(),
		Note = NoteBox.Text.Trim()
	};

	private void Choose_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new Microsoft.Win32.OpenFileDialog
		{
			Title = "Scegli l'acquisizione «" + Title.ToLowerInvariant() + "» (CSV di PresentMon)",
			Filter = "File CSV (*.csv)|*.csv|Tutti i file (*.*)|*.*"
		};
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		try
		{
			Capture = FrameCaptureReader.Load(dlg.FileName);
			FileText.Text = Capture.SourceFile + "  •  " + Capture.Format + (Capture.Application.Length > 0 ? "  •  " + Capture.Application : "");
			FrameStats s = Capture.Stats;
			StatsText.Text = s.AverageFps.ToString("0.0", It) + " FPS medi, 1% low " + s.OnePercentLowFps.ToString("0.0", It) + "  •  " + s.Frames.ToString("N0", It) + " fotogrammi in " + s.DurationSeconds.ToString("0.0", It) + " s";
			WarningList.ItemsSource = Capture.Warnings;
			if (GameBox.Text.Length == 0 && Capture.Application.Length > 0)
			{
				GameBox.Text = System.IO.Path.GetFileNameWithoutExtension(Capture.Application);
			}
		}
		catch (Exception ex)
		{
			Capture = null;
			FileText.Text = System.IO.Path.GetFileName(dlg.FileName);
			StatsText.Text = "";
			WarningList.ItemsSource = new List<string> { "File non utilizzabile: " + ex.Message };
		}
		Changed?.Invoke();
	}
}
