using System;
using System.Diagnostics;
using System.Threading;

namespace TurboPC.Core;

public static class MemoryBooster
{
	public static long Boost()
	{
		long item = SystemInfo.GetMemory().Available;
		int processId = Environment.ProcessId;
		Process[] processes = Process.GetProcesses();
		foreach (Process process in processes)
		{
			try
			{
				if (process.Id > 4 && process.Id != processId)
				{
					Native.EmptyWorkingSet(process.Handle);
				}
			}
			catch
			{
			}
			finally
			{
				process.Dispose();
			}
		}
		Thread.Sleep(600);
		long item2 = SystemInfo.GetMemory().Available;
		return Math.Max(0L, item2 - item);
	}
}
