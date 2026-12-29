using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Threading;
using TurboPC.Core;
using TurboPC.Views;

namespace TurboPC;

public partial class MainWindow : Window, IComponentConnector
{
	private readonly Dictionary<string, UserControl> _pages = new Dictionary<string, UserControl>();

	private bool _ready;

	public MainWindow()
	{
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0011: Unknown result type (might be due to invalid IL or missing references)
		//IL_0024: Expected Obj, but got Unknown
		InitializeComponent();
		SourceInitialized += (object? _, EventArgs _) =>
		{
			ApplyTitleBar();
		};
		InitShell();
		_ready = true;
		Navigate("home");
	}

	private void Show(string key)
	{
		if (!_pages.TryGetValue(key, out UserControl value))
		{
			value = Create(key, Navigate);
			_pages[key] = value;
		}
		Host.Content = value;
		AnimatePageIn();
		(value as IPage)?.OnShown();
	}

	/// <summary>Costruisce la scheda, la prima volta che viene aperta. Ogni chiave di SiteMap deve avere la sua.</summary>
	public static UserControl Create(string key, Action<string>? navigate = null)
	{
		switch (key)
		{
		case "home":
		{
			HomeView homeView = new HomeView();
			homeView.NavigateRequested += navigate;
			return homeView;
		}
		case "clean":
			return new CleanupView();
		case "tweaks":
			return new TweaksView();
		case "startup":
			return new StartupView();
		case "processes":
			return new ProcessesView();
		case "apps":
			return new AppsView();
		case "storage":
			return new StorageView();
		case "folder":
			return new FolderView();
		case "diagnosis":
			return new DiagnosticsView();
		case "drivers":
			return new DriversView();
		case "bench":
			return new BenchmarkView();
		case "snapshots":
			return new SnapshotsView();
		case "results":
			return new LabView();
		case "hardware":
			return new HardwareView();
		case "disks":
			return new DisksView();
		case "backup":
			return new BackupView();
		case "stress":
			return new StressView();
		case "slow":
			return new SlowdownView();
		case "fps":
			return new FpsCompareView();
		case "gameprofiles":
			return new GameProfilesView();
		case "game":
			return new GameView();
		case "repair":
			return new ActionsView("Protezione e riparazione", "Controlla la sicurezza del PC e ripara Windows quando qualcosa non funziona. Ogni azione usa gli strumenti ufficiali di Windows.", ActionCatalog.Repair());
		case "network":
			return new ActionsView("Rete", "Diagnostica e ripara la connessione a Internet. Le azioni sono ordinate dalla più leggera alla più drastica.", ActionCatalog.Network());
		case "tools":
			return new ActionsView("Scorciatoie", "Collegamenti agli strumenti di Windows più utili per manutenzione e diagnostica.", ActionCatalog.Tools());
		case "settings":
			return new SettingsView();
		case "history":
			return new HistoryView();
		default:
			throw new ArgumentException("Pagina sconosciuta: " + key, nameof(key));
		}
	}

}
