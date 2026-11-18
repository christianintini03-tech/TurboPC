using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using Microsoft.Win32.SafeHandles;

namespace TurboPC.Core;

public class DiskHealthReport
{
	public int Number { get; init; }

	public string Name { get; init; } = "";

	public string Kind { get; init; } = "";

	public long Size { get; init; }

	public string Health { get; init; } = "";

	public string Firmware { get; init; } = "";

	public bool HasNvmeLog { get; set; }

	public int? LifeLeft { get; set; }

	public int? TempC { get; set; }

	public int? TempMaxC { get; set; }

	public int? AvailableSpare { get; set; }

	public int? SpareThreshold { get; set; }

	public int CriticalWarning { get; set; }

	public double? TbWritten { get; set; }

	public double? TbRead { get; set; }

	public long? PowerOnHours { get; set; }

	public long? PowerCycles { get; set; }

	public long? UnsafeShutdowns { get; set; }

	public long? MediaErrors { get; set; }

	public long? ReadErrors { get; set; }

	public long? WriteErrors { get; set; }

	public List<string> Problems { get; } = new List<string>();

	public static bool IsAdmin
	{
		get
		{
			try
			{
				using System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
				return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
			}
			catch
			{
				return false;
			}
		}
	}

	public int Level { get; set; }

	public string Verdict => Level switch
	{
		2 => "Da sostituire o controllare subito",
		1 => "Da tenere d'occhio",
		_ => "In buona salute",
	};

	public Brush VerdictBrush => Level switch
	{
		2 => Palette.Danger,
		1 => Palette.Warn,
		_ => Palette.Ok,
	};

	public string LifeText => LifeLeft.HasValue ? (LifeLeft + "%") : "n.d.";

	public double LifeBar => LifeLeft ?? 0;

	public Brush LifeBrush => (LifeLeft <= 10) ? Palette.Danger : ((LifeLeft <= 30) ? Palette.Warn : Palette.Ok);

	public bool HasLife => LifeLeft.HasValue;

	public string Header => Kind + "  •  " + Fmt.Bytes(Size) + ((Firmware.Length > 0) ? ("  •  firmware " + Firmware) : "");

	public string ProblemsText => string.Join("\n", Problems.Select((string p) => "• " + p));

	public bool HasProblems => Problems.Count > 0;

	public string StatsText
	{
		get
		{
			List<string> l = new List<string>();
			if (TempC.HasValue)
			{
				l.Add("Temperatura: " + TempC + " °C" + ((TempMaxC > 0) ? (" (massima registrata " + TempMaxC + " °C)") : ""));
			}
			if (TbWritten.HasValue)
			{
				l.Add($"Dati scritti in tutta la vita: {TbWritten:0.0#} TB  •  letti: {TbRead:0.0#} TB");
			}
			if (PowerOnHours.HasValue)
			{
				l.Add($"Ore di accensione: {PowerOnHours:N0} (circa {PowerOnHours / 24.0 / 365.0:0.0} anni di funzionamento)");
			}
			if (PowerCycles.HasValue)
			{
				l.Add($"Accensioni: {PowerCycles:N0}" + (UnsafeShutdowns.HasValue ? $"  •  spegnimenti non sicuri: {UnsafeShutdowns:N0}" : ""));
			}
			if (AvailableSpare.HasValue)
			{
				l.Add($"Celle di riserva disponibili: {AvailableSpare}% (minimo {SpareThreshold}%)");
			}
			if (MediaErrors.HasValue)
			{
				l.Add($"Errori dei dati: {MediaErrors:N0}");
			}
			else if (ReadErrors.HasValue || WriteErrors.HasValue)
			{
				l.Add($"Errori di lettura non corretti: {ReadErrors ?? 0:N0}  •  di scrittura: {WriteErrors ?? 0:N0}");
			}
			if (l.Count == 0)
			{
				l.Add(IsAdmin ? "Questo disco non fornisce dati dettagliati (succede con molti dischi USB e alcuni HDD)." : "Per leggere i dati di salute servono i permessi di amministratore: riapri TurboPC come amministratore.");
			}
			return string.Join("\n", l);
		}
	}
}

public static class DiskHealth
{
	public static async Task<List<DiskHealthReport>> CheckAsync()
	{
		JsonElement? root = await DriverManager.PsJsonAsync("$r=@(Get-PhysicalDisk | ForEach-Object { $pd=$_; $c=$null; try { $c=$pd | Get-StorageReliabilityCounter -ErrorAction Stop } catch {}; [pscustomobject]@{ Num=[int]$pd.DeviceId; Name=([string]$pd.FriendlyName).Trim(); Media=[string]$pd.MediaType; Bus=[string]$pd.BusType; Size=[int64]$pd.Size; Health=[string]$pd.HealthStatus; Fw=([string]$pd.FirmwareVersion).Trim(); Temp=$(if($c){[int]$c.Temperature}else{-1}); TempMax=$(if($c){[int]$c.TemperatureMax}else{-1}); Wear=$(if($c){[int]$c.Wear}else{-1}); Hours=$(if($c -and $c.PowerOnHours){[int64]$c.PowerOnHours}else{-1}); Cycles=$(if($c -and $c.StartStopCycleCount){[int64]$c.StartStopCycleCount}else{-1}); RErr=$(if($c -and $c.ReadErrorsUncorrected -ne $null){[int64]$c.ReadErrorsUncorrected}else{-1}); WErr=$(if($c -and $c.WriteErrorsUncorrected -ne $null){[int64]$c.WriteErrorsUncorrected}else{-1}) } }); ConvertTo-Json -InputObject $r -Compress | Out-File -Encoding utf8 $out");
		List<DiskHealthReport> list = new List<DiskHealthReport>();
		if (root == null || root.Value.ValueKind != JsonValueKind.Array)
		{
			return list;
		}
		foreach (JsonElement e in root.Value.EnumerateArray())
		{
			long L(string n)
			{
				return (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number) ? v.GetInt64() : -1;
			}
			string S(string n)
			{
				return (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String) ? (v.GetString() ?? "") : "";
			}
			string bus = S("Bus");
			string media = S("Media");
			DiskInfo kindHelper = new DiskInfo { Bus = bus, Media = media };
			DiskHealthReport r = new DiskHealthReport
			{
				Number = (int)L("Num"),
				Name = S("Name"),
				Kind = kindHelper.Kind,
				Size = L("Size"),
				Health = S("Health"),
				Firmware = S("Fw")
			};
			if (L("Temp") > 0)
			{
				r.TempC = (int)L("Temp");
			}
			if (L("TempMax") > 0)
			{
				r.TempMaxC = (int)L("TempMax");
			}
			if (L("Wear") >= 0 && (L("Hours") > 0 || L("Temp") > 0))
			{
				r.LifeLeft = Math.Max(0, 100 - (int)L("Wear"));
			}
			if (L("Hours") > 0)
			{
				r.PowerOnHours = L("Hours");
			}
			if (L("Cycles") > 0)
			{
				r.PowerCycles = L("Cycles");
			}
			if (L("RErr") >= 0)
			{
				r.ReadErrors = L("RErr");
			}
			if (L("WErr") >= 0)
			{
				r.WriteErrors = L("WErr");
			}
			if (bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase) || bus.Equals("USB", StringComparison.OrdinalIgnoreCase))
			{
				TryReadNvme(r);
			}
			Evaluate(r);
			list.Add(r);
		}
		return list.OrderBy((DiskHealthReport d) => d.Number).ToList();
	}

	private static void Evaluate(DiskHealthReport r)
	{
		if (r.Health == "Unhealthy")
		{
			r.Level = 2;
			r.Problems.Add("Windows segnala il disco come GUASTO: copia subito i tuoi dati su un altro disco.");
		}
		else if (r.Health == "Warning")
		{
			r.Level = Math.Max(r.Level, 1);
			r.Problems.Add("Windows segnala un avviso sullo stato del disco: fai una copia di sicurezza dei dati importanti.");
		}
		if ((r.CriticalWarning & 0x01) != 0 || (r.AvailableSpare.HasValue && r.SpareThreshold.HasValue && r.AvailableSpare < r.SpareThreshold))
		{
			r.Level = 2;
			r.Problems.Add("Le celle di riserva dell'SSD sono quasi finite: il disco è a fine vita.");
		}
		if ((r.CriticalWarning & 0x04) != 0)
		{
			r.Level = 2;
			r.Problems.Add("Il controller segnala che l'affidabilità del disco è degradata.");
		}
		if ((r.CriticalWarning & 0x08) != 0)
		{
			r.Level = 2;
			r.Problems.Add("Il disco è passato in sola lettura per proteggere i dati: va sostituito.");
		}
		if ((r.CriticalWarning & 0x02) != 0 || r.TempC >= 70)
		{
			r.Level = Math.Max(r.Level, 1);
			r.Problems.Add($"Temperatura alta ({r.TempC} °C): l'SSD rallenta per proteggersi. Controlla la ventilazione o aggiungi un dissipatore.");
		}
		if (r.LifeLeft <= 10)
		{
			r.Level = 2;
			r.Problems.Add($"Vita residua solo {r.LifeLeft}%: pianifica la sostituzione.");
		}
		else if (r.LifeLeft <= 30)
		{
			r.Level = Math.Max(r.Level, 1);
			r.Problems.Add($"Vita residua {r.LifeLeft}%: il disco è usurato, tienilo d'occhio.");
		}
		if (r.MediaErrors > 0 || r.ReadErrors > 0 || r.WriteErrors > 0)
		{
			r.Level = Math.Max(r.Level, 1);
			r.Problems.Add("Il disco ha registrato errori sui dati: fai una copia di sicurezza ed esegui il controllo del disco.");
		}
		if (r.UnsafeShutdowns > 0 && r.PowerCycles > 0 && r.UnsafeShutdowns * 10 > r.PowerCycles)
		{
			r.Level = Math.Max(r.Level, 1);
			r.Problems.Add($"Il disco ha perso corrente senza preavviso {r.UnsafeShutdowns:N0} volte su {r.PowerCycles:N0} accensioni. In parte è normale (molti SSD contano anche sospensione e «avvio rapido» di Windows), ma insieme agli spegnimenti improvvisi può indicare problemi di alimentazione: un'interruzione durante la scrittura può rovinare i dati.");
		}
	}

	// Temperatura attuale di un SSD NVMe (letta dal controller, veloce: si può chiamare spesso).
	// Null per dischi SATA/HDD o se il disco non risponde.
	public static int? ReadNvmeTemp(int diskNumber)
	{
		DiskHealthReport r = new DiskHealthReport { Number = diskNumber };
		TryReadNvme(r);
		return r.HasNvmeLog ? r.TempC : null;
	}

	private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] inBuf, int inSize, byte[] outBuf, int outSize, out int returned, IntPtr overlapped);

	private static void TryReadNvme(DiskHealthReport r)
	{
		try
		{
			SafeFileHandle h = CreateFile("\\\\.\\PhysicalDrive" + r.Number, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
			if (h.IsInvalid)
			{
				h.Dispose();
				h = CreateFile("\\\\.\\PhysicalDrive" + r.Number, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
			}
			using (h)
			{
			if (h.IsInvalid)
			{
				return;
			}
			const int dataLen = 512;
			const int protoLen = 40;
			byte[] buf = new byte[8 + protoLen + dataLen];
			BitConverter.GetBytes(50).CopyTo(buf, 0);
			BitConverter.GetBytes(0).CopyTo(buf, 4);
			BitConverter.GetBytes(3).CopyTo(buf, 8);
			BitConverter.GetBytes(2).CopyTo(buf, 12);
			BitConverter.GetBytes(2).CopyTo(buf, 16);
			BitConverter.GetBytes(0).CopyTo(buf, 20);
			BitConverter.GetBytes(protoLen).CopyTo(buf, 24);
			BitConverter.GetBytes(dataLen).CopyTo(buf, 28);
			byte[] outBuf = new byte[buf.Length];
			if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, buf, buf.Length, outBuf, outBuf.Length, out int got, IntPtr.Zero) || got < 48 + 192)
			{
				return;
			}
			int offset = BitConverter.ToInt32(outBuf, 8 + 16);
			int length = BitConverter.ToInt32(outBuf, 8 + 20);
			int d = 8 + offset;
			if (length < 192 || d + 192 > got)
			{
				return;
			}
			double U128(int at)
			{
				return BitConverter.ToUInt64(outBuf, d + at) + BitConverter.ToUInt64(outBuf, d + at + 8) * 18446744073709551616.0;
			}
			r.HasNvmeLog = true;
			r.CriticalWarning = outBuf[d];
			int kelvin = BitConverter.ToUInt16(outBuf, d + 1);
			if (kelvin > 200)
			{
				r.TempC = kelvin - 273;
			}
			r.AvailableSpare = outBuf[d + 3];
			r.SpareThreshold = outBuf[d + 4];
			r.LifeLeft = Math.Max(0, 100 - outBuf[d + 5]);
			r.TbRead = U128(32) * 512000.0 / 1e12;
			r.TbWritten = U128(48) * 512000.0 / 1e12;
			r.PowerCycles = (long)U128(112);
			r.PowerOnHours = (long)U128(128);
			r.UnsafeShutdowns = (long)U128(144);
			r.MediaErrors = (long)U128(160);
			}
		}
		catch
		{
		}
	}
}
