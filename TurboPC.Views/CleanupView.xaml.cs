using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class CleanupView : UserControl, IPage, IComponentConnector
{
	private readonly List<CleanCategory> _cats = Cleaner.BuildCategories();

	private bool _busy;

	public CleanupView()
	{
		InitializeComponent();
		CatList.ItemsSource = _cats;
		foreach (CleanCategory cat in _cats)
		{
			cat.PropertyChanged += (object? _, PropertyChangedEventArgs e) =>
			{
				if (e.PropertyName == "IsSelected" || e.PropertyName == "Size")
				{
					UpdateTotal();
				}
			};
		}
	}

	public async void OnShown()
	{
		if (!_busy)
		{
			await ScanAsync();
		}
	}

	private void SetBusy(bool busy)
	{
		_busy = busy;
		ScanBtn.IsEnabled = !busy;
		CleanBtn.IsEnabled = !busy;
	}

	private void UpdateTotal()
	{
		if (_cats.Any((CleanCategory c) => c.Size < 0))
		{
			TotalText.Text = "Analisi in corso…";
			return;
		}
		long bytes = _cats.Where((CleanCategory c) => c.IsSelected).Sum((CleanCategory c) => c.Size);
		long bytes2 = _cats.Sum((CleanCategory c) => c.Size);
		TotalText.Text = "Selezionati " + Fmt.Bytes(bytes) + " da liberare";
		StatusText.Text = "Trovati in totale " + Fmt.Bytes(bytes2) + " di file eliminabili.";
	}

	private async Task ScanAsync()
	{
		SetBusy(busy: true);
		StatusText.Text = "";
		foreach (CleanCategory cat in _cats)
		{
			cat.Size = -1L;
		}
		foreach (CleanCategory c in _cats)
		{
			(long, int) tuple = await Task.Run(() => Cleaner.Scan(c));
			c.Count = tuple.Item2;
			c.Size = tuple.Item1;
		}
		SetBusy(busy: false);
		UpdateTotal();
	}

	private async void Scan_Click(object sender, RoutedEventArgs e)
	{
		if (!_busy)
		{
			await ScanAsync();
		}
	}

	private async void Clean_Click(object sender, RoutedEventArgs e)
	{
		if (_busy)
		{
			return;
		}
		List<CleanCategory> selected = _cats.Where((CleanCategory cleanCategory) => cleanCategory.IsSelected && cleanCategory.Size > 0).ToList();
		if (selected.Count == 0)
		{
			MessageBox.Show("Non c'è nulla da pulire nelle voci selezionate.", "Pulizia", MessageBoxButton.OK, MessageBoxImage.Asterisk);
		}
		else
		{
			if (MessageBox.Show("Verranno eliminati definitivamente circa " + Fmt.Bytes(selected.Sum((CleanCategory cleanCategory) => cleanCategory.Size)) + ":\n\n• " + string.Join("\n• ", selected.Select((CleanCategory cleanCategory) => cleanCategory.Name + " (" + cleanCategory.SizeText + ")")) + "\n\nContinuare?", "Conferma pulizia", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
			{
				return;
			}
			SetBusy(busy: true);
			long freed = 0L;
			foreach (CleanCategory c in selected)
			{
				TotalText.Text = "Pulizia: " + c.Name + "…";
				freed += (await Task.Run(() => Cleaner.Clean(c))).Item1;
			}
			History.Add("Pulizia", $"Liberati {Fmt.Bytes(freed)} ({string.Join(", ", selected.Select((CleanCategory cleanCategory) => cleanCategory.Name))})");
			await ScanAsync();
			StatusText.Text = "Pulizia completata: liberati " + Fmt.Bytes(freed) + ". I file in uso in questo momento sono stati saltati.";
		}
	}
}
