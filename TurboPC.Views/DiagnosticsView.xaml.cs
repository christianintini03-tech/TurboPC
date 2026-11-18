using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class DiagnosticsView : UserControl, IPage
{
	private const string PageTitle = "Diagnosi problemi";

	private bool _analyzed;

	private bool _scanning;

	private bool _running;

	private bool _ready;

	public DiagnosticsView()
	{
		InitializeComponent();
		_ready = true;
	}

	public void OnShown()
	{
		if (!_analyzed)
		{
			_ = AnalyzeAsync();
		}
	}

	private void Analyze_Click(object sender, RoutedEventArgs e)
	{
		_ = AnalyzeAsync();
	}

	private void Days_Changed(object sender, RoutedEventArgs e)
	{
		if (_ready && _analyzed)
		{
			_ = AnalyzeAsync();
		}
	}

	private async Task AnalyzeAsync()
	{
		if (_scanning)
		{
			return;
		}
		_scanning = true;
		_analyzed = true;
		AnalyzeBtn.IsEnabled = false;
		StatusText.Text = "Lettura del registro eventi…";
		int days = (Days7.IsChecked == true) ? 7 : 30;
		try
		{
			DiagReport r = await Task.Run(() => EventDiagnostics.Analyze(days, CancellationToken.None, (string msg) => Dispatcher.InvokeAsync(() => StatusText.Text = msg)));
			FindingsList.ItemsSource = r.Findings;
			SummaryCard.Visibility = Visibility.Visible;
			VerdictText.Text = r.Verdict;
			if (r.Grave > 0)
			{
				VerdictIcon.Text = "";
				VerdictIcon.Foreground = Palette.Danger;
			}
			else if (r.Warn > 0)
			{
				VerdictIcon.Text = "";
				VerdictIcon.Foreground = Palette.Warn;
			}
			else
			{
				VerdictIcon.Text = "";
				VerdictIcon.Foreground = Palette.Ok;
			}
			VerdictSub.Text = $"Ultimi {days} giorni: " + ((r.Grave == 1) ? "1 problema grave" : $"{r.Grave} problemi gravi") + $", {r.Warn} da controllare" + ((r.Harmless > 0) ? $", {r.Harmless:N0} errori innocui che puoi ignorare." : ".") + " I problemi sono ordinati dal più importante.";
			StatusText.Text = $"Letti {r.Scanned:N0} eventi del registro di Windows.";
			History.Add(PageTitle, $"Analisi del registro eventi ({days} giorni): {r.Grave} gravi, {r.Warn} da controllare");
		}
		catch (Exception ex)
		{
			StatusText.Text = "Analisi non riuscita: " + ex.Message;
		}
		_scanning = false;
		AnalyzeBtn.IsEnabled = true;
		UpdateRestoreButton();
	}

	private void UpdateRestoreButton()
	{
		int n = EventDiagnostics.DismissedCount;
		RestoreBtn.Content = (n == 1) ? "Ripristina 1 problema eliminato" : $"Ripristina {n} problemi eliminati";
		RestoreBtn.Visibility = (n > 0) ? Visibility.Visible : Visibility.Collapsed;
	}

	private async void Dismiss_Click(object sender, RoutedEventArgs e)
	{
		if (_scanning || !(sender is Button { DataContext: DiagFinding f }))
		{
			return;
		}
		EventDiagnostics.Dismiss(f);
		History.Add(PageTitle, "Eliminato dall'elenco: " + f.Title);
		await AnalyzeAsync();
		StatusText.Text = "«" + f.Title + "» eliminato. Ricomparirà solo se il problema si ripresenta.";
	}

	private async void Restore_Click(object sender, RoutedEventArgs e)
	{
		if (_scanning)
		{
			return;
		}
		EventDiagnostics.RestoreDismissed();
		await AnalyzeAsync();
		StatusText.Text = "Problemi eliminati rimessi nell'elenco.";
	}

	private async void ClearLog_Click(object sender, RoutedEventArgs e)
	{
		if (_scanning || _running)
		{
			return;
		}
		if (MessageBox.Show("Svuotare completamente il registro eventi di Windows (Sistema e Applicazioni)?\n\nTutti gli errori registrati finora verranno cancellati e la diagnosi ripartirà da zero: da domani vedrai solo i problemi nuovi.\n\nPrima di svuotarlo TurboPC ne salva una copia di sicurezza in %APPDATA%\\TurboPC\\registro-eventi-backup (si apre con il Visualizzatore eventi).\n\nAttenzione: i problemi non spariscono davvero; se una causa non è risolta, gli errori torneranno.\n\nContinuare?", "Svuota il registro eventi", MessageBoxButton.YesNo, MessageBoxImage.Exclamation) != MessageBoxResult.Yes)
		{
			return;
		}
		_running = true;
		ClearLogBtn.IsEnabled = false;
		OutputBox.Clear();
		OutputTitle.Text = "Svuotamento del registro eventi — in corso…";
		OutputPanel.Visibility = Visibility.Visible;
		try
		{
			bool ok = await EventDiagnostics.ClearLogsAsync(Log);
			OutputTitle.Text = "Svuotamento del registro eventi — " + (ok ? "terminato" : "non riuscito");
			History.Add(PageTitle, ok ? "Registro eventi svuotato (copia di sicurezza salvata)" : "Svuotamento del registro eventi non riuscito");
		}
		catch (Exception ex)
		{
			Log("Errore: " + ex.Message);
			OutputTitle.Text = "Svuotamento del registro eventi — non riuscito";
		}
		finally
		{
			_running = false;
			ClearLogBtn.IsEnabled = true;
		}
		await AnalyzeAsync();
	}

	private void Log(string line)
	{
		Dispatcher.InvokeAsync(() =>
		{
			OutputBox.AppendText(line + Environment.NewLine);
			OutputBox.ScrollToEnd();
		});
	}

	private async void Fix_Click(object sender, RoutedEventArgs e)
	{
		if (!(sender is Button { DataContext: ActionItem action } button))
		{
			return;
		}
		if (_running && !action.IsQuick)
		{
			MessageBox.Show("C'è già un'operazione in corso: attendi che finisca.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Asterisk);
			return;
		}
		if (action.Confirm != null && MessageBox.Show(action.Confirm, action.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		if (action.IsQuick)
		{
			try
			{
				await action.Run(Log);
			}
			catch (Exception ex)
			{
				MessageBox.Show(ex.Message, action.Title, MessageBoxButton.OK, MessageBoxImage.Asterisk);
			}
			return;
		}
		_running = true;
		button.IsEnabled = false;
		OutputBox.Clear();
		OutputTitle.Text = action.Title + " — in corso…";
		OutputPanel.Visibility = Visibility.Visible;
		try
		{
			await action.Run(Log);
			OutputTitle.Text = action.Title + " — terminato";
			History.Add(PageTitle, "Eseguito: " + action.Title);
		}
		catch (Exception ex)
		{
			Log("Errore: " + ex.Message);
			OutputTitle.Text = action.Title + " — non riuscito";
		}
		finally
		{
			_running = false;
			button.IsEnabled = true;
		}
	}

	private void CloseOutput_Click(object sender, RoutedEventArgs e)
	{
		if (!_running)
		{
			OutputPanel.Visibility = Visibility.Collapsed;
		}
	}
}
