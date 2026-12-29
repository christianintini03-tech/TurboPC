using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Una riga dell'elenco consumi.</summary>
public sealed record UsageRowItem(string Title, string Detail, string Cpu, string Io);

/// <summary>Riquadro «Cosa rallenta il PC» della scheda «Programmi aperti»: misura in sola lettura dei consumi di CPU e disco.</summary>
public partial class UsagePanel : UserControl
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private CancellationTokenSource? _cts;

	/// <summary>L'ultima misura resta visibile tornando sulla scheda.</summary>
	private static PerfReport? _last;

	public UsagePanel()
	{
		InitializeComponent();
	}

	public void ShowLast()
	{
		if (_last != null && Results.Visibility != Visibility.Visible)
		{
			Show(_last);
		}
	}

	private TimeSpan ChosenDuration => TimeSpan.FromSeconds(Dur15.IsChecked == true ? 15 : Dur60.IsChecked == true ? 60 : 30);

	private async void Start_Click(object sender, RoutedEventArgs e)
	{
		if (_cts != null)
		{
			return;
		}
		_cts = new CancellationTokenSource();
		StartButton.IsEnabled = false;
		StartButton.Content = "Misuro…";
		StopButton.Visibility = Visibility.Visible;
		Progress.Value = 0;
		Progress.Visibility = Visibility.Visible;
		try
		{
			var progress = new Progress<double>((double p) => Progress.Value = p);
			PerfReport report = await PerfSampler.MeasureAsync(ChosenDuration, progress, _cts.Token);
			_last = report;
			PerfSampler.Last = report;
			Show(report);
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			MessageBox.Show(Window.GetWindow(this), "Misura non riuscita: " + ex.Message, "Cosa rallenta il PC", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
		finally
		{
			_cts.Dispose();
			_cts = null;
			StartButton.IsEnabled = true;
			StartButton.Content = "Avvia misura";
			StopButton.Visibility = Visibility.Collapsed;
			Progress.Visibility = Visibility.Collapsed;
		}
	}

	private void Stop_Click(object sender, RoutedEventArgs e)
	{
		_cts?.Cancel();
	}

	private static string Pct(double v) => v.ToString("0.0", It) + "%";

	private static string Rate(double bytesPerSecond) => bytesPerSecond < 1024 ? "—" : Fmt.Bytes((long)bytesPerSecond) + "/s";

	private void Show(PerfReport r)
	{
		Results.Visibility = Visibility.Visible;
		MeasureTitle.Text = "Misura delle " + r.Start.ToString("HH:mm:ss", It) + " del " + r.Start.ToString("d MMMM", It) + ", durata " + Math.Round(r.Duration.TotalSeconds) + " secondi";
		string totals = "Processore usato da tutto il PC: " + (r.TotalCpuPercent.HasValue ? Pct(r.TotalCpuPercent.Value) : "non leggibile")
			+ " (" + r.LogicalCpus + " processori logici). Attribuito ai programmi leggibili: " + Pct(r.MeasuredCpuPercent) + ".";
		totals += r.Disk != null
			? " Disco attivo il " + Pct(r.Disk.BusyPercent) + " del tempo, " + Rate(r.Disk.BytesPerSecond) + " in media."
			: " Attività del disco: non disponibile.";
		MeasureTotals.Text = totals;
		VerdictText.Text = r.Verdict;
		VerdictBox.SetResourceReference(Border.BackgroundProperty, r.CanAttribute ? "AccentSoftBrush" : "BadgeBgBrush");
		NotesList.ItemsSource = r.Notes;

		AppList.ItemsSource = r.Apps.Take(12).Select(Row).ToList();
		IoList.ItemsSource = r.Apps.Where((AppUsage a) => a.IoBytesPerSecond >= 1024).OrderByDescending((AppUsage a) => a.IoBytesPerSecond).Take(6).Select(Row).ToList();

		List<UsageRowItem> startup = r.Startup.Select((StartupUsage s) => new UsageRowItem(
			s.Name,
			(s.Enabled ? "Attivo all'avvio" : "Disattivato all'avvio") + "  •  " + (s.Measured ? "aperto durante la misura" : s.ExeName == null ? "non abbinabile a un programma (collegamento o comando)" : "non aperto durante la misura"),
			s.CpuPercent.HasValue ? Pct(s.CpuPercent.Value) : "—",
			s.IoBytesPerSecond.HasValue ? Rate(s.IoBytesPerSecond.Value) : "—")).ToList();
		StartupList.ItemsSource = startup;
		StartupEmpty.Visibility = startup.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	private static UsageRowItem Row(AppUsage a)
	{
		string detail = (a.Processes == 1 ? "1 processo" : a.Processes + " processi") + (a.IsStartup ? "  •  si avvia con Windows" : "");
		return new UsageRowItem(a.Name, detail, Pct(a.CpuPercent), Rate(a.IoBytesPerSecond));
	}
}
