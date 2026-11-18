using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class StartupView : UserControl, IPage, IComponentConnector, IStyleConnector
{
	private List<StartupItem> _items = new List<StartupItem>();

	public StartupView()
	{
		InitializeComponent();
	}

	public async void OnShown()
	{
		_items = await Task.Run(() => StartupManager.Load());
		ItemsList.ItemsSource = _items;
		UpdateSummary();
	}

	private void UpdateSummary()
	{
		int value = Enumerable.Count(_items, (StartupItem i) => i.IsEnabled);
		SummaryText.Text = ((_items.Count == 0) ? "Nessuna app in avvio automatico." : $"{value} app attive su {_items.Count} all'avvio di Windows");
	}

	private void Toggle_Click(object sender, RoutedEventArgs e)
	{
		if (sender is ToggleButton { DataContext: StartupItem dataContext, IsChecked: var isChecked })
		{
			bool valueOrDefault = isChecked == true;
			try
			{
				StartupManager.SetEnabled(dataContext, valueOrDefault);
				dataContext.IsEnabled = valueOrDefault;
				History.Add("Avvio automatico", (valueOrDefault ? "Riattivata: " : "Disattivata: ") + dataContext.Name);
			}
			catch (Exception ex)
			{
				dataContext.IsEnabled = dataContext.IsEnabled;
				MessageBox.Show("Non è stato possibile modificare la voce:\n\n" + ex.Message, dataContext.Name, MessageBoxButton.OK, MessageBoxImage.Exclamation);
			}
			UpdateSummary();
		}
	}
}
