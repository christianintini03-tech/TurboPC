using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class HistoryView : UserControl, IPage, IComponentConnector
{
	public HistoryView()
	{
		InitializeComponent();
		ItemsList.ItemsSource = History.Entries;
		History.Entries.CollectionChanged += (object? _, NotifyCollectionChangedEventArgs _) =>
		{
			UpdateEmpty();
		};
	}

	/// <summary>Vero mentre la pagina imposta da sola gli interruttori: in quel momento non va salvato niente.</summary>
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
		UpdateEmpty();
	}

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

	private void UpdateEmpty()
	{
		EmptyText.Visibility = ((History.Entries.Count != 0) ? Visibility.Collapsed : Visibility.Visible);
	}

	private void Smart_Click(object sender, RoutedEventArgs e)
	{
		bool valueOrDefault = SmartSwitch.IsChecked == true;
		if (_loading || valueOrDefault == AppSettings.Current.SmartBoost)
		{
			return;
		}
		AppSettings.Current.SmartBoost = valueOrDefault;
		AppSettings.Current.Save();
		History.Add("Impostazioni", valueOrDefault ? "Boost intelligente attivato" : "Boost intelligente disattivato");
	}

	private void OpenFolder_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			Cmd.Open(History.DataDir);
		}
		catch
		{
		}
	}

	private void Clear_Click(object sender, RoutedEventArgs e)
	{
		if (History.Entries.Count != 0 && MessageBox.Show("Svuotare la cronologia? Le modifiche fatte al PC restano attive: viene cancellato solo l'elenco.", "Cronologia", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
		{
			History.Clear();
		}
	}
}
