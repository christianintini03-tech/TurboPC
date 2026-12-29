using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TurboPC.Core;

/// <summary>Una lettura vera di un sensore, con chi l'ha data.</summary>
public sealed record SensorReading(string Key, string Name, string Unit, string Source, double Value);

/// <summary>Una fonte di letture. Se un sensore non risponde la voce manca: non si restituisce mai 0 al posto di «non letto».</summary>
public interface ISensorSource : IDisposable
{
	IReadOnlyList<SensorReading> Read();
}

/// <summary>Contatori di Windows: uso e frequenza della CPU, zona termica ACPI.</summary>
public sealed class WindowsCpuSource : ISensorSource
{
	private const string Source = "contatori di Windows";

	private readonly CpuSensors _cpu = new CpuSensors();

	private bool _first = true;

	public IReadOnlyList<SensorReading> Read()
	{
		CpuSensorSample s = _cpu.Sample();
		var list = new List<SensorReading>();
		// I contatori danno la media dall'ultima lettura: la prima non copre un intervallo utile.
		if (_first)
		{
			_first = false;
			return list;
		}
		if (s.LoadOk)
		{
			list.Add(new SensorReading("cpu_load", "Uso CPU", "%", Source, s.LoadPct));
		}
		if (s.FreqMhz > 0)
		{
			list.Add(new SensorReading("cpu_clock", "Frequenza CPU (media dei core)", "MHz", Source, s.FreqMhz));
		}
		if (s.AcpiTempC is double t)
		{
			list.Add(new SensorReading("acpi_temp", "Zona termica della scheda madre (non è la CPU)", "°C", "ACPI di Windows", t));
		}
		return list;
	}

	public void Dispose() => _cpu.Dispose();
}

/// <summary>
/// Temperatura e consumo della CPU da MSI Afterburner, se aperto (memoria condivisa, sola lettura).
/// Il consumo è quello dichiarato dal processore, non misurato alla presa.
/// </summary>
public sealed class AfterburnerSource : ISensorSource
{
	public const string Source = "MSI Afterburner";

	private const uint Signature = 0x4D41484D; // 'MAHM'

	private const uint CpuTemperature = 0x80;

	private const uint CpuPower = 0x100;

	private const uint Package = 0xFFFFFFFF; // voce di tutto il processore, non di un core

	/// <summary>Se Afterburner è bloccato la memoria resta con valori vecchi: oltre questa età non si usano.</summary>
	private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(15);

	public IReadOnlyList<SensorReading> Read()
	{
		try
		{
			using MemoryMappedFile mmf = MemoryMappedFile.OpenExisting("MAHMSharedMemory", MemoryMappedFileRights.Read);
			using MemoryMappedViewStream v = mmf.CreateViewStream(0, 0, MemoryMappedFileAccess.Read);
			using var r = new BinaryReader(v);
			return Parse(r.ReadBytes((int)Math.Min(v.Length, 4 << 20)), DateTimeOffset.UtcNow);
		}
		catch
		{
			return Array.Empty<SensorReading>();
		}
	}

	/// <summary>Legge la struttura di Afterburner (versione 2). Separata dalla memoria condivisa per poterla provare.</summary>
	public static IReadOnlyList<SensorReading> Parse(byte[] d, DateTimeOffset now)
	{
		var list = new List<SensorReading>();
		if (d.Length < 32 || BitConverter.ToUInt32(d, 0) != Signature)
		{
			return list;
		}
		uint header = BitConverter.ToUInt32(d, 8);
		uint count = BitConverter.ToUInt32(d, 12);
		uint size = BitConverter.ToUInt32(d, 16);
		DateTimeOffset at = DateTimeOffset.FromUnixTimeSeconds(BitConverter.ToUInt32(d, 20));
		if (count == 0 || count > 1024 || size < 1324 || size > 65536 || (now - at).Duration() > MaxAge)
		{
			return list;
		}
		for (uint i = 0; i < count; i++)
		{
			long o = header + (long)i * size;
			if (o + 1324 > d.Length)
			{
				break;
			}
			float value = BitConverter.ToSingle(d, (int)o + 1300);
			uint device = BitConverter.ToUInt32(d, (int)o + 1316);
			uint id = BitConverter.ToUInt32(d, (int)o + 1320);
			if (device != Package || !float.IsFinite(value))
			{
				continue;
			}
			if (id == CpuTemperature && value > 5 && value < 125)
			{
				list.Add(new SensorReading("cpu_temp", "Temperatura CPU", "°C", Source, value));
			}
			else if (id == CpuPower && value > 0 && value < 1500)
			{
				list.Add(new SensorReading("cpu_power", "Consumo CPU (dichiarato dal processore)", "W", Source, value));
			}
		}
		return list;
	}

	public void Dispose()
	{
	}
}

/// <summary>
/// Schede NVIDIA: temperatura, consumo, frequenze e uso da NVML, la libreria installata con il driver ufficiale.
/// Una chiamata diretta: molto più leggera che avviare nvidia-smi a ogni lettura.
/// </summary>
public sealed class NvmlSource : ISensorSource
{
	public const string Source = "driver NVIDIA (NVML)";

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int Simple();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetCount(out uint count);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetHandle(uint index, out nint device);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetName(nint device, byte[] name, uint length);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetValue(nint device, out uint value);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetTyped(nint device, int type, out uint value);

	[StructLayout(LayoutKind.Sequential)]
	private struct Utilization
	{
		public uint Gpu;
		public uint Memory;
	}

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetUtilization(nint device, out Utilization value);

	private nint _lib;

	private Simple? _shutdown;

	private GetTyped? _temperature;

	private GetTyped? _clock;

	private GetValue? _power;

	private GetUtilization? _utilization;

	private readonly List<(nint Handle, string Name)> _devices = new List<(nint, string)>();

	public IReadOnlyList<string> Cards => _devices.Select(((nint Handle, string Name) d) => d.Name).ToList();

	/// <summary>Null se non c'è una scheda NVIDIA con il suo driver.</summary>
	public static NvmlSource? Open()
	{
		var s = new NvmlSource();
		try
		{
			// Solo dalla cartella di sistema: TurboPC gira come amministratore, non deve caricare una DLL messa altrove.
			if (NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "nvml.dll"), out s._lib) && s.Init())
			{
				return s;
			}
		}
		catch
		{
		}
		s.Dispose();
		return null;
	}

	private T Fn<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, name));

	private bool Init()
	{
		if (Fn<Simple>("nvmlInit_v2")() != 0)
		{
			return false;
		}
		_shutdown = Fn<Simple>("nvmlShutdown");
		_temperature = Fn<GetTyped>("nvmlDeviceGetTemperature");
		_clock = Fn<GetTyped>("nvmlDeviceGetClockInfo");
		_power = Fn<GetValue>("nvmlDeviceGetPowerUsage");
		_utilization = Fn<GetUtilization>("nvmlDeviceGetUtilizationRates");
		GetHandle handle = Fn<GetHandle>("nvmlDeviceGetHandleByIndex_v2");
		GetName name = Fn<GetName>("nvmlDeviceGetName");
		if (Fn<GetCount>("nvmlDeviceGetCount_v2")(out uint n) != 0)
		{
			return false;
		}
		for (uint i = 0; i < n && i < 8; i++)
		{
			if (handle(i, out nint h) == 0)
			{
				byte[] buf = new byte[96];
				_devices.Add((h, name(h, buf, (uint)buf.Length) == 0 ? Encoding.UTF8.GetString(buf).Split('\0')[0] : "NVIDIA " + i));
			}
		}
		return _devices.Count > 0;
	}

	public IReadOnlyList<SensorReading> Read()
	{
		var list = new List<SensorReading>();
		for (int i = 0; i < _devices.Count; i++)
		{
			nint h = _devices[i].Handle;
			string k = "gpu" + i + "_";
			string p = _devices.Count > 1 ? _devices[i].Name + ": " : "";
			if (_temperature!(h, 0, out uint t) == 0 && t > 0)
			{
				list.Add(new SensorReading(k + "temp", p + "Temperatura GPU", "°C", Source, t));
			}
			if (_power!(h, out uint mw) == 0 && mw > 0)
			{
				list.Add(new SensorReading(k + "power", p + "Consumo GPU", "W", Source, mw / 1000.0));
			}
			if (_clock!(h, 0, out uint mhz) == 0 && mhz > 0)
			{
				list.Add(new SensorReading(k + "clock", p + "Frequenza GPU", "MHz", Source, mhz));
			}
			if (_clock!(h, 2, out uint mem) == 0 && mem > 0)
			{
				list.Add(new SensorReading(k + "memclock", p + "Frequenza memoria video", "MHz", Source, mem));
			}
			if (_utilization!(h, out Utilization u) == 0)
			{
				list.Add(new SensorReading(k + "load", p + "Uso GPU", "%", Source, u.Gpu));
			}
		}
		return list;
	}

	public void Dispose()
	{
		try
		{
			_shutdown?.Invoke();
		}
		catch
		{
		}
		_shutdown = null;
		_devices.Clear();
		// La libreria resta caricata: il driver non sempre sopporta di essere scaricato mentre altri thread lo usano.
	}
}

/// <summary>Temperatura dell'SSD NVMe di Windows, letta dal suo controller.</summary>
public sealed class SystemSsdSource : ISensorSource
{
	private readonly int _disk;

	public SystemSsdSource(int disk)
	{
		_disk = disk;
	}

	public IReadOnlyList<SensorReading> Read()
	{
		int? t = DiskHealth.ReadNvmeTemp(_disk);
		return t is int v ? new[] { new SensorReading("ssd_temp", "Temperatura SSD di Windows", "°C", "controller dell'SSD (SMART)", v) } : Array.Empty<SensorReading>();
	}

	public void Dispose()
	{
	}
}

/// <summary>Le fonti disponibili su questo PC. Si aprono solo quando servono (durante una prova o con la pagina aperta).</summary>
public sealed class SensorHub : IDisposable
{
	private readonly List<ISensorSource> _sources;

	private readonly object _gate = new object();

	private bool _disposed;

	public SensorHub(IEnumerable<ISensorSource> sources)
	{
		_sources = sources.ToList();
	}

	public static SensorHub Open(int? systemDisk = null)
	{
		var list = new List<ISensorSource> { new WindowsCpuSource(), new AfterburnerSource() };
		if (NvmlSource.Open() is NvmlSource nv)
		{
			list.Add(nv);
		}
		if (systemDisk is int d)
		{
			list.Add(new SystemSsdSource(d));
		}
		return new SensorHub(list);
	}

	public List<SensorReading> Read()
	{
		lock (_gate)
		{
			var all = new List<SensorReading>();
			if (_disposed)
			{
				return all;
			}
			foreach (ISensorSource s in _sources)
			{
				try
				{
					all.AddRange(s.Read());
				}
				catch
				{
					// Una fonte che non risponde non ferma le altre: le sue voci mancano e basta.
				}
			}
			return all;
		}
	}

	/// <summary>I sensori che di solito interessano ma che qui non danno letture, con il motivo.</summary>
	public static List<(string Name, string Why)> Missing(IReadOnlyCollection<SensorReading> got)
	{
		var list = new List<(string, string)>();
		bool Has(string k) => got.Any((SensorReading r) => r.Key == k);
		bool HasEnd(string k) => got.Any((SensorReading r) => r.Key.StartsWith("gpu", StringComparison.Ordinal) && r.Key.EndsWith(k, StringComparison.Ordinal));
		if (!Has("cpu_temp"))
		{
			list.Add(("Temperatura CPU", "Windows non la fornisce: apri MSI Afterburner (con il monitoraggio della CPU acceso) e TurboPC la legge da lì"));
		}
		if (!Has("cpu_power"))
		{
			list.Add(("Consumo CPU", "Windows non lo fornisce: serve MSI Afterburner aperto con «CPU power» acceso"));
		}
		if (!HasEnd("_temp"))
		{
			list.Add(("Temperatura GPU", "letta solo dalle schede NVIDIA con il driver ufficiale"));
		}
		if (!HasEnd("_power"))
		{
			list.Add(("Consumo GPU", "letto solo dalle schede NVIDIA che lo dichiarano"));
		}
		if (!Has("ssd_temp"))
		{
			list.Add(("Temperatura SSD", "il disco di Windows non è NVMe, non la dichiara o mancano i permessi di amministratore"));
		}
		return list;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			_disposed = true;
			foreach (ISensorSource s in _sources)
			{
				s.Dispose();
			}
		}
	}
}

/// <summary>Raccoglie le letture durante una prova (una al secondo) e ne fa il riassunto. Fuori dalle prove non gira niente.</summary>
public sealed class SensorSampler : IDisposable
{
	private sealed class Acc
	{
		public SensorReading First = null!;
		public double Sum;
		public double Min = double.MaxValue;
		public double Max = double.MinValue;
		public int Count;
	}

	private readonly Func<IReadOnlyList<SensorReading>> _read;

	private readonly Dictionary<string, Acc> _acc = new Dictionary<string, Acc>();

	private readonly List<string> _order = new List<string>();

	private readonly object _gate = new object();

	private Timer? _timer;

	private int _busy;

	public SensorSampler(Func<IReadOnlyList<SensorReading>> read)
	{
		_read = read;
	}

	public void Start(int periodMs = 1000, int delayMs = 0)
	{
		_timer = new Timer((object? _) => SampleOnce(), null, delayMs, periodMs);
	}

	/// <summary>Una lettura di tutti i sensori. Se la precedente non è finita, questa si salta.</summary>
	public void SampleOnce()
	{
		if (Interlocked.Exchange(ref _busy, 1) != 0)
		{
			return;
		}
		try
		{
			IReadOnlyList<SensorReading> readings = _read();
			lock (_gate)
			{
				foreach (SensorReading r in readings.Where((SensorReading x) => double.IsFinite(x.Value)))
				{
					// Fonte nella chiave: valori di fonti diverse non si mescolano nella stessa media.
					string k = r.Key + "|" + r.Source;
					if (!_acc.TryGetValue(k, out Acc? a))
					{
						_acc[k] = a = new Acc { First = r };
						_order.Add(k);
					}
					a.Sum += r.Value;
					a.Min = Math.Min(a.Min, r.Value);
					a.Max = Math.Max(a.Max, r.Value);
					a.Count++;
				}
			}
		}
		catch
		{
		}
		finally
		{
			Volatile.Write(ref _busy, 0);
		}
	}

	public List<SensorStat> Stop()
	{
		Dispose();
		lock (_gate)
		{
			return _order.Select((string k) => _acc[k]).Select((Acc a) => new SensorStat
			{
				Key = a.First.Key,
				Name = a.First.Name,
				Unit = a.First.Unit,
				Source = a.First.Source,
				Average = a.Sum / a.Count,
				Min = a.Min,
				Max = a.Max,
				Samples = a.Count
			}).ToList();
		}
	}

	public void Dispose()
	{
		_timer?.Dispose();
		_timer = null;
	}
}
