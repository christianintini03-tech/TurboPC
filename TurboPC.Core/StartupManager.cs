using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace TurboPC.Core;

public static class StartupManager
{
	private const string RunPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const string ApprovedPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\";

	public static List<StartupItem> Load()
	{
		List<StartupItem> list = new List<StartupItem>();
		ReadRun(list, RegistryHive.CurrentUser, RegistryView.Registry64, "Registro · utente", "Run");
		ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry64, "Registro · tutti gli utenti", "Run");
		ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry32, "Registro · tutti gli utenti (32 bit)", "Run32");
		ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, "Cartella Esecuzione automatica · utente");
		ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, "Cartella Esecuzione automatica · tutti gli utenti");
		return list.OrderBy((StartupItem i) => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	private static void ReadRun(List<StartupItem> list, RegistryHive hive, RegistryView view, string source, string approvedKey)
	{
		try
		{
			using RegistryKey registryKey = RegistryKey.OpenBaseKey(hive, view);
			using RegistryKey registryKey2 = registryKey.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run");
			if (registryKey2 == null)
			{
				return;
			}
			string[] valueNames = registryKey2.GetValueNames();
			foreach (string text in valueNames)
			{
				if (!string.IsNullOrEmpty(text))
				{
					StartupItem startupItem = new StartupItem
					{
						Name = text,
						Command = (registryKey2.GetValue(text)?.ToString() ?? ""),
						Source = source,
						ApprovedHive = hive,
						ApprovedKey = approvedKey,
						ApprovedName = text
					};
					startupItem.IsEnabled = ReadEnabled(startupItem);
					list.Add(startupItem);
				}
			}
		}
		catch
		{
		}
	}

	private static void ReadFolder(List<StartupItem> list, string folder, RegistryHive hive, string source)
	{
		try
		{
			if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
			{
				return;
			}
			string[] files = Directory.GetFiles(folder);
			foreach (string text in files)
			{
				string fileName = Path.GetFileName(text);
				if (!fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
				{
					StartupItem startupItem = new StartupItem
					{
						Name = Path.GetFileNameWithoutExtension(text),
						Command = text,
						Source = source,
						ApprovedHive = hive,
						ApprovedKey = "StartupFolder",
						ApprovedName = fileName
					};
					startupItem.IsEnabled = ReadEnabled(startupItem);
					list.Add(startupItem);
				}
			}
		}
		catch
		{
		}
	}

	private static bool ReadEnabled(StartupItem item)
	{
		try
		{
			using RegistryKey registryKey = RegistryKey.OpenBaseKey(item.ApprovedHive, RegistryView.Registry64);
			using RegistryKey registryKey2 = registryKey.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\" + item.ApprovedKey);
			if (registryKey2?.GetValue(item.ApprovedName) is byte[] array && array.Length != 0)
			{
				return (array[0] & 1) == 0;
			}
		}
		catch
		{
		}
		return true;
	}

	public static void SetEnabled(StartupItem item, bool enabled)
	{
		if (!item.CanChange)
		{
			throw new InvalidOperationException(StreamingApps.Reason + ".");
		}
		byte[] array = new byte[12]
		{
			(byte)(enabled ? 2 : 3),
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0
		};
		if (!enabled)
		{
			BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(array, 4);
		}
		using RegistryKey registryKey = RegistryKey.OpenBaseKey(item.ApprovedHive, RegistryView.Registry64);
		using RegistryKey registryKey2 = registryKey.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\" + item.ApprovedKey, writable: true);
		registryKey2.SetValue(item.ApprovedName, array, RegistryValueKind.Binary);
	}
}
