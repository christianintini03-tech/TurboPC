using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace TurboPC.Core;

public static class ProcessManager
{
	private static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"System", "Idle", "Registry", "Memory Compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
		"svchost", "dwm", "explorer", "fontdrvhost", "sihost", "ctfmon", "taskhostw", "RuntimeBroker", "SearchHost", "StartMenuExperienceHost",
		"ShellExperienceHost", "TextInputHost", "conhost", "dllhost", "MsMpEng", "SecurityHealthSystray", "SecurityHealthService", "ApplicationFrameHost", "audiodg", "spoolsv",
		"TurboPC"
	};

	public static List<ProcInfo> Load()
	{
		int sessionId = Process.GetCurrentProcess().SessionId;
		int processId = Environment.ProcessId;
		Dictionary<string, (long, List<int>, string)> dictionary = new Dictionary<string, (long, List<int>, string)>(StringComparer.OrdinalIgnoreCase);
		Process[] processes = Process.GetProcesses();
		foreach (Process process in processes)
		{
			try
			{
				if (process.Id == processId || process.SessionId != sessionId || Protected.Contains(process.ProcessName))
				{
					continue;
				}
				if (!dictionary.TryGetValue(process.ProcessName, out var value))
				{
					string text = "";
					try
					{
						text = process.MainModule?.FileVersionInfo.FileDescription ?? "";
					}
					catch
					{
					}
					value = (0L, new List<int>(), text.Trim());
				}
				value.Item1 += process.WorkingSet64;
				value.Item2.Add(process.Id);
				dictionary[process.ProcessName] = value;
			}
			catch
			{
			}
			finally
			{
				process.Dispose();
			}
		}
		return (from x in dictionary.Select((KeyValuePair<string, (long Mem, List<int> Pids, string Desc)> kv) => new ProcInfo
			{
				Name = kv.Key,
				Description = kv.Value.Desc,
				Count = kv.Value.Pids.Count,
				Memory = kv.Value.Mem,
				Pids = kv.Value.Pids
			})
			orderby x.Memory descending
			select x).ToList();
	}

	public static int Kill(ProcInfo info)
	{
		if (!info.CanClose)
		{
			return 0;
		}
		int num = 0;
		foreach (int pid in info.Pids)
		{
			try
			{
				using Process process = Process.GetProcessById(pid);
				process.Kill();
				num++;
			}
			catch
			{
			}
		}
		return num;
	}
}
