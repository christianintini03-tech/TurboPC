using System;
using Microsoft.Win32;

namespace TurboPC.Core;

public static class Svc
{
	public static int? GetStart(string name)
	{
		object obj = RegUtil.Get(RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Services\\" + name, "Start");
		if (obj == null)
		{
			return null;
		}
		try
		{
			return Convert.ToInt32(obj);
		}
		catch
		{
			return null;
		}
	}

	public static void Disable(string name)
	{
		if (GetStart(name).HasValue)
		{
			Cmd.Run("sc.exe", "stop \"" + name + "\"");
			Cmd.Run("sc.exe", "config \"" + name + "\" start= disabled");
		}
	}

	public static void Restore(string name, int defaultStart)
	{
		if (GetStart(name).HasValue)
		{
			Cmd.Run("sc.exe", "config \"" + name + "\" start= " + defaultStart switch
			{
				2 => "auto", 
				4 => "disabled", 
				_ => "demand", 
			});
			if (defaultStart == 2)
			{
				Cmd.Run("sc.exe", "start \"" + name + "\"");
			}
		}
	}
}
