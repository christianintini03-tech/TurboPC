using System;
using Microsoft.Win32;

namespace TurboPC.Core;

public static class RegUtil
{
	private static RegistryKey Base(RegistryHive hive)
	{
		return RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
	}

	public static object? Get(RegistryHive hive, string path, string name)
	{
		using RegistryKey registryKey = Base(hive);
		using RegistryKey registryKey2 = registryKey.OpenSubKey(path);
		return registryKey2?.GetValue(name);
	}

	public static void Set(RegistryHive hive, string path, string name, object value, RegistryValueKind kind)
	{
		using RegistryKey registryKey = Base(hive);
		using RegistryKey registryKey2 = registryKey.CreateSubKey(path, writable: true);
		registryKey2.SetValue(name, value, kind);
	}

	public static void Delete(RegistryHive hive, string path, string name)
	{
		using RegistryKey registryKey = Base(hive);
		using RegistryKey registryKey2 = registryKey.OpenSubKey(path, writable: true);
		registryKey2?.DeleteValue(name, throwOnMissingValue: false);
	}

	public static bool Matches(object? current, object expected)
	{
		if (current == null)
		{
			return false;
		}
		if (expected is int num)
		{
			try
			{
				return Convert.ToInt32(current) == num;
			}
			catch
			{
				return false;
			}
		}
		return string.Equals(current.ToString(), expected.ToString(), StringComparison.OrdinalIgnoreCase);
	}
}
