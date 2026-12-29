using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace TurboPC.Core;

/// <summary>
/// Cosa si sa di un gioco su questo PC: scheda video usata, monitor, frequenza e VRR.
/// Tutto in sola lettura. Quello che non si può verificare resta null e viene mostrato come «non verificato».
/// </summary>
public sealed class GameEnvironment
{
	public const string NotVerified = "non verificato";

	public bool GameRunning { get; init; }

	/// <summary>Scheda video che il gioco stava usando (misurata dai contatori di Windows), o null.</summary>
	public string? GpuName { get; init; }

	/// <summary>Vero se la scheda è stata misurata mentre il gioco la usava (non solo dedotta).</summary>
	public bool GpuMeasured { get; init; }

	public bool GpuIsIntegrated { get; init; }

	public bool HasDedicatedGpu { get; init; }

	/// <summary>Preferenza grafica impostata in Windows per questo gioco (Impostazioni > Schermo > Grafica), o null.</summary>
	public string? WindowsGpuPreference { get; init; }

	public string? MonitorName { get; init; }

	public string? Resolution { get; init; }

	/// <summary>Frequenza impostata nel monitor dove si trova il gioco (o nel principale se il gioco è chiuso).</summary>
	public int? RefreshHz { get; init; }

	/// <summary>Frequenza più alta disponibile alla stessa risoluzione.</summary>
	public int? MaxRefreshHz { get; init; }

	/// <summary>Frequenza misurata da Windows (compositore) sul monitor principale, o null se non verificabile.</summary>
	public double? MeasuredRefreshHz { get; init; }

	/// <summary>Stato dell'opzione di Windows «Frequenza di aggiornamento variabile» / ottimizzazioni per giochi in finestra, o null.</summary>
	public string? WindowsVrrSetting { get; init; }

	/// <summary>VRR (G-SYNC / FreeSync) del monitor: Windows non lo espone in modo affidabile, quindi resta non verificato.</summary>
	public string? MonitorVrr { get; init; }

	/// <summary>Percorso dell'exe del gioco, se era aperto.</summary>
	public string? ExePath { get; init; }

	public List<string> Notes { get; init; } = new List<string>();

	public static string Show(string? value) => string.IsNullOrWhiteSpace(value) ? NotVerified : value;
}

/// <summary>Rileva l'ambiente di un gioco (sola lettura: contatori, registro e impostazioni dello schermo).</summary>
public static class GameEnvironmentProbe
{
	public static GameEnvironment Probe(string exe)
	{
		string name = GameProfileStore.Normalize(exe);
		var notes = new List<string>();
		Process[] procs = Array.Empty<Process>();
		try
		{
			procs = Process.GetProcessesByName(name);
		}
		catch
		{
		}
		try
		{
			bool running = procs.Length > 0;
			IReadOnlyList<GpuAdapter> adapters = GpuMonitor.Adapters;
			bool hasDedicated = adapters.Any((GpuAdapter a) => !a.IsIntegrated);

			string? gpu = null;
			bool integrated = false;
			if (running)
			{
				(long luid, double util)? used = GpuByProcess(procs.Select((Process p) => p.Id).ToHashSet());
				if (used.HasValue)
				{
					GpuAdapter? a = adapters.FirstOrDefault((GpuAdapter x) => x.Luid == used.Value.luid);
					gpu = a?.ShortName;
					integrated = a?.IsIntegrated ?? false;
					if (a == null)
					{
						notes.Add("Il gioco usa una scheda video che TurboPC non riconosce.");
					}
				}
				else
				{
					notes.Add("Scheda video: durante il controllo il gioco non la stava usando (menu in pausa o ridotto a icona?) oppure i contatori di Windows non sono leggibili.");
				}
			}
			else
			{
				notes.Add("Il gioco non è aperto: scheda video e monitor usati dal gioco non sono verificabili. Aprilo e premi «Rileva di nuovo».");
			}

			string? pref = null;
			string? path = null;
			try
			{
				path = procs.Select((Process p) => GameCandidates.Facts(p.Id)?.Path).FirstOrDefault((string? x) => x != null);
			}
			catch
			{
			}
			if (path != null)
			{
				pref = GpuPreference(path);
			}

			nint window = running ? procs.Select((Process p) =>
			{
				try
				{
					return p.MainWindowHandle;
				}
				catch
				{
					return (nint)0;
				}
			}).FirstOrDefault((nint h) => h != 0) : 0;
			Display.Info? d = Display.ForWindow(window);
			if (d == null)
			{
				notes.Add("Impostazioni del monitor non leggibili.");
			}
			else if (!running || window == 0)
			{
				notes.Add("Monitor: mostrati i dati del monitor principale, perché non si sa su quale schermo è il gioco.");
			}

			return new GameEnvironment
			{
				GameRunning = running,
				GpuName = gpu,
				GpuMeasured = gpu != null,
				GpuIsIntegrated = integrated,
				HasDedicatedGpu = hasDedicated,
				ExePath = path,
				WindowsGpuPreference = pref,
				MonitorName = d?.MonitorName,
				Resolution = d == null ? null : d.Width + "x" + d.Height,
				RefreshHz = d?.RefreshHz,
				MaxRefreshHz = d?.MaxRefreshHz,
				MeasuredRefreshHz = d != null && d.IsPrimary ? Display.CompositorRefreshHz() : null,
				WindowsVrrSetting = WindowsVrr(),
				MonitorVrr = null,
				Notes = notes
			};
		}
		finally
		{
			foreach (Process p in procs)
			{
				p.Dispose();
			}
		}
	}

	/// <summary>Preferenza grafica del gioco in Windows (HKCU\...\DirectX\UserGpuPreferences), sola lettura.</summary>
	public static string? GpuPreference(string exePath)
	{
		try
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\DirectX\\UserGpuPreferences");
			if (k?.GetValue(exePath) is not string v)
			{
				return "lascia decidere a Windows (nessuna preferenza impostata)";
			}
			Match m = Regex.Match(v, "GpuPreference=(\\d)");
			return !m.Success ? null : m.Groups[1].Value switch
			{
				"1" => "risparmio energia (scheda integrata)",
				"2" => "prestazioni elevate (scheda dedicata)",
				_ => "lascia decidere a Windows"
			};
		}
		catch
		{
			return null;
		}
	}

	/// <summary>Opzione di Windows «Frequenza di aggiornamento variabile» (ottimizzazioni per giochi in finestra), sola lettura.</summary>
	public static string? WindowsVrr()
	{
		try
		{
			using RegistryKey? k = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\DirectX\\UserGpuPreferences");
			string v = k?.GetValue("DirectXUserGlobalSettings") as string ?? "";
			Match m = Regex.Match(v, "VRROptimizeEnable=(\\d)");
			return m.Success ? (m.Groups[1].Value == "1" ? "attiva" : "disattivata") : null;
		}
		catch
		{
			return null;
		}
	}

	/// <summary>
	/// Scheda video usata da un insieme di processi: contatori «GPU Engine» di Windows letti due volte a 1 secondo di distanza.
	/// Restituisce la scheda (LUID) con l'uso più alto, o null se il gioco non la stava usando.
	/// </summary>
	public static (long luid, double util)? GpuByProcess(HashSet<int> pids)
	{
		nint query = 0;
		try
		{
			if (Pdh.PdhOpenQuery(null, 0, out query) != 0 || Pdh.PdhAddEnglishCounter(query, "\\GPU Engine(*)\\Utilization Percentage", 0, out nint counter) != 0)
			{
				return null;
			}
			Pdh.PdhCollectQueryData(query);
			Thread.Sleep(1000);
			if (Pdh.PdhCollectQueryData(query) != 0)
			{
				return null;
			}
			var perLuid = new Dictionary<long, double>();
			foreach ((string inst, double value) in Pdh.ReadArray(counter))
			{
				Match m = Regex.Match(inst, "^pid_(\\d+)_luid_0x([0-9A-Fa-f]+)_0x([0-9A-Fa-f]+)_");
				if (!m.Success || !pids.Contains(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)))
				{
					continue;
				}
				long hi = long.Parse(m.Groups[2].Value, NumberStyles.HexNumber);
				long lo = long.Parse(m.Groups[3].Value, NumberStyles.HexNumber);
				long luid = (hi << 32) | (lo & 0xFFFFFFFFL);
				perLuid[luid] = (perLuid.TryGetValue(luid, out double cur) ? cur : 0.0) + value;
			}
			return PickAdapter(perLuid);
		}
		catch
		{
			return null;
		}
		finally
		{
			if (query != 0)
			{
				Pdh.PdhCloseQuery(query);
			}
		}
	}

	/// <summary>La scheda con l'uso più alto; null se nessuna supera lo 0,5% (il gioco non la stava usando).</summary>
	public static (long luid, double util)? PickAdapter(IReadOnlyDictionary<long, double> perLuid)
	{
		if (perLuid.Count == 0)
		{
			return null;
		}
		KeyValuePair<long, double> best = perLuid.OrderByDescending((KeyValuePair<long, double> kv) => kv.Value).First();
		return best.Value < 0.5 ? null : (best.Key, best.Value);
	}

	private static class Pdh
	{
		[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
		public static extern uint PdhOpenQuery(string? source, nint user, out nint query);

		[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
		public static extern uint PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);

		[DllImport("pdh.dll")]
		public static extern uint PdhCollectQueryData(nint query);

		[DllImport("pdh.dll")]
		public static extern uint PdhCloseQuery(nint query);

		[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
		private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, nint buffer);

		[StructLayout(LayoutKind.Sequential)]
		private struct Item
		{
			public nint Name;
			public uint CStatus;
			public uint Pad;
			public double Value;
		}

		public static List<(string Name, double Value)> ReadArray(nint counter)
		{
			const uint PDH_FMT_DOUBLE = 0x200;
			const uint PDH_FMT_NOCAP100 = 0x8000;
			var result = new List<(string, double)>();
			uint size = 0;
			PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out uint count, 0);
			if (size == 0)
			{
				return result;
			}
			nint buf = Marshal.AllocHGlobal((int)size);
			try
			{
				if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out count, buf) != 0)
				{
					return result;
				}
				int itemSize = Marshal.SizeOf<Item>();
				for (int i = 0; i < count; i++)
				{
					Item it = Marshal.PtrToStructure<Item>(buf + i * itemSize);
					if (it.CStatus == 0 || it.CStatus == 1)
					{
						result.Add((Marshal.PtrToStringUni(it.Name) ?? "", it.Value));
					}
				}
			}
			finally
			{
				Marshal.FreeHGlobal(buf);
			}
			return result;
		}
	}
}

/// <summary>Impostazioni dello schermo (sola lettura).</summary>
internal static class Display
{
	public sealed record Info(string MonitorName, int Width, int Height, int RefreshHz, int? MaxRefreshHz, bool IsPrimary);

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DEVMODE
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
		public short dmSpecVersion;
		public short dmDriverVersion;
		public short dmSize;
		public short dmDriverExtra;
		public int dmFields;
		public int dmPositionX;
		public int dmPositionY;
		public int dmDisplayOrientation;
		public int dmDisplayFixedOutput;
		public short dmColor;
		public short dmDuplex;
		public short dmYResolution;
		public short dmTTOption;
		public short dmCollate;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
		public short dmLogPixels;
		public int dmBitsPerPel;
		public int dmPelsWidth;
		public int dmPelsHeight;
		public int dmDisplayFlags;
		public int dmDisplayFrequency;
		public int dmICMMethod;
		public int dmICMIntent;
		public int dmMediaType;
		public int dmDitherType;
		public int dmReserved1;
		public int dmReserved2;
		public int dmPanningWidth;
		public int dmPanningHeight;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DISPLAY_DEVICE
	{
		public int cb;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
		public int StateFlags;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct MONITORINFOEX
	{
		public int cbSize;
		public int L, T, R, B;
		public int WL, WT, WR, WB;
		public int dwFlags;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Rational
	{
		public uint Numerator;
		public uint Denominator;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	private struct DWM_TIMING_INFO
	{
		public uint cbSize;
		public Rational rateRefresh;
		public ulong qpcRefreshPeriod;
		public Rational rateCompose;
		// Il resto della struttura non serve: lo spazio viene riservato sotto.
		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 512)] public byte[] Rest;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool EnumDisplaySettings(string? device, int mode, ref DEVMODE dm);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool EnumDisplayDevices(string? device, int index, ref DISPLAY_DEVICE dd, int flags);

	[DllImport("user32.dll")]
	private static extern nint MonitorFromWindow(nint hwnd, int flags);

	[DllImport("user32.dll")]
	private static extern nint MonitorFromPoint(long pt, int flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFOEX info);

	[DllImport("dwmapi.dll")]
	private static extern int DwmGetCompositionTimingInfo(nint hwnd, ref DWM_TIMING_INFO info);

	/// <summary>Monitor della finestra (o principale se la finestra è 0).</summary>
	public static Info? ForWindow(nint window)
	{
		try
		{
			nint mon = window != 0 ? MonitorFromWindow(window, 2) : MonitorFromPoint(0, 1); // più vicino / principale
			var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
			if (mon == 0 || !GetMonitorInfo(mon, ref mi))
			{
				return null;
			}
			var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
			if (!EnumDisplaySettings(mi.szDevice, -1, ref dm)) // ENUM_CURRENT_SETTINGS
			{
				return null;
			}
			int max = 0;
			var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
			for (int i = 0; EnumDisplaySettings(mi.szDevice, i, ref mode) && i < 2000; i++)
			{
				if (mode.dmPelsWidth == dm.dmPelsWidth && mode.dmPelsHeight == dm.dmPelsHeight && mode.dmDisplayFrequency > max)
				{
					max = mode.dmDisplayFrequency;
				}
			}
			var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
			string monitorName = EnumDisplayDevices(mi.szDevice, 0, ref dd, 0) && !string.IsNullOrWhiteSpace(dd.DeviceString) ? dd.DeviceString : mi.szDevice;
			int hz = dm.dmDisplayFrequency;
			return new Info(monitorName, dm.dmPelsWidth, dm.dmPelsHeight, hz, max > 1 ? max : null, (mi.dwFlags & 1) != 0);
		}
		catch
		{
			return null;
		}
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, nint hwnd, int flags, nint param);

	/// <summary>Modalità attuale dello schermo indicato (null = principale) e frequenza massima alla stessa risoluzione.</summary>
	public static DisplayModeInfo? Mode(string? device)
	{
		if (device == null)
		{
			var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
			nint mon = MonitorFromPoint(0, 1);
			if (mon == 0 || !GetMonitorInfo(mon, ref mi))
			{
				return null;
			}
			device = mi.szDevice;
		}
		var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
		if (!EnumDisplaySettings(device, -1, ref dm) || dm.dmDisplayFrequency <= 1)
		{
			return null;
		}
		int max = dm.dmDisplayFrequency;
		var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
		for (int i = 0; i < 2000 && EnumDisplaySettings(device, i, ref mode); i++)
		{
			if (mode.dmPelsWidth == dm.dmPelsWidth && mode.dmPelsHeight == dm.dmPelsHeight && mode.dmBitsPerPel == dm.dmBitsPerPel)
			{
				max = Math.Max(max, mode.dmDisplayFrequency);
			}
		}
		return new DisplayModeInfo(device, dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency, max);
	}

	/// <summary>Cambia solo la frequenza, in modo temporaneo: non si salva in Windows e al riavvio torna quella di prima.</summary>
	public static bool SetRefresh(string device, int width, int height, int hz)
	{
		var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
		if (!EnumDisplaySettings(device, -1, ref dm) || dm.dmPelsWidth != width || dm.dmPelsHeight != height)
		{
			return false;
		}
		dm.dmDisplayFrequency = hz;
		dm.dmFields = 0x80000 | 0x100000 | 0x400000; // larghezza, altezza, frequenza
		const int test = 2; // CDS_TEST: chiede prima a Windows se la modalità è valida
		return ChangeDisplaySettingsEx(device, ref dm, 0, test, 0) == 0 && ChangeDisplaySettingsEx(device, ref dm, 0, 0, 0) == 0;
	}

	/// <summary>Frequenza del monitor principale misurata dal compositore di Windows (DWM), o null.</summary>
	public static double? CompositorRefreshHz()
	{
		try
		{
			var info = new DWM_TIMING_INFO { cbSize = 0, Rest = new byte[512] };
			// cbSize deve essere la dimensione vera della struttura DWM_TIMING_INFO di Windows (packing 1).
			info.cbSize = 292; // sizeof(DWM_TIMING_INFO) con #pragma pack(1); lo spazio riservato sopra è più grande
			if (DwmGetCompositionTimingInfo(0, ref info) != 0 || info.rateRefresh.Denominator == 0)
			{
				return null;
			}
			double hz = (double)info.rateRefresh.Numerator / info.rateRefresh.Denominator;
			return hz > 1 ? Math.Round(hz, 2) : null;
		}
		catch
		{
			return null;
		}
	}
}
