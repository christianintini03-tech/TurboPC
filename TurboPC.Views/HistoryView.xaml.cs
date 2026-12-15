using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Pagina «Cronologia»: l'elenco di quello che TurboPC ha fatto sul PC. Le impostazioni sono nella pagina «Impostazioni».</summary>
public partial class HistoryView : UserControl, IPage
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
		UpdateEmpty();
	}

	private void UpdateEmpty()
	{
		int n = History.Entries.Count;
		EmptyText.Visibility = n != 0 ? Visibility.Collapsed : Visibility.Visible;
		CountText.Text = n == 0 ? "" : n == 1 ? "1 modifica registrata" : n + " modifiche registrate";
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
