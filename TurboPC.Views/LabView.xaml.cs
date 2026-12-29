using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Una serie nell'elenco della pagina.</summary>
public sealed class SeriesRow
{
	public LabSeries Series { get; init; } = null!;

	public string When => Series.When;

	public string OriginText => Series.OriginText;

	public string MetricsText => Series.MetricsText;

	public string SensorsText => Series.SensorsText;

	public Visibility SensorsVisibility => SensorsText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

	public string ConditionsText => Series.ConditionsText;

	public Visibility EditVisibility => Series.ReadOnly ? Visibility.Collapsed : Visibility.Visible;
}

public sealed record DeltaRow(string Name, string Before, string After, string Change, string Verdict, Brush Brush, FontWeight Weight);

/// <summary>Scheda «Storico e confronto»: tutte le prove (anche delle versioni precedenti), andamento, confronto prima/dopo e importazione.</summary>
public partial class LabView : UserControl, IPage
{
	private const string PageTitle = "Benchmark Lab";

	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private sealed record TestItem(string Id, string Name)
	{
		public override string ToString() => Name;
	}

	private sealed record MetricItem(string Key, string Unit, string Name)
	{
		public override string ToString() => Name;
	}

	private List<LabRun> _runs = new List<LabRun>();

	private List<MachineSnapshot> _snapshots = new List<MachineSnapshot>();

	private bool _loading;

	private LabComparison? _comparison;

	private LabSeries? _editing;

	public LabView()
	{
		InitializeComponent();
		Chart.XFormat = (double x) => DateTime.FromOADate(x).ToString("dd/MM", CultureInfo.CurrentCulture);
		Chart.EmptyText = "Nessuna prova con questa misura";
	}

	public async void OnShown()
	{
		try
		{
			await ReloadAsync();
		}
		catch (Exception ex)
		{
			RunStatus.Text = "I dati del Lab non si possono leggere: " + ex.Message;
		}
	}

	// ---------- Dati ----------

	private async Task ReloadAsync(string? selectTest = null)
	{
		(List<LabRun> runs, List<MachineSnapshot> snaps) = await Task.Run(() =>
		{
			LabStore store = LabService.Store;
			List<LabRun> lab = store.Runs();
			List<LabRun> all = lab.Concat(LabService.FromHistory(new BenchStore().LoadHistory(), lab)).Concat(LabService.FromComparisons(new ComparisonStore().Load(), lab)).ToList();
			return (all, store.Snapshots().OrderByDescending((MachineSnapshot s) => s.Date).ToList());
		});
		_runs = runs;
		_snapshots = snaps;
		string? current = selectTest ?? (TestPick.SelectedItem as TestItem)?.Id;
		_loading = true;
		List<TestItem> tests = _runs.GroupBy((LabRun r) => r.TestId, StringComparer.OrdinalIgnoreCase).OrderByDescending((IGrouping<string, LabRun> g) => g.Max((LabRun r) => r.Date))
			.Select((IGrouping<string, LabRun> g) => new TestItem(g.Key, g.First().TestName + "  (" + g.Count() + (g.Count() == 1 ? " prova)" : " prove)"))).ToList();
		TestPick.ItemsSource = tests;
		TestPick.SelectedItem = tests.FirstOrDefault((TestItem t) => t.Id.Equals(current, StringComparison.OrdinalIgnoreCase)) ?? tests.FirstOrDefault();
		_loading = false;
		ShowTest();
	}

	private void Test_Changed(object sender, SelectionChangedEventArgs e)
	{
		if (!_loading)
		{
			ShowTest();
		}
	}

	private void ShowTest()
	{
		CloseEdit();
		var test = TestPick.SelectedItem as TestItem;
		TestPick.Visibility = test == null ? Visibility.Collapsed : Visibility.Visible;
		EmptyText.Visibility = test == null ? Visibility.Visible : Visibility.Collapsed;
		TestPanel.Visibility = test == null ? Visibility.Collapsed : Visibility.Visible;
		if (test == null)
		{
			return;
		}
		List<LabSeries> series = LabSeries.Group(_runs.Where((LabRun r) => r.TestId.Equals(test.Id, StringComparison.OrdinalIgnoreCase)));
		SeriesList.ItemsSource = series.Take(50).Select((LabSeries s) => new SeriesRow { Series = s }).ToList();
		_loading = true;
		MetricPick.ItemsSource = series.SelectMany((LabSeries s) => s.Last.Metrics).GroupBy((LabMetric m) => (m.Key, m.Unit)).Select((IGrouping<(string Key, string Unit), LabMetric> g) => new MetricItem(g.Key.Key, g.Key.Unit, g.First().Name)).ToList();
		MetricPick.SelectedIndex = 0;
		ComparePanel.Visibility = series.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
		BeforePick.ItemsSource = series;
		AfterPick.ItemsSource = series;
		// Di solito interessa l'ultima serie rispetto a quella precedente.
		AfterPick.SelectedItem = series.Count > 1 ? series[0] : null;
		BeforePick.SelectedItem = series.Count > 1 ? series[1] : null;
		_loading = false;
		ShowChart();
		ShowComparison();
	}

	private void Metric_Changed(object sender, SelectionChangedEventArgs e)
	{
		if (!_loading)
		{
			ShowChart();
		}
	}

	private void ShowChart()
	{
		Chart.Series.Clear();
		bool higherBetter = true;
		if (TestPick.SelectedItem is TestItem test && MetricPick.SelectedItem is MetricItem metric)
		{
			// Nel grafico solo prove misurate e dello stesso metodo: importate e scritte a mano restano nell'elenco.
			List<LabRun> all = _runs.Where((LabRun r) => r.TestId.Equals(test.Id, StringComparison.OrdinalIgnoreCase)).OrderBy((LabRun r) => r.Date).ToList();
			List<LabRun> measured = all.Where((LabRun r) => r.Origin == DataOrigin.Measured).ToList();
			string method = measured.LastOrDefault()?.Method ?? "";
			var s = new ChartSeries { Name = metric.Name, Unit = metric.Unit, Brush = Palette.Accent, Format = "0.##" };
			foreach (LabRun r in measured.Where((LabRun r) => r.Method == method))
			{
				if (r.Metrics.FirstOrDefault((LabMetric m) => m.Key == metric.Key && m.Unit == metric.Unit) is LabMetric m)
				{
					s.Points.Add(new Point(r.Date.ToOADate(), m.Value));
					higherBetter = m.HigherIsBetter;
				}
			}
			Chart.Series.Add(s);
			Chart.Visibility = s.Points.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
			Chart.YFormat = s.Points.Count > 0 && s.Points.Max((Point p) => p.Y) >= 100 ? "N0" : "0.##";
			ChartNote.Text = s.Points.Count == 0 ? "Il grafico mostra solo le prove misurate da TurboPC: qui non ce ne sono." : "Solo prove misurate" + (method.Length > 0 ? " (" + method + ")" : "") + (all.Count > s.Points.Count ? "; " + (all.Count - s.Points.Count == 1 ? "1 esclusa perché importata, scritta a mano o di metodo diverso." : (all.Count - s.Points.Count) + " escluse perché importate, scritte a mano o di metodo diverso.") : ".");
		}
		Chart.Refresh();
		TrendText.Text = Chart.Series.Count == 0 ? "" : BenchText.Trend(Chart.Series[0].Points.Select((Point p) => (DateTime.FromOADate(p.X), p.Y)).ToList(), higherBetter);
	}

	// ---------- Confronto ----------

	private void Compare_Changed(object sender, SelectionChangedEventArgs e)
	{
		if (!_loading)
		{
			ShowComparison();
		}
	}

	private void ShowComparison()
	{
		_comparison = null;
		if (BeforePick.SelectedItem is not LabSeries before || AfterPick.SelectedItem is not LabSeries after)
		{
			ResultPanel.Visibility = Visibility.Collapsed;
			return;
		}
		LabComparison c = _comparison = LabComparison.Compare(before.Runs, after.Runs, _snapshots);
		ResultPanel.Visibility = Visibility.Visible;
		Headline.Text = c.Headline;
		Headline.Foreground = c.Status != Comparability.Comparable ? Palette.Warn
			: c.Metrics.Any((LabDelta m) => m.Verdict == MetricVerdict.Worse) ? (c.Metrics.Any((LabDelta m) => m.Verdict == MetricVerdict.Better) ? Palette.Warn : Palette.Danger)
			: c.Metrics.Any((LabDelta m) => m.Verdict == MetricVerdict.Better) ? Palette.Ok : Palette.Text;
		Reasons.ItemsSource = c.Blocking.Concat(c.Unverified).Concat(c.Warnings).Select((string s) => "•  " + s).ToList();

		string N(double? v) => v is double d ? LabSeries.Number(d) : "n.d.";
		var rows = new List<DeltaRow>();
		if (c.Metrics.Count > 0)
		{
			rows.Add(new DeltaRow("Misura (mediana)", "Prima", "Dopo", "Differenza", "Esito", Palette.Text, FontWeights.SemiBold));
			rows.AddRange(c.Metrics.Select((LabDelta m) => new DeltaRow(m.Name, N(m.Before) + " " + m.Unit, N(m.After) + " " + m.Unit, m.ChangePercent is double p ? p.ToString("+0.0;-0.0;0.0", It) + "%" : "n.d.",
				m.Verdict switch
				{
					MetricVerdict.Better => "meglio",
					MetricVerdict.Worse => "peggio",
					MetricVerdict.Same => "uguale (entro ±" + m.NoisePercent.ToString("0.0", It) + "%)",
					_ => "nessun giudizio"
				},
				m.Verdict switch { MetricVerdict.Better => Palette.Ok, MetricVerdict.Worse => Palette.Danger, _ => Palette.Sub }, FontWeights.Normal)));
		}
		if (c.Sensors.Count > 0)
		{
			rows.Add(new DeltaRow("Sensori (media / massimo)", "Prima", "Dopo", "", "Fonte", Palette.Text, FontWeights.SemiBold));
			rows.AddRange(c.Sensors.Select((SensorDelta s) => new DeltaRow(s.Name, N(s.Before) + " / " + N(s.MaxBefore) + " " + s.Unit, N(s.After) + " / " + N(s.MaxAfter) + " " + s.Unit,
				s.Before is double b && s.After is double a && !s.Note.StartsWith("fonti", StringComparison.Ordinal) ? (a - b).ToString("+0.#;-0.#;0", It) + " " + s.Unit : "", s.Note, Palette.Sub, FontWeights.Normal)));
		}
		DeltaList.ItemsSource = rows;
		bool snaps = c.Unverified.All((string u) => !u.StartsWith("Manca la fotografia", StringComparison.Ordinal));
		ChangesTitle.Visibility = CompareChanges.Visibility = snaps ? Visibility.Visible : Visibility.Collapsed;
		CompareChanges.ItemsSource = c.Changes.Count == 0 ? new List<string> { "Niente, tra le cose che TurboPC controlla." } : c.Changes.Select((SnapshotChange x) => "•  " + x.Text).ToList();
	}

	private void Copy_Click(object sender, RoutedEventArgs e)
	{
		if (_comparison != null && TestPick.SelectedItem is TestItem t)
		{
			CopyText(_comparison.ToText(t.Name), "Riassunto copiato.");
		}
	}

	private void CopyText(string text, string done)
	{
		try
		{
			Clipboard.SetText(text);
			RunStatus.Text = done;
		}
		catch
		{
			RunStatus.Text = "Gli appunti sono occupati da un altro programma: riprova.";
		}
	}

	// ---------- Importazione ----------

	private async void Import_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new OpenFileDialog { Title = "Importa risultati", Multiselect = true, Filter = "Risultati (*.json;*.csv;*.txt)|*.json;*.csv;*.txt|Tutti i file|*.*" };
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		int added = 0;
		int skipped = 0;
		string? last = null;
		var errors = new List<string>();
		foreach (string file in dlg.FileNames)
		{
			try
			{
				(List<LabRun> fresh, int total) = await Task.Run(() =>
				{
					List<LabRun> all = LabImport.Load(file);
					LabStore store = LabService.Store;
					List<LabRun> fresh = LabImport.OnlyNew(all, store.Runs());
					string session = Guid.NewGuid().ToString("N");
					foreach (LabRun r in fresh)
					{
						r.Session = session;
					}
					if (fresh.Count > 0)
					{
						store.Add(fresh.ToArray());
					}
					return (fresh, all.Count);
				});
				added += fresh.Count;
				skipped += total - fresh.Count;
				last = fresh.FirstOrDefault()?.TestId ?? last;
			}
			catch (Exception ex)
			{
				errors.Add(Path.GetFileName(file) + ": " + ex.Message);
			}
		}
		await ReloadAsync(last);
		RunStatus.Text = (added == 1 ? "1 risultato importato" : added + " risultati importati") + (skipped > 0 ? ", " + skipped + " già presenti" : "") + "." + (errors.Count > 0 ? "\n" + string.Join("\n", errors) : "");
		if (added > 0)
		{
			History.Add(PageTitle, "Importati " + added + " risultati di altri programmi");
		}
	}

	private void CsvExample_Click(object sender, RoutedEventArgs e)
	{
		CopyText(LabImport.CsvExample, "Esempio copiato: incollalo in un file di testo, sostituisci le righe e salvalo come .csv.");
	}

	private async void Manual_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			LabRun r = LabImport.Manual(ManTest.Text, ManMethod.Text, ManMetric.Text, ManUnit.Text, ManValue.Text, ManHigher.IsChecked == true, DateTime.Now);
			await Task.Run(() => LabService.Store.Add(r));
			ManValue.Text = "";
			await ReloadAsync(r.TestId);
			RunStatus.Text = "Risultato aggiunto, segnato come scritto a mano.";
		}
		catch (Exception ex)
		{
			RunStatus.Text = ex.Message;
		}
	}

	// ---------- Dettagli ed eliminazione ----------

	private void Edit_Click(object sender, RoutedEventArgs e)
	{
		if (sender is Button { DataContext: SeriesRow row })
		{
			_editing = row.Series;
			EditTitle.Text = row.When;
			EditLabel.Text = row.Series.Last.Label;
			EditResolution.Text = row.Series.Last.Conditions.Resolution ?? "";
			EditPreset.Text = row.Series.Last.Conditions.Preset ?? "";
			EditPanel.Visibility = Visibility.Visible;
			EditPanel.BringIntoView();
			EditLabel.Focus();
		}
	}

	private void CloseEdit()
	{
		_editing = null;
		EditPanel.Visibility = Visibility.Collapsed;
	}

	private void EditClose_Click(object sender, RoutedEventArgs e) => CloseEdit();

	private async void EditSave_Click(object sender, RoutedEventArgs e)
	{
		if (_editing is not LabSeries s)
		{
			return;
		}
		static string? OrNull(string t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim();
		string label = EditLabel.Text.Trim();
		string? resolution = OrNull(EditResolution.Text);
		string? preset = OrNull(EditPreset.Text);
		try
		{
			await Task.Run(() =>
			{
				LabStore store = LabService.Store;
				foreach (LabRun r in s.Runs)
				{
					r.Label = label;
					r.Conditions.Resolution = resolution;
					r.Conditions.Preset = preset;
					store.Update(r);
				}
			});
			await ReloadAsync();
		}
		catch (Exception ex)
		{
			RunStatus.Text = "Non sono riuscito a salvare: " + ex.Message;
		}
	}

	private async void Delete_Click(object sender, RoutedEventArgs e)
	{
		if (sender is not Button { DataContext: SeriesRow row })
		{
			return;
		}
		if (MessageBox.Show(Window.GetWindow(this), "Eliminare questa serie?\n\n" + row.When + "\n" + row.MetricsText + "\n\nNon si può annullare.", PageTitle, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		try
		{
			await Task.Run(() => LabService.Store.DeleteRuns(row.Series.Runs.Select((LabRun r) => r.Id).ToHashSet()));
			await ReloadAsync();
		}
		catch (Exception ex)
		{
			RunStatus.Text = "Non sono riuscito a eliminare: " + ex.Message;
		}
	}
}
