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

	public void OnShown()
	{
		SmartSwitch.IsChecked = AppSettings.Current.SmartBoost;
		UpdateEmpty();
	}

	private void UpdateEmpty()
	{
		EmptyText.Visibility = ((History.Entries.Count != 0) ? Visibility.Collapsed : Visibility.Visible);
	}

	private void Smart_Click(object sender, RoutedEventArgs e)
	{
		bool valueOrDefault = SmartSwitch.IsChecked == true;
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
