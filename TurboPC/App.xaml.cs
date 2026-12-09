using System.Windows;
using System.Windows.Threading;
using TurboPC.Core;

namespace TurboPC;

public partial class App : Application
{
	protected override void OnStartup(StartupEventArgs e)
	{
		//IL_0008: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Expected Obj, but got Unknown
		DispatcherUnhandledException += OnUnhandledException;
		AppSettings.Load();
		ThemeManager.Init();
		History.Load();
		base.OnStartup(e);
	}

	private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
	{
		e.Handled = true;
		MessageBox.Show("Si è verificato un errore imprevisto:\n\n" + e.Exception.Message, "TurboPC", MessageBoxButton.OK, MessageBoxImage.Exclamation);
	}
}
