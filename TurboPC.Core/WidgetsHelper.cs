using System;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;

namespace TurboPC.Core;

/// <summary>
/// Completa il tweak "Disattiva Widget / Notizie e interessi".
/// I soli criteri HKLM non bastano: il pulsante resta sulla barra finché Esplora file non si riavvia
/// e i processi dei widget restano aperti. Qui si nasconde il pulsante per l'utente corrente,
/// si chiudono i processi e si riavvia la barra delle applicazioni.
/// </summary>
public static class WidgetsHelper
{
	private const string ExplorerAdv = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";

	private const string Feeds = "Software\\Microsoft\\Windows\\CurrentVersion\\Feeds";

	private static readonly string[] WidgetProcesses = { "Widgets", "WidgetService", "WidgetBoard" };

	public static void Set(bool disable)
	{
		if (SystemInfo.IsWindows11)
		{
			// Pulsante Widget sulla barra (Impostazioni > Personalizzazione > Barra delle applicazioni).
			// Su alcune build Windows protegge questo valore: in quel caso basta il criterio di sistema.
			TrySet(ExplorerAdv, "TaskbarDa", disable ? 0 : 1);
		}
		else
		{
			// Windows 10: 2 = nascosto, 0 = icona e testo.
			TrySet(Feeds, "ShellFeedsTaskbarViewMode", disable ? 2 : 0);
		}
		if (disable)
		{
			KillWidgets();
		}
		RestartExplorer();
	}

	private static void TrySet(string path, string name, int value)
	{
		try
		{
			RegUtil.Set(RegistryHive.CurrentUser, path, name, value, RegistryValueKind.DWord);
		}
		catch
		{
		}
	}

	private static void KillWidgets()
	{
		foreach (string name in WidgetProcesses)
		{
			foreach (Process p in Process.GetProcessesByName(name))
			{
				try
				{
					p.Kill(entireProcessTree: true);
				}
				catch
				{
				}
				finally
				{
					p.Dispose();
				}
			}
		}
	}

	private static void RestartExplorer()
	{
		try
		{
			foreach (Process p in Process.GetProcessesByName("explorer"))
			{
				try
				{
					p.Kill();
				}
				catch
				{
				}
				finally
				{
					p.Dispose();
				}
			}
			// Windows riavvia da solo la shell (AutoRestartShell): aspettiamo fino a 6 secondi
			// e la avviamo noi solo se non è ripartita.
			for (int i = 0; i < 12; i++)
			{
				Thread.Sleep(500);
				if (Process.GetProcessesByName("explorer").Length > 0)
				{
					return;
				}
			}
			Cmd.Open("explorer.exe");
		}
		catch
		{
		}
	}
}
