using System;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace TurboPC.Core;

/// <summary>
/// Temperatura del processore. Windows non la espone ai programmi senza un driver apposito,
/// quindi la leggiamo da un programma di monitoraggio già aperto che la condivide:
/// MSI Afterburner (memoria condivisa «MAHMSharedMemory»). Se non è aperto restituisce null.
/// </summary>
public static class CpuTemperature
{
	private const uint MahmSignature = 0x4D41484D; // 'MAHM'

	private const uint SourceCpuTemperature = 0x80;

	private const int NameLength = 260;

	/// <summary>Da dove arriva l'ultima lettura riuscita (per i suggerimenti dell'interfaccia).</summary>
	public static string Source { get; private set; } = "";

	/// <summary>Temperatura in °C, oppure null se nessuna fonte è disponibile.</summary>
	public static double? Read()
	{
		double? t = ReadAfterburner();
		Source = t.HasValue ? "MSI Afterburner" : "";
		return t;
	}

	private static double? ReadAfterburner()
	{
		try
		{
			using MemoryMappedFile mmf = MemoryMappedFile.OpenExisting("MAHMSharedMemory", MemoryMappedFileRights.Read);
			using MemoryMappedViewAccessor va = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
			if (va.ReadUInt32(0) != MahmSignature)
			{
				return null;
			}
			uint headerSize = va.ReadUInt32(8);
			uint count = va.ReadUInt32(12);
			uint entrySize = va.ReadUInt32(16);
			if (count == 0 || count > 1024 || entrySize < 5 * NameLength + 16)
			{
				return null;
			}
			double? best = null;
			byte[] name = new byte[NameLength];
			for (uint i = 0; i < count; i++)
			{
				long o = headerSize + (long)i * entrySize;
				// Dopo 5 stringhe da 260 caratteri: valore, minimo, massimo, flag, GPU, id della sorgente.
				uint sourceId = va.ReadUInt32(o + 5 * NameLength + 20);
				if (sourceId != SourceCpuTemperature)
				{
					continue;
				}
				float value = va.ReadSingle(o + 5 * NameLength);
				if (float.IsNaN(value) || value <= 5 || value >= 125)
				{
					continue;
				}
				va.ReadArray(o, name, 0, NameLength);
				string label = Encoding.ASCII.GetString(name).Split('\0')[0];
				// La voce «CPU temperature» (senza numero) è il valore del pacchetto: è quella da mostrare.
				if (label.Equals("CPU temperature", StringComparison.OrdinalIgnoreCase))
				{
					return value;
				}
				best = Math.Max(best ?? 0, value);
			}
			return best;
		}
		catch
		{
			return null;
		}
	}
}
