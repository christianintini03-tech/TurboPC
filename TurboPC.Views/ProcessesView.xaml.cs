using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class ProcessesView : UserControl, IPage, IComponentConnector, IStyleConnector
{
	public ProcessesView()
	{
		InitializeComponent();
	}

	public async void OnShown()
	{
		Usage.ShowLast();
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		List<ProcInfo> list = await Task.Run(() => ProcessManager.Load());
		ItemsList.ItemsSource = list;
		SummaryText.Text = $"{list.Count} programmi aperti  •  {Fmt.Bytes(list.Sum((ProcInfo p) => p.Memory))} di RAM in uso";
	}

	private async void Refresh_Click(object sender, RoutedEventArgs e)
	{
		await LoadAsync();
	}

	private async void Kill_Click(object sender, RoutedEventArgs e)
	{
		if (!(sender is Button { DataContext: var dataContext } button))
		{
			return;
		}
		ProcInfo info = dataContext as ProcInfo;
		if (info != null && MessageBox.Show($"Chiudere «{info.DisplayName}» ({info.CountText}, {info.MemoryText})?\n\n" + "Il lavoro non salvato in questo programma andrà perso.", "Termina programma", MessageBoxButton.YesNo, MessageBoxImage.Exclamation) == MessageBoxResult.Yes)
		{
			button.IsEnabled = false;
			if (await Task.Run(() => ProcessManager.Kill(info)) > 0)
			{
				History.Add("Programmi aperti", $"Terminato {info.DisplayName} (liberati circa {info.MemoryText})");
			}
			else
			{
				MessageBox.Show("Non è stato possibile chiudere il programma (potrebbe essere protetto dal sistema).", info.DisplayName, MessageBoxButton.OK, MessageBoxImage.Asterisk);
			}
			await Task.Delay(400);
			await LoadAsync();
		}
	}
}
