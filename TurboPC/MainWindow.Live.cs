using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using TurboPC.Core;

namespace TurboPC;

/// <summary>Aggiornamento di TurboPC e consumo di risorse quando la finestra non si vede.</summary>
public partial class MainWindow
{
	// ---------- Aggiornamento di TurboPC ----------

	private ReleaseInfo? _release;

	private bool _updating;

	/// <summary>La ricerca di versioni nuove la fa BackgroundMonitor (anche con la finestra chiusa): qui si mostra solo il pulsante.</summary>
	private void StartUpdateChecks()
	{
		if (App.Monitor != null)
		{
			App.Monitor.ReleaseChanged += OnReleaseChanged;
			Closed += (object? _, EventArgs _) => App.Monitor.ReleaseChanged -= OnReleaseChanged;
			OnReleaseChanged();
		}
	}

	private void OnReleaseChanged()
	{
		ReleaseInfo? release = App.Monitor?.Release;
		_release = release;
		if (_updating)
		{
			return;
		}
		if (release == null)
		{
			UpdateButton.Visibility = Visibility.Collapsed;
			return;
		}
		UpdateButton.Content = "Aggiorna a " + SelfUpdate.Display(release.Version);
		UpdateButton.ToolTip = "È disponibile TurboPC " + SelfUpdate.Display(release.Version) + " (ora hai " + SelfUpdate.Display(SelfUpdate.Current) + ")";
		UpdateButton.Visibility = Visibility.Visible;
	}

	/// <summary>Controllo a mano (da Ctrl+K): dice anche quando non c'è niente di nuovo.</summary>
	private async Task CheckForUpdateAsync(bool manual)
	{
		if (_updating || App.Monitor == null)
		{
			return;
		}
		ReleaseInfo? release = await App.Monitor.CheckReleaseAsync();
		if (release == null)
		{
			if (manual)
			{
				MessageBox.Show(this, "Hai già l'ultima versione di TurboPC (" + SelfUpdate.Display(SelfUpdate.Current) + ").\n\nSe non sei collegato a internet, il controllo non è possibile.", "TurboPC", MessageBoxButton.OK, MessageBoxImage.Information);
			}
			return;
		}
		if (manual)
		{
			await InstallUpdateAsync(release);
		}
	}

	private async void UpdateButton_Click(object sender, RoutedEventArgs e)
	{
		if (_release != null && !_updating)
		{
			await InstallUpdateAsync(_release);
		}
	}

	private async Task InstallUpdateAsync(ReleaseInfo release)
	{
		string notes = release.Notes.Trim();
		if (notes.Length > 700)
		{
			notes = notes.Substring(0, 700).TrimEnd() + "…";
		}
		string question = "È disponibile TurboPC " + SelfUpdate.Display(release.Version) + " (ora hai " + SelfUpdate.Display(SelfUpdate.Current) + ").\n\n" + (notes.Length > 0 ? "Novità:\n" + notes + "\n\n" : "") + (SelfUpdate.CanInstall ? "Scaricarla e installarla ora? TurboPC si riavvierà da solo (" + Math.Round(release.Size / 1048576.0) + " MB)." : SelfUpdate.WhyNoInstall + "\n\nAprire la pagina di download?");
		if (MessageBox.Show(this, question, "Aggiornamento di TurboPC", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		if (!SelfUpdate.CanInstall)
		{
			SelfUpdate.OpenPage(release);
			return;
		}
		_updating = true;
		UpdateButton.IsEnabled = false;
		try
		{
			var progress = new Progress<double>((double p) => UpdateButton.Content = "Scarico… " + (int)(p * 100.0) + "%");
			string file = await SelfUpdate.DownloadAsync(release, progress);
			UpdateButton.Content = "Installo…";
			// La nuova versione deve poter prendere il posto di questa: si libera il «solo un TurboPC alla volta»
			// e si aspetta che confermi di essere partita; se non conferma torna la versione precedente.
			App.Current.ReleaseInstanceForUpdate();
			InstallReport report = await Task.Run(() => SelfUpdate.Install(file));
			if (report.Outcome == InstallOutcome.Confirmed)
			{
				History.Add("TurboPC", "Aggiornato alla versione " + SelfUpdate.Display(release.Version));
				App.Current.ExitApp(keepGameMode: true);
				return;
			}
			App.Current.ReacquireInstance();
			History.Add("TurboPC", "Aggiornamento alla versione " + SelfUpdate.Display(release.Version) + " non installato: " + report.Message);
			throw new InvalidOperationException(report.Message);
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, "Aggiornamento non riuscito: " + ex.Message + "\n\nPuoi scaricare la nuova versione a mano dalla pagina di GitHub.", "TurboPC", MessageBoxButton.OK, MessageBoxImage.Exclamation);
			UpdateButton.Content = "Aggiorna a " + SelfUpdate.Display(release.Version);
			UpdateButton.IsEnabled = true;
		}
		finally
		{
			_updating = false;
		}
	}

	// ---------- Meno risorse quando la finestra non si vede ----------

	[DllImport("psapi.dll")]
	private static extern bool EmptyWorkingSet(nint process);

	private void InitLiveUpdates()
	{
		Activated += (object? _, EventArgs _) => ApplyLiveRate();
		Deactivated += (object? _, EventArgs _) => ApplyLiveRate();
		StateChanged += (object? _, EventArgs _) =>
		{
			ApplyLiveRate();
			if (WindowState == WindowState.Minimized)
			{
				TrimMemory();
			}
		};
		IsVisibleChanged += (object _, DependencyPropertyChangedEventArgs _) =>
		{
			ApplyLiveRate();
			if (!IsVisible)
			{
				TrimMemory();
			}
		};
		Closing += OnClosingToTray;
		GameMode.Changed += OnGameModeChanged;
		Closed += (object? _, EventArgs _) => GameMode.Changed -= OnGameModeChanged;
		OnGameModeChanged();
		LiveUpdates.Changed += OnLiveRateChanged;
		Closed += (object? _, EventArgs _) => LiveUpdates.Changed -= OnLiveRateChanged;
	}

	private void ApplyLiveRate()
	{
		LiveUpdates.Set(paused: WindowState == WindowState.Minimized || !IsVisible, slow: !IsActive);
	}

	private void OnLiveRateChanged()
	{
		_statusTimer.Interval = LiveUpdates.Interval;
		if (LiveUpdates.Paused)
		{
			_statusTimer.Stop();
		}
		else if (!_statusTimer.IsEnabled && IsLoaded)
		{
			UpdateStatus();
			_statusTimer.Start();
		}
	}
	/// <summary>Restituisce a Windows la memoria che non serve finché la finestra non torna visibile.</summary>
	private static void TrimMemory()
	{
		try
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
		}
		catch
		{
		}
	}

	// ---------- Vicino all'orologio ----------

	/// <summary>Chiudendo la finestra TurboPC resta attivo vicino all'orologio (se l'opzione è accesa).</summary>
	private void OnClosingToTray(object? sender, System.ComponentModel.CancelEventArgs e)
	{
		if (App.Exiting)
		{
			return;
		}
		if (!AppSettings.Current.KeepInTray || App.Tray == null)
		{
			// Opzione spenta: chiudere la finestra chiude TurboPC.
			e.Cancel = true;
			App.Current.ExitApp();
			return;
		}
		e.Cancel = true;
		Hide();
		if (!AppSettings.Current.TrayHintShown)
		{
			AppSettings.Current.TrayHintShown = true;
			AppSettings.Current.Save();
			App.Tray.Notify("TurboPC è ancora attivo", "Lo trovi qui, vicino all'orologio: controlla temperature e spazio e ti avvisa se serve. Per chiuderlo del tutto: clic destro sull'icona e «Esci da TurboPC».");
		}
	}

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint hwnd);

	/// <summary>Mostra la finestra in primo piano ed eventualmente apre una pagina.</summary>
	public void Reveal(string? page)
	{
		if (!IsVisible)
		{
			Show();
		}
		if (WindowState == WindowState.Minimized)
		{
			WindowState = WindowState.Normal;
		}
		Activate();
		try
		{
			SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle);
		}
		catch
		{
		}
		if (!string.IsNullOrEmpty(page))
		{
			Navigate(page);
		}
	}
	// ---------- Modalità gioco ----------

	private void OnGameModeChanged()
	{
		Dispatcher.InvokeAsync(() =>
		{
			StGame.Visibility = GameMode.IsActive ? Visibility.Visible : Visibility.Collapsed;
			StGameText.Text = GameMode.RestorePending ? "Ripristino incompleto" : "Modalità gioco";
			StGame.ToolTip = GameMode.RestorePending ? "La modalità gioco non ha rimesso tutto com'era: clicca per riprovare" : "Modalità gioco attiva: clicca per aprire la pagina";
		});
	}

	private void StGame_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
	{
		Navigate("game");
	}
}
