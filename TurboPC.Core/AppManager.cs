using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Win32;

namespace TurboPC.Core;

public static class AppManager
{
	private const string UninstallPath = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall";

	public static List<InstalledApp> Load()
	{
		List<InstalledApp> list = new List<InstalledApp>();
		Read(list, RegistryHive.LocalMachine, RegistryView.Registry64);
		Read(list, RegistryHive.LocalMachine, RegistryView.Registry32);
		Read(list, RegistryHive.CurrentUser, RegistryView.Registry64);
		return (from g in list.GroupBy((InstalledApp a) => a.Name + "|" + a.Version, StringComparer.OrdinalIgnoreCase)
			select g.First()).OrderBy((InstalledApp a) => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
	}

	private static void Read(List<InstalledApp> list, RegistryHive hive, RegistryView view)
	{
		try
		{
			using RegistryKey registryKey = RegistryKey.OpenBaseKey(hive, view);
			using RegistryKey registryKey2 = registryKey.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall");
			if (registryKey2 == null)
			{
				return;
			}
			string[] subKeyNames = registryKey2.GetSubKeyNames();
			foreach (string name in subKeyNames)
			{
				try
				{
					using RegistryKey registryKey3 = registryKey2.OpenSubKey(name);
					if (registryKey3 == null)
					{
						continue;
					}
					string text = registryKey3.GetValue("DisplayName")?.ToString()?.Trim() ?? "";
					if (text.Length == 0 || Convert.ToInt32(registryKey3.GetValue("SystemComponent") ?? ((object)0)) == 1 || registryKey3.GetValue("ParentKeyName") != null)
					{
						continue;
					}
					string text2 = registryKey3.GetValue("UninstallString")?.ToString() ?? "";
					if (text2.Length != 0)
					{
						long num = 0L;
						try
						{
							num = Convert.ToInt64(registryKey3.GetValue("EstimatedSize") ?? ((object)0));
						}
						catch
						{
						}
						list.Add(new InstalledApp
						{
							Name = text,
							Version = (registryKey3.GetValue("DisplayVersion")?.ToString() ?? ""),
							Publisher = (registryKey3.GetValue("Publisher")?.ToString() ?? ""),
							SizeBytes = num * 1024,
							UninstallString = text2
						});
					}
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
	}

	public static void Uninstall(InstalledApp app)
	{
		if (!app.CanUninstall)
		{
			throw new InvalidOperationException(StreamingApps.Reason + ".");
		}
		string text = app.UninstallString.Trim();
		if (text.StartsWith("MsiExec", StringComparison.OrdinalIgnoreCase))
		{
			text = text.Replace("/I{", "/X{", StringComparison.OrdinalIgnoreCase);
		}
		Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + text + "\"")
		{
			UseShellExecute = false,
			CreateNoWindow = true
		});
	}
}
