using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Pagina «Impostazioni»: aspetto, aggiornamenti di TurboPC, Boost intelligente, icona vicino all'orologio e avvisi.</summary>
public partial class SettingsView : UserControl, IPage
{
	public SettingsView()
	{
		InitializeComponent();
		// Il controllo automatico in sottofondo e i cambi di tema di Windows aggiornano la pagina anche mentre è aperta.
		Action onRelease = () => Dispatcher.InvokeAsync(ShowUpdateState);
		Action onTheme = () => Dispatcher.InvokeAsync(ShowTheme);
		Loaded += (object _, RoutedEventArgs _) =>
		{
			if (App.Monitor != null)
			{
				App.Monitor.ReleaseChanged += onRelease;
			}
			ThemeManager.Changed += onTheme;
		};
		Unloaded += (object _, RoutedEventArgs _) =>
		{
			if (App.Monitor != null)
			{
				App.Monitor.ReleaseChanged -= onRelease;
			}
			ThemeManager.Changed -= onTheme;
		};
	}

	/// <summary>Vero mentre la pagina imposta da sola i controlli: in quel momento non va salvato niente.</summary>
	private bool _loading = true;

	public void OnShown()
	{
		_loading = true;
		AppSettings s = AppSettings.Current;
		SmartSwitch.IsChecked = s.SmartBoost;
		TraySwitch.IsChecked = s.KeepInTray;
		AutostartSwitch.IsChecked = s.StartWithWindows;
		AlertTemp.IsChecked = s.AlertTemperature;
		AlertDisk.IsChecked = s.AlertDiskSpace;
		AlertSsd.IsChecked = s.AlertSsdHealth;
		AlertUpd.IsChecked = s.AlertUpdates;
		_loading = false;
		ShowTheme();
		ShowUpdateState();
		if (CheckOnShow)
		{
			CheckOnShow = false;
			_ = CheckUpdatesAsync();
		}
	}

	// ---------- Aspetto ----------

	private void ShowTheme()
	{
		bool was = _loading;
		_loading = true;
		try
		{
			string pref = ThemeManager.Preference;
			ThemeAuto.IsChecked = pref == ThemeManager.Auto;
			ThemeLight.IsChecked = pref == ThemeManager.Light;
			ThemeDark.IsChecked = pref == ThemeManager.Dark;
			ThemeGlass.IsChecked = pref == ThemeManager.Glass;
			ThemeAutoDetail.Text = "Ora Windows è " + (ThemeManager.WindowsUsesLight() ? "chiaro → tema Chiaro" : "scuro → tema Grafite");
			TransparencySwitch.IsChecked = ThemeManager.IsTransparent;
			TransparencySwitch.IsEnabled = ThemeManager.TransparencySupported;
			TransparencySlider.Value = Math.Clamp(AppSettings.Current.TransparencyLevel, 0, 100);
			TransparencySlider.IsEnabled = ThemeManager.IsTransparent;
			TransparencyValue.Text = (int)TransparencySlider.Value + "%";
			TransparencyDetail.Text = ThemeManager.TransparencySupported
				? "Mostra ciò che c'è dietro la finestra, con qualsiasi tema; quanto lo decidi con Intensità."
				: "Richiede Windows 10 (1809) o successivo.";
		}
		finally
		{
			_loading = was;
		}
	}

	private void ThemeOption_Checked(object sender, RoutedEventArgs e)
	{
		if (!_loading && sender is RadioButton { Tag: string pref } && pref != ThemeManager.Preference)
		{
			ThemeManager.SetPreference(pref);
		}
	}

	private void Transparency_Click(object sender, RoutedEventArgs e)
	{
		if (!_loading && sender is ToggleButton t)
		{
			ThemeManager.SetTransparency(t.IsChecked == true);
			TransparencySlider.IsEnabled = ThemeManager.IsTransparent;
		}
	}

	private System.Windows.Threading.DispatcherTimer? _levelTimer;

	/// <summary>Il cursore aggiorna il valore subito e applica la trasparenza poco dopo, per non ridisegnare a ogni passo.</summary>
	private void TransparencySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
	{
		if (TransparencyValue == null || _loading)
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

	// ---------- Aggiornamenti di TurboPC ----------

	/// <summary>Impostato da Ctrl+K o dall'icona vicino all'orologio: alla prossima apertura la pagina controlla subito.</summary>
	public static bool CheckOnShow { get; set; }

	private bool _checking;

	private void ShowUpdateState()
	{
		UpdVersionText.Text = "Versione installata: " + SelfUpdate.Display(SelfUpdate.Current) + ". TurboPC controlla da solo ogni 6 ore quando è aperto; qui puoi controllare subito.";
		UpdateCheck? last = App.Monitor?.LastCheck;
		ReleaseInfo? release = App.Monitor?.Release;
		if (_checking)
		{
			UpdStatusText.Text = "Controllo su GitHub…";
			UpdStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
		}
		else if (last == null)
		{
			UpdStatusText.Text = "Non ancora controllato.";
			UpdStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
		}
		else
		{
			string when = (last.At.Date == DateTime.Today ? "oggi alle " : last.At.ToString("d MMM", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " alle ") + last.At.ToString("HH:mm");
			UpdStatusText.Text = last.Message + "  (controllato " + when + ")";
			UpdStatusText.SetResourceReference(TextBlock.ForegroundProperty, last.Status switch
			{
				UpdateStatus.NewVersion => "AccentBrush",
				UpdateStatus.Failed => "WarnBrush",
				_ => "OkBrush"
			});
		}
		// La versione nuova trovata prima resta disponibile anche se l'ultimo controllo non è riuscito.
		bool direct = release != null && SelfUpdate.CanInstall && release.ExeUrl.Length > 0;
		UpdGetButton.Visibility = release != null ? Visibility.Visible : Visibility.Collapsed;
		UpdGetButton.Content = release == null ? "" : direct ? "Installa la " + SelfUpdate.Display(release.Version) : "Scarica la " + SelfUpdate.Display(release.Version);
		UpdHintText.Visibility = release != null && !direct ? Visibility.Visible : Visibility.Collapsed;
		UpdHintText.Text = "Si apre la pagina di GitHub: scarica TurboPC.exe, chiudi questo TurboPC (anche dall'icona vicino all'orologio) e sostituisci il vecchio file con quello nuovo. Le impostazioni restano.";
		UpdCheckButton.IsEnabled = !_checking && App.Monitor != null;
		// Con una versione nuova il pulsante principale è «Scarica»; «Cerca» diventa secondario.
		UpdCheckButton.Style = (Style)FindResource(release != null ? "Ghost" : "Primary");
	}

	private void CheckUpdates_Click(object sender, RoutedEventArgs e)
	{
		_ = CheckUpdatesAsync();
	}

	private async System.Threading.Tasks.Task CheckUpdatesAsync()
	{
		if (_checking || App.Monitor == null)
		{
			return;
		}
		_checking = true;
		ShowUpdateState();
		try
		{
			await App.Monitor.CheckReleaseDetailedAsync();
		}
		finally
		{
			_checking = false;
			ShowUpdateState();
		}
	}

	private async void GetUpdate_Click(object sender, RoutedEventArgs e)
	{
		ReleaseInfo? release = App.Monitor?.Release;
		if (release != null && Window.GetWindow(this) is MainWindow main)
		{
			await main.InstallUpdateAsync(release);
		}
	}

	private void AllReleases_Click(object sender, RoutedEventArgs e)
	{
		Cmd.Open(SelfUpdate.ReleasesPage);
	}

	// ---------- Boost intelligente, icona e avvisi ----------

	private void Background_Click(object sender, RoutedEventArgs e)
	{
		if (_loading)
		{
			return;
		}
		AppSettings s = AppSettings.Current;
		s.KeepInTray = TraySwitch.IsChecked == true;
		s.AlertTemperature = AlertTemp.IsChecked == true;
		s.AlertDiskSpace = AlertDisk.IsChecked == true;
		s.AlertSsdHealth = AlertSsd.IsChecked == true;
		s.AlertUpdates = AlertUpd.IsChecked == true;
		s.Save();
	}

	private async void Autostart_Click(object sender, RoutedEventArgs e)
	{
		bool on = AutostartSwitch.IsChecked == true;
		if (_loading || on == AppSettings.Current.StartWithWindows)
		{
			return;
		}
		AutostartSwitch.IsEnabled = false;
		string? error = await System.Threading.Tasks.Task.Run(() => on ? Autostart.Enable() : Autostart.Disable());
		AutostartSwitch.IsEnabled = true;
		if (error != null)
		{
			_loading = true;
			AutostartSwitch.IsChecked = !on;
			_loading = false;
			MessageBox.Show(Window.GetWindow(this), "Non è stato possibile " + (on ? "attivare" : "disattivare") + " l'avvio con Windows: " + error + ".", "TurboPC", MessageBoxButton.OK, MessageBoxImage.Exclamation);
			return;
		}
		AppSettings.Current.StartWithWindows = on;
		AppSettings.Current.Save();
		History.Add("Impostazioni", on ? "Avvio con Windows attivato (vicino all'orologio)" : "Avvio con Windows disattivato");
	}

	private void Smart_Click(object sender, RoutedEventArgs e)
	{
		bool on = SmartSwitch.IsChecked == true;
		if (_loading || on == AppSettings.Current.SmartBoost)
		{
			return;
		}
		AppSettings.Current.SmartBoost = on;
		AppSettings.Current.Save();
		History.Add("Impostazioni", on ? "Boost intelligente attivato" : "Boost intelligente disattivato");
	}

	private void OpenHistory_Click(object sender, RoutedEventArgs e)
	{
		(Window.GetWindow(this) as MainWindow)?.Navigate("history");
	}
}
