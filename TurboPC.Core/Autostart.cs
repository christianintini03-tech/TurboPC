using System;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace TurboPC.Core;

/// <summary>
/// Avvio di TurboPC insieme a Windows, ridotto vicino all'orologio.
/// TurboPC chiede i permessi di amministratore, quindi la chiave «Run» del registro non basta
/// (Windows salterebbe l'avvio): si usa un'attività pianificata «all'accesso» con i privilegi più elevati.
/// </summary>
public static class Autostart
{
	public const string TaskName = "TurboPC";

	/// <summary>Percorso dell'exe registrato nell'attività, oppure null se l'attività non esiste.</summary>
	public static string? RegisteredPath()
	{
		var (code, output) = Cmd.Run("schtasks.exe", "/Query /TN \"" + TaskName + "\" /XML");
		if (code != 0)
		{
			return null;
		}
		Match m = Regex.Match(output, "<Command>([^<]*)</Command>");
		return m.Success ? m.Groups[1].Value.Trim().Trim('"') : "";
	}

	/// <summary>Crea (o aggiorna) l'attività. Restituisce null se riuscito, altrimenti il motivo.</summary>
	public static string? Enable()
	{
		if (TestMode.Active)
		{
			return "la versione di collaudo non tocca l'avvio con Windows";
		}
		string? exe = Environment.ProcessPath;
		if (string.IsNullOrEmpty(exe))
		{
			return "percorso di TurboPC sconosciuto";
		}
		string user = WindowsIdentity.GetCurrent().Name;
		string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n"
			+ "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
			+ "<RegistrationInfo><Description>Avvia TurboPC vicino all'orologio quando accedi a Windows.</Description></RegistrationInfo>"
			+ "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + SecurityElement.Escape(user) + "</UserId><Delay>PT20S</Delay></LogonTrigger></Triggers>"
			+ "<Principals><Principal id=\"Author\"><UserId>" + SecurityElement.Escape(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
			+ "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>"
			// Deve partire e restare aperto anche a batteria e senza limite di tempo (il predefinito lo chiuderebbe dopo 3 giorni).
			+ "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>"
			+ "<AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>false</StartWhenAvailable><RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>"
			+ "<IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>"
			+ "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle>"
			+ "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority></Settings>"
			+ "<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(exe) + "</Command><Arguments>--tray</Arguments></Exec></Actions>"
			+ "</Task>";
		string file = Path.Combine(Path.GetTempPath(), "TurboPC-avvio.xml");
		try
		{
			File.WriteAllText(file, xml, Encoding.Unicode);
			var (code, output) = Cmd.Run("schtasks.exe", "/Create /TN \"" + TaskName + "\" /XML \"" + file + "\" /F");
			if (code == 0)
			{
				return null;
			}
			return output.Contains("negato", StringComparison.OrdinalIgnoreCase) || output.Contains("denied", StringComparison.OrdinalIgnoreCase)
				? "servono i permessi di amministratore"
				: (output.Trim().Length > 0 ? output.Trim() : "errore " + code);
		}
		catch (Exception ex)
		{
			return ex.Message;
		}
		finally
		{
			try
			{
				File.Delete(file);
			}
			catch
			{
			}
		}
	}

	public static string? Disable()
	{
		if (TestMode.Active)
		{
			return "la versione di collaudo non tocca l'avvio con Windows";
		}
		if (RegisteredPath() == null)
		{
			return null;
		}
		var (code, output) = Cmd.Run("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F");
		return code == 0 ? null : (output.Trim().Length > 0 ? output.Trim() : "errore " + code);
	}

	/// <summary>Se l'avvio automatico è acceso ma TurboPC è stato spostato, aggiorna il percorso nell'attività.</summary>
	public static void Refresh()
	{
		if (TestMode.Active || !AppSettings.Current.StartWithWindows)
		{
			return;
		}
		string? path = RegisteredPath();
		if (path == null || !string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
		{
			Enable();
		}
	}
}
