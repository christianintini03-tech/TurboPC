using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace TurboPC.Core;

public sealed class CpuSensorSample
{
	public double LoadPct { get; init; }

	// Frequenza effettiva media di tutti i core (MHz), 0 se non disponibile.
	public double FreqMhz { get; init; }

	// Vero se il contatore ha dato un valore vero: 0 può essere sia «fermo» sia «non letto».
	public bool LoadOk { get; init; }

	// Sensore termico ACPI di Windows: spesso è la scheda madre, non il processore. Null se assente.
	public double? AcpiTempC { get; init; }
}

// Letture dei sensori disponibili in Windows senza driver aggiuntivi (contatori PDH).
public sealed class CpuSensors : IDisposable
{
	private IntPtr _query;
	private IntPtr _load;
	private IntPtr _freq;
	private IntPtr _perf;
	private IntPtr _thermal;

	public CpuSensors()
	{
		if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0)
		{
			_query = IntPtr.Zero;
			return;
		}
		PdhAddEnglishCounter(_query, "\\Processor Information(_Total)\\% Processor Time", IntPtr.Zero, out _load);
		PdhAddEnglishCounter(_query, "\\Processor Information(_Total)\\Processor Frequency", IntPtr.Zero, out _freq);
		PdhAddEnglishCounter(_query, "\\Processor Information(_Total)\\% Processor Performance", IntPtr.Zero, out _perf);
		if (PdhAddEnglishCounter(_query, "\\Thermal Zone Information(*)\\High Precision Temperature", IntPtr.Zero, out _thermal) != 0)
		{
			_thermal = IntPtr.Zero;
		}
		PdhCollectQueryData(_query);
	}

	// Va chiamato a intervalli regolari (es. ogni secondo): i valori sono medie dall'ultima chiamata.
	public CpuSensorSample Sample()
	{
		if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0)
		{
			return new CpuSensorSample();
		}
		double? loadRead = ReadOne(_load);
		double load = loadRead ?? 0;
		double baseMhz = ReadOne(_freq) ?? 0;
		double perf = ReadOne(_perf) ?? 0;
		double? temp = null;
		if (_thermal != IntPtr.Zero)
		{
			// Decimi di kelvin.
			List<double> zones = ReadArray(_thermal).Select(((string Name, double Value) z) => z.Value / 10.0 - 273.15).Where((double t) => t > 5 && t < 125).ToList();
			if (zones.Count > 0)
			{
				temp = zones.Max();
			}
		}
		return new CpuSensorSample
		{
			LoadOk = loadRead.HasValue,
			LoadPct = Math.Clamp(load, 0, 100),
			FreqMhz = (baseMhz > 0 && perf > 0) ? (baseMhz * perf / 100.0) : 0,
			AcpiTempC = temp
		};
	}

	public void Dispose()
	{
		if (_query != IntPtr.Zero)
		{
			PdhCloseQuery(_query);
			_query = IntPtr.Zero;
		}
	}

	private static double? ReadOne(IntPtr counter)
	{
		if (counter == IntPtr.Zero)
		{
			return null;
		}
		return (PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, out uint _, out PdhFmtCounterValue v) == 0 && (v.CStatus == 0 || v.CStatus == 1)) ? v.DoubleValue : null;
	}

	private static List<(string Name, double Value)> ReadArray(IntPtr counter)
	{
		List<(string, double)> list = new List<(string, double)>();
		uint size = 0;
		uint rc = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, out uint count, IntPtr.Zero);
		if (rc != PDH_MORE_DATA || size == 0)
		{
			return list;
		}
		IntPtr buf = Marshal.AllocHGlobal((int)size);
		try
		{
			if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, out count, buf) != 0)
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

	[StructLayout(LayoutKind.Sequential)]
	private struct PdhFmtCounterValue
	{
		public uint CStatus;
		public double DoubleValue;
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

	[DllImport("pdh.dll")]
	private static extern uint PdhCloseQuery(IntPtr query);

	[DllImport("pdh.dll")]
	private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PdhFmtCounterValue value);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);
}
