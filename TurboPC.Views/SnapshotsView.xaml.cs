using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Scheda «Fotografie del PC»: scatta lo stato di hardware, Windows e driver e mostra cosa è cambiato tra due fotografie.</summary>
public partial class SnapshotsView : UserControl, IPage
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private sealed record SnapItem(MachineSnapshot Snapshot)
	{
		public override string ToString() => Snapshot.Date.ToString("dd/MM/yyyy HH:mm", It) + (Snapshot.Label.Length > 0 ? "  •  " + Snapshot.Label : "");
	}

	private List<MachineSnapshot> _snapshots = new List<MachineSnapshot>();

	private bool _loading;

	public SnapshotsView()
	{
		InitializeComponent();
	}

	public async void OnShown()
	{
		try
		{
			await LabService.CompletePendingAsync();
			await ReloadAsync();
			PendingUpdate? p = await Task.Run(() => LabService.Store.Pending());
			if (p != null)
			{
				SnapStatus.Text = "In attesa della fotografia «dopo» per: " + p.What + ". TurboPC la scatta dopo il riavvio del PC.";
			}
		}
		catch (Exception ex)
		{
			SnapStatus.Text = "Le fotografie non si possono leggere: " + ex.Message;
		}
	}

	private async Task ReloadAsync()
	{
		_snapshots = await Task.Run(() => LabService.Store.Snapshots().OrderByDescending((MachineSnapshot s) => s.Date).ToList());
		ShowSnapshots();
	}

	private async void Snap_Click(object sender, RoutedEventArgs e)
	{
		SnapBtn.IsEnabled = false;
		SnapStatus.Text = "Lettura di hardware, Windows e driver…";
		try
		{
			string label = SnapLabel.Text.Trim();
			int before = _snapshots.Count;
			await LabService.SnapshotAsync(label);
			SnapLabel.Text = "";
			await ReloadAsync();
			SnapStatus.Text = _snapshots.Count > before ? "Fotografia salvata." : "Il PC è uguale all'ultima fotografia: non ne serve un'altra. Per salvarla lo stesso, scrivi un'etichetta.";
		}
		catch (Exception ex)
		{
			SnapStatus.Text = "Fotografia non riuscita: " + ex.Message;
		}
		SnapBtn.IsEnabled = true;
	}

	private void ShowSnapshots()
	{
		_loading = true;
		List<SnapItem> items = _snapshots.Select((MachineSnapshot s) => new SnapItem(s)).ToList();
		SnapGrid.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		SnapFromPanel.Visibility = items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
		SnapFrom.ItemsSource = items;
		SnapTo.ItemsSource = items;
		SnapTo.SelectedItem = items.FirstOrDefault();
		SnapFrom.SelectedItem = items.Skip(1).FirstOrDefault();
		_loading = false;
		ShowSnapshotDiff();
	}

	private void SnapPick_Changed(object sender, SelectionChangedEventArgs e)
	{
		if (!_loading)
		{
			ShowSnapshotDiff();
		}
	}

	private void ShowSnapshotDiff()
	{
		var to = SnapTo.SelectedItem as SnapItem;
		var from = SnapFrom.SelectedItem as SnapItem;
		SnapDetails.Visibility = to == null ? Visibility.Collapsed : Visibility.Visible;
		SnapFacts.ItemsSource = to?.Snapshot.Facts.Select((SnapshotFact f) => new EnvRow(f.Name, f.Value ?? "non letto")).ToList();
		if (to == null || from == null)
		{
			SnapChanges.ItemsSource = to == null ? null : new List<string> { "Con una sola fotografia non c'è ancora niente da confrontare." };
			return;
		}
		List<SnapshotChange> c = SnapshotDiff.Compare(from.Snapshot, to.Snapshot);
		SnapChanges.ItemsSource = c.Count == 0 ? new List<string> { "Nessuna differenza." } : c.Select((SnapshotChange x) => "•  " + x.Group + " – " + x.Text).ToList();
	}
}
