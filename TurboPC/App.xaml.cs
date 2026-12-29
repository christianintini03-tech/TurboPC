using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using TurboPC.Core;

namespace TurboPC;

public partial class App : Application
{
	private const int CmdOpen = 1, CmdBoost = 2, CmdGame = 3, CmdUpdate = 4, CmdExit = 9;

	private Mutex? _instance;

	private bool _ownsInstance;

	private EventWaitHandle? _showSignal;

	private RegisteredWaitHandle? _showWait;

	private MainWindow? _main;

	private bool _boosting;

	private bool _gameBusy;

	/// <summary>Icona vicino all'orologio (sempre presente mentre TurboPC è attivo).</summary>
	public static TrayIcon? Tray { get; private set; }

	public static BackgroundMonitor? Monitor { get; private set; }

	/// <summary>TurboPC si sta chiudendo davvero (non solo nascondendo la finestra).</summary>
	public static bool Exiting { get; private set; }

	public static new App Current => (App)Application.Current;

	[DllImport("user32.dll")]
	private static extern bool AllowSetForegroundWindow(int processId);

	protected override void OnStartup(StartupEventArgs e)
	{
		DispatcherUnhandledException += OnUnhandledException;
		ShutdownMode = ShutdownMode.OnExplicitShutdown;
		bool trayOnly = e.Args.Any((string a) => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
		bool updated = e.Args.Any((string a) => a.Equals("--updated", StringComparison.OrdinalIgnoreCase));
		if (!AcquireInstance(updated))
		{
			Shutdown();
			return;
		}
		if (TestMode.DataDir is string testDir)
		{
			TestMode.Seed(History.RealDataDir, testDir);
		}
		AppSettings.Load();
		ThemeManager.Init();
		History.Load();
		base.OnStartup(e);

		Tray = new TrayIcon(TestMode.Active ? "TurboPC (collaudo)" : "TurboPC");
		Tray.Open += () => ShowMain();
		Tray.NotificationClicked += () => ShowMain(Monitor?.PendingPage);
		Tray.Command += OnTrayCommand;
		Tray.MenuItems = BuildTrayMenu;
		GameMode.Changed += () => Dispatcher.InvokeAsync(UpdateTrayTip);

		Monitor = new BackgroundMonitor(Tray, () => _main?.IsVisible == true);
		Monitor.Start();
		SessionEnding += (object _, SessionEndingCancelEventArgs _) =>
		{
			Exiting = true;
			// Spegnimento o disconnessione: con l'avvio rapido di Windows la riaccensione non sembra un riavvio,
			// quindi la modalità gioco va disattivata adesso (senza riaprire i programmi).
			if (GameMode.IsActive)
			{
				try
				{
					GameMode.DeactivateAsync(reopen: false).Wait(10000);
				}
				catch
				{
				}
			}
		};

		_ = StartBackgroundAsync();
		if (!trayOnly)
		{
			ShowMain();
		}
		else
		{
			// Partito solo come icona: appena finito l'avvio restituisce a Windows la memoria usata per partire.
			var trim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10.0) };
			trim.Tick += (object? _, EventArgs _) =>
			{
				trim.Stop();
				BackgroundMonitor.TrimMemory();
			};
			trim.Start();
		}
		if (updated)
		{
			// Avvio dopo un aggiornamento riuscito: la versione precedente può chiudersi (e la sua copia verrà eliminata).
			SelfUpdate.ConfirmStarted();
		}
	}

	/// <summary>Lavori di avvio che non devono rallentare l'apertura della finestra.</summary>
	private async Task StartBackgroundAsync()
	{
		string? restored = await GameMode.LoadAsync();
		if (restored != null)
		{
			if (GameMode.RestorePending)
			{
				Tray?.Notify("Ripristino incompleto", "Il PC è stato riavviato con la modalità gioco attiva, ma non tutto è tornato com'era (manca: " + GameMode.PendingText + "). Apri Modalità gioco e premi «Riprova ripristino».", warning: true);
			}
			else
			{
				Tray?.Notify("Modalità gioco disattivata", "Il PC è stato riavviato mentre era attiva: TurboPC ha rimesso tutto com'era (" + restored + ").");
			}
		}
		UpdateTrayTip();
		await Task.Run(() =>
		{
			try
			{
				Autostart.Refresh();
			}
			catch
			{
			}
		});
		// Fotografia «dopo un aggiornamento» rimasta in attesa del riavvio: senza niente in attesa non si legge altro.
		await Task.Run(LabService.CompletePendingAsync);
	}

	/// <summary>
	/// Un solo TurboPC alla volta: se è già aperto (magari vicino all'orologio) gli chiede di mostrarsi e questa copia si chiude.
	/// La chiave dipende dal percorso dell'exe, così copie in cartelle diverse non si bloccano a vicenda.
	/// </summary>
	private bool AcquireInstance(bool updated)
	{
		try
		{
			string key = PathKey(Environment.ProcessPath ?? "TurboPC");
			_instance = new Mutex(false, "Local\\TurboPC-" + key);
			_showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\TurboPC-mostra-" + key);
			_ownsInstance = TryTake(0);
			if (!_ownsInstance)
			{
				if (!updated)
				{
					AllowSetForegroundWindow(-1);
					_showSignal.Set();
				}
				// Dopo un aggiornamento la versione vecchia si sta chiudendo: la si aspetta qualche secondo.
				_ownsInstance = TryTake(updated ? 20000 : 4000);
				if (!_ownsInstance)
				{
					return false;
				}
			}
			_showWait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (object? _, bool _) => Dispatcher.InvokeAsync(() => ShowMain()), null, -1, executeOnlyOnce: false);
		}
		catch
		{
			// Se il controllo non è possibile, TurboPC parte comunque.
		}
		return true;
	}

	private bool TryTake(int timeout)
	{
		try
		{
			return _instance!.WaitOne(timeout);
		}
		catch (AbandonedMutexException)
		{
			return true;
		}
	}

	private static string PathKey(string path)
	{
		uint h = 2166136261;
		foreach (char c in path.ToLowerInvariant())
		{
			h = (h ^ c) * 16777619;
		}
		return h.ToString("x8");
	}

	/// <summary>Mostra la finestra (creandola se serve) ed eventualmente apre una pagina.</summary>
	public void ShowMain(string? page = null)
	{
		if (Exiting)
		{
			return;
		}
		if (_main == null)
		{
			_main = new MainWindow();
			MainWindow = _main;
			_main.Closed += (object? _, EventArgs _) => _main = null;
		}
		_main.Reveal(page);
	}

	private IReadOnlyList<TrayMenuItem> BuildTrayMenu()
	{
		return new List<TrayMenuItem>
		{
			new TrayMenuItem(CmdOpen, "Apri TurboPC", Default: true),
			new TrayMenuItem(0, ""),
			new TrayMenuItem(CmdBoost, _boosting ? "Boost in corso…" : "Boost (libera RAM e file temporanei)", Enabled: !_boosting),
			new TrayMenuItem(CmdGame, GameMode.RestorePending ? "Riprova ripristino (modalità gioco)" : "Modalità gioco", Checked: GameMode.IsActive && !GameMode.RestorePending, Enabled: !_gameBusy),
			new TrayMenuItem(CmdUpdate, "Cerca aggiornamenti di TurboPC"),
			new TrayMenuItem(0, ""),
			new TrayMenuItem(CmdExit, "Esci da TurboPC")
		};
	}

	private async void OnTrayCommand(int id)
	{
		switch (id)
		{
		case CmdOpen:
			ShowMain();
			break;
		case CmdBoost:
			await RunBoostAsync();
			break;
		case CmdGame:
			await ToggleGameModeAsync(null);
			break;
		case CmdUpdate:
			TurboPC.Views.SettingsView.CheckOnShow = true;
			ShowMain("settings");
			break;
		case CmdExit:
			ExitApp();
			break;
		}
	}

	private async Task RunBoostAsync()
	{
		if (_boosting)
		{
			return;
		}
		_boosting = true;
		try
		{
			(long ram, long disk) = await BoostService.RunAsync(cleanTemp: true);
			string text = $"liberati {Fmt.Bytes(ram)} di RAM e {Fmt.Bytes(disk)} di file temporanei";
			History.Add("Boost", "Boost dall'icona vicino all'orologio: " + text);
			Tray?.Notify("Boost fatto", char.ToUpper(text[0]) + text.Substring(1) + ".");
		}
		catch (Exception ex)
		{
			Tray?.Notify("Boost non riuscito", ex.Message, warning: true);
		}
		finally
		{
			_boosting = false;
		}
	}

	/// <summary>Attiva o disattiva la modalità gioco (dal menu dell'icona, dalla pagina o da Ctrl+K).</summary>
	public async Task<string?> ToggleGameModeAsync(Window? owner)
	{
		if (_gameBusy)
		{
			return null;
		}
		if (!GameMode.IsActive)
		{
			List<GameCandidate> toClose = await Task.Run(() => GameMode.RunningToClose());
			if (toClose.Count > 0)
			{
				string names = string.Join("\n", toClose.Select((GameCandidate p) => "• " + p.DisplayName));
				string q = "La modalità gioco chiuderà questi programmi:\n\n" + names + "\n\nIl lavoro non salvato in questi programmi va perso. Continuare?";
				MessageBoxResult r = owner != null
					? MessageBox.Show(owner, q, "Modalità gioco", MessageBoxButton.YesNo, MessageBoxImage.Question)
					: MessageBox.Show(q, "Modalità gioco", MessageBoxButton.YesNo, MessageBoxImage.Question);
				if (r != MessageBoxResult.Yes)
				{
					return null;
				}
			}
		}
		_gameBusy = true;
		try
		{
			bool activating = !GameMode.IsActive;
			string text = activating ? await GameMode.ActivateAsync() : await GameMode.DeactivateAsync();
			if (_main?.IsVisible != true && text.Length > 0)
			{
				Tray?.Notify(activating ? "Modalità gioco attiva" : GameMode.RestorePending ? "Ripristino incompleto" : "Modalità gioco disattivata", char.ToUpper(text[0]) + text.Substring(1) + ".", warning: GameMode.RestorePending);
			}
			return text;
		}
		finally
		{
			_gameBusy = false;
		}
	}

	private void UpdateTrayTip()
	{
		if (Tray != null)
		{
			Tray.Tooltip = GameMode.RestorePending ? "TurboPC • ripristino della modalità gioco incompleto" : GameMode.IsActive ? "TurboPC • modalità gioco attiva" : TestMode.Active ? "TurboPC (collaudo)" : "TurboPC";
		}
	}

	/// <summary>Chiude davvero TurboPC. Se la modalità gioco è attiva la disattiva prima (salvo dopo un aggiornamento).</summary>
	public async void ExitApp(bool keepGameMode = false)
	{
		if (Exiting)
		{
			return;
		}
		Exiting = true;
		Monitor?.Stop();
		if (GameMode.IsActive && !keepGameMode)
		{
			try
			{
				await GameMode.DeactivateAsync();
			}
			catch
			{
			}
		}
		Shutdown();
	}

	/// <summary>Durante un aggiornamento: lascia il posto alla nuova versione (va chiamato dal thread della finestra).</summary>
	public void ReleaseInstanceForUpdate()
	{
		if (_ownsInstance)
		{
			try
			{
				_instance?.ReleaseMutex();
			}
			catch
			{
			}
			_ownsInstance = false;
		}
	}

	/// <summary>Aggiornamento non riuscito: questa copia torna a essere l'unico TurboPC aperto.</summary>
	public void ReacquireInstance()
	{
		if (!_ownsInstance && _instance != null)
		{
			_ownsInstance = TryTake(2000);
		}
	}

	protected override void OnExit(ExitEventArgs e)
	{
		Exiting = true;
		Tray?.Dispose();
		Tray = null;
		_showWait?.Unregister(null);
		try
		{
			if (_ownsInstance)
			{
				_instance?.ReleaseMutex();
			}
		}
		catch
		{
		}
		_instance?.Dispose();
		_showSignal?.Dispose();
		base.OnExit(e);
	}

	private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
	{
		e.Handled = true;
		MessageBox.Show("Si è verificato un errore imprevisto:\n\n" + e.Exception.Message, "TurboPC", MessageBoxButton.OK, MessageBoxImage.Exclamation);
	}
}
