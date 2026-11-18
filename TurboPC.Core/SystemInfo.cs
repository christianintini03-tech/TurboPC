using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TurboPC.Core;

public static class SystemInfo
{
	private static long _prevIdle;

	private static long _prevTotal;

	public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

	public static string SystemDrive => Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";

	public static string OsName
	{
		get
		{
			try
			{
				using RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion");
				string value = registryKey?.GetValue("DisplayVersion")?.ToString() ?? "";
				string value2 = registryKey?.GetValue("EditionID")?.ToString() ?? "";
				return $"Windows {(IsWindows11 ? "11" : "10")} {value2} {value}".Trim();
			}
			catch
			{
				return "Windows";
			}
		}
	}

	public static string CpuName
	{
		get
		{
			try
			{
				using RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
				return registryKey?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "";
			}
			catch
			{
				return "";
			}
		}
	}

	public static (long Total, long Available, int LoadPercent) GetMemory()
	{
		Native.MEMORYSTATUSEX lpBuffer = new Native.MEMORYSTATUSEX
		{
			dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>()
		};
		if (!Native.GlobalMemoryStatusEx(ref lpBuffer))
		{
			return (Total: 0L, Available: 0L, LoadPercent: 0);
		}
		return (Total: (long)lpBuffer.ullTotalPhys, Available: (long)lpBuffer.ullAvailPhys, LoadPercent: (int)lpBuffer.dwMemoryLoad);
	}

	public static double GetCpuUsage()
	{
		if (!Native.GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
		{
			return 0.0;
		}
		long num = kernelTime + userTime;
		long num2 = idleTime - _prevIdle;
		long num3 = num - _prevTotal;
		bool flag = _prevTotal == 0;
		_prevIdle = idleTime;
		_prevTotal = num;
		if (flag || num3 <= 0)
		{
			return 0.0;
		}
		return Math.Clamp(100.0 * (double)(num3 - num2) / (double)num3, 0.0, 100.0);
	}
}
