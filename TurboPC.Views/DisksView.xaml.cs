using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Gestione PC › Salute dei dischi: dati SMART letti dal controller, solo quando si apre la scheda o si preme il pulsante.</summary>
public partial class DisksView : UserControl, IPage
{
	private const string PageTitle = "Salute dei dischi";

	private bool _shown;

	public DisksView()
	{
		InitializeComponent();
	}

	public async void OnShown()
	{
		if (!_shown)
		{
			_shown = true;
			await CheckAsync();
		}
	}

	private async void Health_Click(object sender, RoutedEventArgs e) => await CheckAsync();

	private void Bench_Click(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.Navigate("bench");

	private async Task CheckAsync()
	{
		if (!HealthBtn.IsEnabled)
		{
			return;
		}
		HealthBtn.IsEnabled = false;
		HealthStatus.Text = "Lettura dei dati di salute…";
		try
		{
			List<DiskHealthReport> list = await DiskHealth.CheckAsync();
			HealthList.ItemsSource = list;
			int bad = list.Count((DiskHealthReport d) => d.Level == 2);
			int warn = list.Count((DiskHealthReport d) => d.Level == 1);
			HealthStatus.Text = (list.Count == 0 ? "Nessun disco trovato."
				: bad > 0 ? (bad == 1 ? "Attenzione: 1 disco ha problemi seri." : $"Attenzione: {bad} dischi hanno problemi seri.")
				: warn == list.Count ? "Tutti i dischi funzionano, ma ci sono avvisi da leggere."
				: warn > 0 ? (warn == 1 ? "1 disco da tenere d'occhio, gli altri sono sani." : $"{warn} dischi da tenere d'occhio, gli altri sono sani.")
				: list.Count == 1 ? "Il disco è in buona salute." : $"Tutti i {list.Count} dischi sono in buona salute.") + "  Controllato alle " + DateTime.Now.ToString("HH:mm") + ".";
			History.Add(PageTitle, "Controllo salute dischi: " + string.Join(", ", list.Select((DiskHealthReport d) => d.Name + " " + d.LifeText + " vita, " + d.Verdict.ToLowerInvariant())));
		}
		catch (Exception ex)
		{
			HealthStatus.Text = "Lettura non riuscita: " + ex.Message;
		}
		HealthBtn.IsEnabled = true;
	}
}
