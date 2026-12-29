using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Gestione PC › Copie e ripristino: i dati di TurboPC e come tornare indietro in Windows.</summary>
public partial class BackupView : UserControl
{
	private const string PageTitle = "Copie e ripristino";

	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private static string AppVersion => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "";

	public BackupView()
	{
		InitializeComponent();
	}

	private void Go_Click(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.Navigate((string)((Button)sender).Tag);

	private async void Backup_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new SaveFileDialog { Title = "Salva i dati di TurboPC", FileName = "TurboPC dati " + DateTime.Now.ToString("yyyy-MM-dd") + ".zip", Filter = "Archivio zip|*.zip" };
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		try
		{
			AppSettings.Current.Save();
			int n = await Task.Run(() => new DataBackup().Create(dlg.FileName, AppVersion));
			BackupStatus.Text = "Copia salvata: " + n + " file in " + dlg.FileName;
			History.Add(PageTitle, "Copia dei dati di TurboPC salvata in " + dlg.FileName);
		}
		catch (Exception ex)
		{
			BackupStatus.Text = "Copia non riuscita: " + ex.Message;
		}
	}

	private async void Restore_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new OpenFileDialog { Title = "Scegli la copia da ripristinare", Filter = "Archivio zip|*.zip" };
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		try
		{
			var backup = new DataBackup();
			(BackupManifest m, List<RestoreItem> items) = await Task.Run(() => backup.Preview(dlg.FileName));
			List<RestoreItem> changes = items.Where((RestoreItem i) => i.Action != RestoreAction.Same).ToList();
			if (changes.Count == 0)
			{
				BackupStatus.Text = "I dati di adesso sono già uguali a quelli della copia: niente da ripristinare.";
				return;
			}
			string text = "Copia del " + m.Date.ToString("dd/MM/yyyy HH:mm", It) + ", TurboPC " + m.Version + ".\n\n" + string.Join("\n", changes.Select((RestoreItem i) => "•  " + DataBackup.Describe(i.Name) + ": " + (i.Action == RestoreAction.Add ? "adesso manca, viene aggiunto" : "viene sostituito")))
				+ "\n\nI dati di adesso vengono prima salvati da parte. In Windows non cambia niente; «Avvio con Windows» e «Boost intelligente» restano come sono ora.\n\nRipristinare?";
			if (MessageBox.Show(Window.GetWindow(this), text, "Ripristina i dati di TurboPC", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
			{
				return;
			}
			string safety = await Task.Run(() => backup.Restore(dlg.FileName, AppVersion));
			AppSettings.ReloadAfterRestore();
			BackupStatus.Text = "Ripristino fatto. Chiudi e riapri TurboPC per vedere tutto aggiornato. I dati di prima sono in " + safety;
			History.Add(PageTitle, "Dati di TurboPC ripristinati dalla copia del " + m.Date.ToString("dd/MM/yyyy HH:mm", It));
		}
		catch (Exception ex)
		{
			BackupStatus.Text = "Ripristino non fatto: " + ex.Message;
		}
	}
}
