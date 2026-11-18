using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class TweaksView : UserControl, IPage, IComponentConnector, IStyleConnector
{
	private const string AllCategories = "Tutte";

	private string _category = "Tutte";

	private static List<Tweak> Available => TweakCatalog.All.Where((Tweak t) => t.IsAvailable).ToList();

	public TweaksView()
	{
		InitializeComponent();
		List<string> list = new List<string>();
		list.Add("Tutte");
		list.AddRange((from t in TweakCatalog.All
			where t.IsAvailable
			select t.Category).Distinct());
		foreach (string name in list)
		{
			RadioButton radioButton = new RadioButton
			{
				Content = name,
				Style = (Style)FindResource("Chip"),
				GroupName = "TweakCategory",
				IsChecked = (name == "Tutte")
			};
			radioButton.Checked += (object _, RoutedEventArgs _) =>
			{
				_category = name;
				ApplyFilter();
			};
			ChipPanel.Children.Add(radioButton);
		}
		ApplyFilter();
	}

	private void ApplyFilter()
	{
		TweakList.ItemsSource = Available.Where((Tweak t) => _category == "Tutte" || t.Category == _category).ToList();
	}

	public async void OnShown()
	{
		await RefreshStatesAsync();
	}

	private async Task RefreshStatesAsync()
	{
		List<Tweak> all = Available;
		List<bool> list = await Task.Run(() => all.Select((Tweak t) => t.Check()).ToList());
		for (int num = 0; num < all.Count; num++)
		{
			all[num].SetState(list[num]);
		}
		UpdateSummary();
	}

	private void UpdateSummary()
	{
		List<Tweak> available = Available;
		SummaryText.Text = $"{Enumerable.Count(available, (Tweak t) => t.IsOn)} attive su {available.Count}";
	}

	private async void Toggle_Click(object sender, RoutedEventArgs e)
	{
		if (!(sender is ToggleButton { DataContext: var dataContext } toggle))
		{
			return;
		}
		Tweak tweak = dataContext as Tweak;
		if (tweak == null)
		{
			return;
		}
		bool turnOn = toggle.IsChecked == true;
		if (turnOn && tweak.Risk != Risk.Sicuro && MessageBox.Show($"«{tweak.Title}» è una modifica di livello {tweak.RiskText}.\n\n" + (tweak.HasNote ? (tweak.Note + "\n\n") : "") + "Puoi annullarla in qualsiasi momento spegnendo l'interruttore.\n\nApplicarla?", "Conferma", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			tweak.SetState(tweak.IsOn);
			return;
		}
		toggle.IsEnabled = false;
		try
		{
			await Task.Run(() =>
			{
				if (turnOn)
				{
					tweak.Apply();
				}
				else
				{
					tweak.Revert();
				}
			});
			History.Add("Ottimizzazioni", (turnOn ? "Attivata: " : "Ripristinata: ") + tweak.Title);
		}
		catch (Exception ex)
		{
			MessageBox.Show("Non è stato possibile applicare la modifica:\n\n" + ex.Message, tweak.Title, MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
		if (tweak.Id.StartsWith("power_"))
		{
			await RefreshStatesAsync();
		}
		else
		{
			bool state = await Task.Run(() => tweak.Check());
			tweak.SetState(state);
		}
		toggle.IsEnabled = true;
		UpdateSummary();
	}

	private async void ApplyRecommended_Click(object sender, RoutedEventArgs e)
	{
		List<Tweak> todo = Available.Where((Tweak t) => t.Recommended && !t.IsOn).ToList();
		if (todo.Count == 0)
		{
			MessageBox.Show("Tutte le ottimizzazioni consigliate sono già attive.", "Ottimizzazioni", MessageBoxButton.OK, MessageBoxImage.Asterisk);
		}
		else
		{
			if (MessageBox.Show($"Verranno applicate {todo.Count} ottimizzazioni sicure e reversibili:\n\n• " + string.Join("\n• ", todo.Select((Tweak t) => t.Title)) + "\n\nContinuare?", "Applica le consigliate", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
			{
				return;
			}
			RecommendedBtn.IsEnabled = false;
			List<string> failed = new List<string>();
			await Task.Run(() =>
			{
				foreach (Tweak item in todo)
				{
					try
					{
						item.Apply();
					}
					catch
					{
						failed.Add(item.Title);
					}
				}
			});
			History.Add("Ottimizzazioni", $"Applicate {todo.Count - failed.Count} ottimizzazioni consigliate");
			await RefreshStatesAsync();
			RecommendedBtn.IsEnabled = true;
			string text = $"Applicate {todo.Count - failed.Count} ottimizzazioni.\n\n" + "Alcune hanno effetto dopo la disconnessione o il riavvio del PC.";
			if (failed.Count > 0)
			{
				text = text + "\n\nNon applicate:\n• " + string.Join("\n• ", failed);
			}
			MessageBox.Show(text, "Ottimizzazioni", MessageBoxButton.OK, MessageBoxImage.Asterisk);
		}
	}

	private async void RestorePoint_Click(object sender, RoutedEventArgs e)
	{
		RestoreBtn.IsEnabled = false;
		RestoreBtn.Content = "Creazione in corso…";
		StringBuilder log = new StringBuilder();
		try
		{
			await ActionCatalog.CreateRestorePointAsync((string line) =>
			{
				lock (log)
				{
					log.AppendLine(line);
				}
			});
			History.Add("Sicurezza", "Creato punto di ripristino");
		}
		catch (Exception ex)
		{
			lock (log)
			{
				log.AppendLine("Errore: " + ex.Message);
			}
		}
		RestoreBtn.Content = "Crea punto di ripristino";
		RestoreBtn.IsEnabled = true;
		MessageBox.Show(log.ToString(), "Punto di ripristino", MessageBoxButton.OK, MessageBoxImage.Asterisk);
	}
}
