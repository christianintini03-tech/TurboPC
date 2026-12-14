using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TurboPC.Core;

public sealed class GpuAdapter
{
	public string Name { get; init; } = "";

	public uint VendorId { get; init; }

	public long Luid { get; init; }

	public long DedicatedTotal { get; init; }

	public long SharedTotal { get; init; }

	public bool IsIntegrated => DedicatedTotal < 1073741824;

	public string Vendor => VendorId switch
	{
		0x10DE => "NVIDIA",
		0x1002 => "AMD",
		0x1022 => "AMD",
		0x8086 => "Intel",
		0x5143 => "Qualcomm",
		_ => "",
	};

	public string ShortName => Regex.Replace(Name.Replace("(TM)", "").Replace("(R)", ""), "\\s+", " ").Trim();
}

public sealed class GpuSample
{
	public GpuAdapter Adapter { get; init; } = new GpuAdapter();

	public double Util { get; set; }

	public long DedicatedUsed { get; set; }

	public long SharedUsed { get; set; }

	public int? TempC { get; set; }

	public double? PowerW { get; set; }

	public int? FanPct { get; set; }
}

public sealed class DisplayDriver
{
	public string Name { get; init; } = "";

	public string Version { get; init; } = "";

	public DateTime? Date { get; init; }

	public string FriendlyVersion
	{
		get
		{
			if (Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
			{
				string[] p = Version.Split('.');
				if (p.Length == 4 && p[2].Length >= 1 && p[3].Length <= 4)
				{
					string s = p[2][^1] + p[3].PadLeft(4, '0');
					return s.Substring(0, 3) + "." + s.Substring(3) + " (" + Version + ")";
				}
			}
			return Version;
		}
	}

	public int AgeDays => Date.HasValue ? (int)(DateTime.Today - Date.Value).TotalDays : 0;
}

public static class GpuMonitor
{
	private static List<GpuAdapter>? _adapters;

	private static IntPtr _query;

	private static IntPtr _engine;

	private static IntPtr _dedicated;

	private static IntPtr _shared;

	private static bool _pdhFailed;

	private static readonly Dictionary<long, (int? Temp, double? Power, int? Fan, DateTime At)> _nv = new Dictionary<long, (int?, double?, int?, DateTime)>();

	private static bool _nvBusy;

	private static DateTime _nvLast = DateTime.MinValue;

	private static bool? _hasSmi;

	public static int? HottestRecent { get; private set; }

	public static IReadOnlyList<GpuAdapter> Adapters => _adapters ??= LoadAdapters();

	/// <summary>Temperatura più alta letta di recente dalle schede NVIDIA (null se nessuna lettura più giovane di maxAge).</summary>
	public static int? RecentNvidiaTemp(TimeSpan maxAge)
	{
		lock (_nv)
		{
			return _nv.Values.Where(((int? Temp, double? Power, int? Fan, DateTime At) v) => v.Temp.HasValue && DateTime.Now - v.At <= maxAge).Select(((int? Temp, double? Power, int? Fan, DateTime At) v) => v.Temp).DefaultIfEmpty(null).Max();
		}
	}

	public static List<GpuSample> Sample()
	{
		List<GpuSample> result = Adapters.Select((GpuAdapter a) => new GpuSample { Adapter = a }).ToList();
		if (result.Count == 0)
		{
			return result;
		}
		try
		{
			if (!EnsurePdh())
			{
				return result;
			}
			if (PdhCollectQueryData(_query) != 0)
			{
				return result;
			}
			Dictionary<(long, string), double> engines = new Dictionary<(long, string), double>();
			foreach (var (name, value) in ReadArray(_engine, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100))
			{
				Match m = Regex.Match(name, "luid_0x([0-9A-Fa-f]+)_0x([0-9A-Fa-f]+)_phys_(\\d+)_eng_(\\d+)");
				if (m.Success)
				{
					var key = (ParseLuid(m), m.Groups[3].Value + "_" + m.Groups[4].Value);
					engines[key] = engines.GetValueOrDefault(key) + value;
				}
			}
			foreach (GpuSample s in result)
			{
				double max = engines.Where((KeyValuePair<(long, string), double> kv) => kv.Key.Item1 == s.Adapter.Luid).Select((KeyValuePair<(long, string), double> kv) => kv.Value).DefaultIfEmpty(0.0).Max();
				s.Util = Math.Clamp(max, 0.0, 100.0);
			}
			foreach (var (name, value) in ReadArray(_dedicated, PDH_FMT_DOUBLE))
			{
				Match m = Regex.Match(name, "luid_0x([0-9A-Fa-f]+)_0x([0-9A-Fa-f]+)");
				GpuSample? s = m.Success ? result.FirstOrDefault((GpuSample x) => x.Adapter.Luid == ParseLuid(m)) : null;
				if (s != null)
				{
					s.DedicatedUsed += (long)value;
				}
			}
			foreach (var (name, value) in ReadArray(_shared, PDH_FMT_DOUBLE))
			{
				Match m = Regex.Match(name, "luid_0x([0-9A-Fa-f]+)_0x([0-9A-Fa-f]+)");
				GpuSample? s = m.Success ? result.FirstOrDefault((GpuSample x) => x.Adapter.Luid == ParseLuid(m)) : null;
				if (s != null)
				{
					s.SharedUsed += (long)value;
				}
			}
		}
		catch
		{
		}
		ApplyNvidia(result);
		return result;
	}

	private static long ParseLuid(Match m)
	{
		long hi = long.Parse(m.Groups[1].Value, NumberStyles.HexNumber);
		long lo = long.Parse(m.Groups[2].Value, NumberStyles.HexNumber);
		return (hi << 32) | (lo & 0xFFFFFFFFL);
	}

	private static void ApplyNvidia(List<GpuSample> samples)
	{
		List<GpuSample> nv = samples.Where((GpuSample s) => s.Adapter.VendorId == 0x10DE).ToList();
		if (nv.Count == 0)
		{
			return;
		}
		bool awake = nv.Any((GpuSample s) => s.Util >= 0.5);
		lock (_nv)
		{
			foreach (GpuSample s in nv)
			{
				if (_nv.TryGetValue(s.Adapter.Luid, out var v) && DateTime.Now - v.At < TimeSpan.FromSeconds(15))
				{
					s.TempC = v.Temp;
					s.PowerW = v.Power;
					s.FanPct = v.Fan;
				}
			}
		}
		if (!awake || _nvBusy || DateTime.Now - _nvLast < TimeSpan.FromSeconds(4) || _hasSmi == false)
		{
			return;
		}
		_nvBusy = true;
		_nvLast = DateTime.Now;
		List<long> luids = nv.Select((GpuSample s) => s.Adapter.Luid).ToList();
		Task.Run(async () =>
		{
			try
			{
				(int code, string output) = await Cmd.RunAsync("nvidia-smi.exe", "--query-gpu=temperature.gpu,power.draw,fan.speed --format=csv,noheader,nounits");
				if (code != 0)
				{
					_hasSmi = (code == -1) ? false : _hasSmi;
					return;
				}
				_hasSmi = true;
				string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				for (int i = 0; i < lines.Length && i < luids.Count; i++)
				{
					string[] p = lines[i].Split(',', StringSplitOptions.TrimEntries);
					int? temp = (p.Length > 0 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) ? (int)Math.Round(t) : null;
					double? power = (p.Length > 1 && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)) ? w : null;
					int? fan = (p.Length > 2 && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) ? (int)Math.Round(f) : null;
					lock (_nv)
					{
						_nv[luids[i]] = (temp, power, fan, DateTime.Now);
					}
					if (temp.HasValue && temp >= (HottestRecent ?? 0))
					{
						HottestRecent = temp;
					}
				}
			}
			catch
			{
			}
			finally
			{
				_nvBusy = false;
			}
		});
	}

	public static List<DisplayDriver> DisplayDrivers()
	{
		List<DisplayDriver> list = new List<DisplayDriver>();
		try
		{
			using RegistryKey? cls = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}");
			if (cls == null)
			{
				return list;
			}
			foreach (string sub in cls.GetSubKeyNames().Where((string n) => n.Length == 4 && n.All(char.IsDigit)))
			{
				using RegistryKey? k = cls.OpenSubKey(sub);
				string? name = k?.GetValue("DriverDesc") as string;
				if (string.IsNullOrEmpty(name) || name.Contains("Basic", StringComparison.OrdinalIgnoreCase) || name.Contains("Remote", StringComparison.OrdinalIgnoreCase) || name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || name.Contains("Indirect", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				DateTime? date = null;
				if (DateTime.TryParseExact((k?.GetValue("DriverDate") as string) ?? "", new string[] { "M-d-yyyy", "MM-dd-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
				{
					date = d;
				}
				list.Add(new DisplayDriver
				{
					Name = Regex.Replace(name.Replace("(TM)", ""), "\\s+", " ").Trim(),
					Version = (k?.GetValue("DriverVersion") as string) ?? "",
					Date = date
				});
			}
		}
		catch
		{
		}
		return list.GroupBy((DisplayDriver d) => d.Name).Select((IGrouping<string, DisplayDriver> g) => g.OrderByDescending((DisplayDriver d) => d.Date).First()).ToList();
	}

	private static List<GpuAdapter> LoadAdapters()
	{
		List<GpuAdapter> list = new List<GpuAdapter>();
		try
		{
			Guid iid = typeof(IDXGIFactory1).GUID;
			if (CreateDXGIFactory1(ref iid, out var factory) != 0 || factory == null)
			{
				return list;
			}
			try
			{
				for (uint i = 0; i < 16; i++)
				{
					if (factory.EnumAdapters1(i, out var adapter) != 0 || adapter == null)
					{
						break;
					}
					try
					{
						if (adapter.GetDesc1(out var desc) == 0 && (desc.Flags & 2) == 0 && desc.VendorId != 0x1414)
						{
							list.Add(new GpuAdapter
							{
								Name = desc.Description,
								VendorId = desc.VendorId,
								Luid = ((long)desc.LuidHigh << 32) | desc.LuidLow,
								DedicatedTotal = (long)desc.DedicatedVideoMemory,
								SharedTotal = (long)desc.SharedSystemMemory
							});
						}
					}
					finally
					{
						Marshal.ReleaseComObject(adapter);
					}
				}
			}
			finally
			{
				Marshal.ReleaseComObject(factory);
			}
		}
		catch
		{
		}
		return list.OrderBy((GpuAdapter a) => a.IsIntegrated).ToList();
	}

	private static bool EnsurePdh()
	{
		if (_pdhFailed)
		{
			return false;
		}
		if (_query != IntPtr.Zero)
		{
			return true;
		}
		if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0 || PdhAddEnglishCounter(_query, "\\GPU Engine(*)\\Utilization Percentage", IntPtr.Zero, out _engine) != 0)
		{
			_pdhFailed = true;
			return false;
		}
		PdhAddEnglishCounter(_query, "\\GPU Adapter Memory(*)\\Dedicated Usage", IntPtr.Zero, out _dedicated);
		PdhAddEnglishCounter(_query, "\\GPU Adapter Memory(*)\\Shared Usage", IntPtr.Zero, out _shared);
		PdhCollectQueryData(_query);
		return true;
	}

	private static List<(string Name, double Value)> ReadArray(IntPtr counter, uint format)
	{
		List<(string, double)> list = new List<(string, double)>();
		if (counter == IntPtr.Zero)
		{
			return list;
		}
		uint size = 0;
		uint count;
		uint rc = PdhGetFormattedCounterArray(counter, format, ref size, out count, IntPtr.Zero);
		if (rc != PDH_MORE_DATA || size == 0)
		{
			return list;
		}
		IntPtr buf = Marshal.AllocHGlobal((int)size);
		try
		{
			if (PdhGetFormattedCounterArray(counter, format, ref size, out count, buf) != 0)
			{
				return list;
			}
			int itemSize = IntPtr.Size + 16;
			for (int i = 0; i < count; i++)
			{
				IntPtr p = buf + i * itemSize;
				string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? "";
				uint status = (uint)Marshal.ReadInt32(p + IntPtr.Size);
				if (status == 0 || status == 1)
				{
					list.Add((name, BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p + IntPtr.Size + 8))));
				}
			}
		}
		finally
		{
			Marshal.FreeHGlobal(buf);
		}
		return list;
	}

	private const uint PDH_FMT_DOUBLE = 0x200;

	private const uint PDH_FMT_NOCAP100 = 0x8000;

	private const uint PDH_MORE_DATA = 0x800007D2;

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

	[DllImport("pdh.dll")]
	private static extern uint PdhCollectQueryData(IntPtr query);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);

	[DllImport("dxgi.dll")]
	private static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IDXGIFactory1? factory);

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DXGI_ADAPTER_DESC1
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string Description;

		public uint VendorId;

		public uint DeviceId;

		public uint SubSysId;

		public uint Revision;

		public nuint DedicatedVideoMemory;

		public nuint DedicatedSystemMemory;

		public nuint SharedSystemMemory;

		public uint LuidLow;

		public int LuidHigh;

		public uint Flags;
	}

	[ComImport]
	[Guid("770aae78-f26f-4dba-a829-253c83d1b387")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IDXGIFactory1
	{
		void SetPrivateData();

		void SetPrivateDataInterface();

		void GetPrivateData();

		void GetParent();

		void EnumAdapters();

		void MakeWindowAssociation();

		void GetWindowAssociation();

		void CreateSwapChain();

		void CreateSoftwareAdapter();

		[PreserveSig]
		int EnumAdapters1(uint index, [MarshalAs(UnmanagedType.Interface)] out IDXGIAdapter1? adapter);
	}

	[ComImport]
	[Guid("29038f61-3839-4626-91fd-086879011a05")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IDXGIAdapter1
	{
		void SetPrivateData();

		void SetPrivateDataInterface();

		void GetPrivateData();

		void GetParent();

		void EnumOutputs();

		void GetDesc();

		void CheckInterfaceSupport();

		[PreserveSig]
		int GetDesc1(out DXGI_ADAPTER_DESC1 desc);
	}
}
