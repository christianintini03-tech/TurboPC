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

	private readonly DispatcherTimer _updateTimer = new DispatcherTimer
	{
		Interval = TimeSpan.FromHours(6.0)
	};

	private ReleaseInfo? _release;

	private bool _updating;

	/// <summary>Primo controllo pochi secondi dopo l'avvio (per non rallentarlo), poi ogni 6 ore.</summary>
	private void StartUpdateChecks()
	{
		var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8.0) };
		first.Tick += (object? _, EventArgs _) =>
		{
			first.Stop();
			SelfUpdate.CleanupOld();
			_ = CheckForUpdateAsync(manual: false);
		};
		first.Start();
		_updateTimer.Tick += (object? _, EventArgs _) => _ = CheckForUpdateAsync(manual: false);
		_updateTimer.Start();
	}

	private async Task CheckForUpdateAsync(bool manual)
	{
		if (_updating)
		{
			return;
		}
		ReleaseInfo? release = await SelfUpdate.CheckAsync();
		_release = release;
		if (release == null)
		{
			UpdateButton.Visibility = Visibility.Collapsed;
			if (manual)
			{
				MessageBox.Show(this, "Hai già l'ultima versione di TurboPC (" + SelfUpdate.Current.ToString(3) + ").\n\nSe non sei collegato a internet, il controllo non è possibile.", "TurboPC", MessageBoxButton.OK, MessageBoxImage.Information);
			}
			return;
		}
		UpdateButton.Content = "Aggiorna a " + release.Version.ToString(3);
		UpdateButton.ToolTip = "È disponibile TurboPC " + release.Version.ToString(3) + " (ora hai " + SelfUpdate.Current.ToString(3) + ")";
		UpdateButton.Visibility = Visibility.Visible;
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
		string question = "È disponibile TurboPC " + release.Version.ToString(3) + " (ora hai " + SelfUpdate.Current.ToString(3) + ").\n\n" + (notes.Length > 0 ? "Novità:\n" + notes + "\n\n" : "") + (SelfUpdate.CanInstall ? "Scaricarla e installarla ora? TurboPC si riavvierà da solo (" + Math.Round(release.Size / 1048576.0) + " MB)." : "Aprire la pagina di download?");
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
			SelfUpdate.InstallAndStart(file);
			History.Add("TurboPC", "Aggiornato alla versione " + release.Version.ToString(3));
			Application.Current.Shutdown();
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, "Aggiornamento non riuscito: " + ex.Message + "\n\nPuoi scaricare la nuova versione a mano dalla pagina di GitHub.", "TurboPC", MessageBoxButton.OK, MessageBoxImage.Exclamation);
			UpdateButton.Content = "Aggiorna a " + release.Version.ToString(3);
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
				// Ridotta a icona: restituisce a Windows la memoria che non serve finché la finestra non torna.
				try
				{
					GC.Collect();
					EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
				}
				catch
				{
				}
			}
		};
		LiveUpdates.Changed += OnLiveRateChanged;
		Closed += (object? _, EventArgs _) => LiveUpdates.Changed -= OnLiveRateChanged;
	}

	private void ApplyLiveRate()
	{
		LiveUpdates.Set(paused: WindowState == WindowState.Minimized, slow: !IsActive);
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
}
