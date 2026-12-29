using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;

namespace TurboPC.Core;

public class RamModule
{
	public long Size { get; init; }

	public int Speed { get; init; }

	public int Type { get; init; }

	public string Maker { get; init; } = "";

	public string Part { get; init; } = "";
}

public class VolumeInfo
{
	public string Letter { get; init; } = "";

	public string Label { get; init; } = "";

	public long Size { get; init; }

	public long Free { get; init; }

	public double UsedPercent => (Size > 0) ? (100.0 * (Size - Free) / Size) : 0.0;

	public string Title => Letter + ":" + ((Label.Length > 0) ? ("  " + Label) : "");

	public string Text => Fmt.Bytes(Free) + " liberi di " + Fmt.Bytes(Size);

	public Brush BarBrush => (Size > 0 && Free * 100 / Size < 10) ? Palette.Danger : ((Size > 0 && Free * 100 / Size < 20) ? Palette.Warn : Palette.Accent);
}

public class DiskInfo : System.ComponentModel.INotifyPropertyChanged
{
	private int? _liveTemp;

	public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

	// Temperatura letta in tempo reale (solo SSD NVMe), aggiornata dalla Home.
	public int? LiveTemp
	{
		get => _liveTemp;
		set
		{
			if (_liveTemp != value)
			{
				_liveTemp = value;
				foreach (string n in new string[] { "LiveTemp", "LiveTempText", "LiveTempBrush", "HasLiveTemp", "Extra" })
				{
					PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(n));
				}
			}
		}
	}

	public bool HasLiveTemp => _liveTemp.HasValue;

	public string LiveTempText => _liveTemp.HasValue ? (_liveTemp + " °C" + ((_liveTemp >= SsdHotC) ? " • caldo" : "")) : "";

	public Brush LiveTempBrush => (_liveTemp >= SsdHotC + 10) ? Palette.Danger : ((_liveTemp >= SsdHotC) ? Palette.Warn : Palette.Ok);

	// Oltre questa temperatura molti SSD NVMe iniziano a rallentare per proteggersi.
	public const int SsdHotC = 70;

	public int Number { get; init; }

	public string Name { get; init; } = "";

	public string Media { get; init; } = "";

	public string Bus { get; init; } = "";

	public long Size { get; init; }

	public string Health { get; init; } = "";

	public int Temp { get; init; }

	public int Wear { get; init; }

	public int Hours { get; init; }

	public bool IsSystem { get; init; }

	public List<VolumeInfo> Volumes { get; init; } = new List<VolumeInfo>();

	public string Kind
	{
		get
		{
			if (Bus.Equals("USB", StringComparison.OrdinalIgnoreCase))
			{
				return "Disco USB";
			}
			if (Bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase))
			{
				return "SSD NVMe";
			}
			if (Media.Equals("SSD", StringComparison.OrdinalIgnoreCase))
			{
				return "SSD " + Bus;
			}
			if (Media.Equals("HDD", StringComparison.OrdinalIgnoreCase))
			{
				return "Disco meccanico (HDD)";
			}
			return Bus;
		}
	}

	public string HealthText => Health switch
	{
		"Healthy" => "Salute: buona",
		"Warning" => "Salute: ATTENZIONE",
		"Unhealthy" => "Salute: GUASTO",
		_ => (Health.Length > 0) ? ("Salute: " + Health) : "",
	};

	public Brush HealthBrush => Health switch
	{
		"Healthy" => Palette.Ok,
		"Warning" => Palette.Warn,
		"Unhealthy" => Palette.Danger,
		_ => Palette.Accent,
	};

	public string Header => Kind + "  •  " + Fmt.Bytes(Size) + (IsSystem ? "  •  disco di Windows" : "");

	public string Extra
	{
		get
		{
			List<string> p = new List<string>();
			if (Temp > 0 && !_liveTemp.HasValue)
			{
				p.Add(Temp + " °C");
			}
			if (Wear > 0 || ((Temp > 0 || Hours > 0) && (Media.Equals("SSD", StringComparison.OrdinalIgnoreCase) || Bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase))))
			{
				p.Add("usura " + Wear + "%");
			}
			if (Hours > 0)
			{
				p.Add(((Hours >= 24) ? $"{Hours:N0} ore di accensione" : $"{Hours} ore di accensione"));
			}
			return string.Join("  •  ", p);
		}
	}
}

public class HardwareSpecs
{
	public List<RamModule> Ram { get; init; } = new List<RamModule>();

	public int Slots { get; init; }

	public string CpuName { get; init; } = "";

	public int Cores { get; init; }

	public int Threads { get; init; }

	public int MaxMhz { get; init; }

	public int L3Kb { get; init; }

	public string Socket { get; init; } = "";

	public List<DiskInfo> Disks { get; init; } = new List<DiskInfo>();

	public static string RamType(int t)
	{
		return t switch
		{
			20 => "DDR",
			21 => "DDR2",
			24 => "DDR3",
			26 => "DDR4",
			29 => "LPDDR3",
			30 => "LPDDR4",
			34 => "DDR5",
			35 => "LPDDR5",
			_ => "",
		};
	}

	public string RamSpec
	{
		get
		{
			if (Ram.Count == 0)
			{
				return "";
			}
			List<string> lines = new List<string>();
			RamModule first = Ram[0];
			string type = RamType(first.Type);
			int speed = Ram.Min((RamModule r) => r.Speed);
			lines.Add(string.Join(" • ", new string[] { type, (speed > 0) ? (speed + " MT/s") : "" }.Where((string s) => s.Length > 0)));
			string mods = string.Join(" + ", Ram.GroupBy((RamModule r) => r.Size).Select((IGrouping<long, RamModule> g) => ((g.Count() > 1) ? (g.Count() + " × ") : "") + Fmt.Bytes(g.Key)));
			lines.Add(mods + ((Slots > 0) ? $" ({Ram.Count} slot su {Slots})" : ""));
			string maker = Ram.Select((RamModule r) => Maker(r)).FirstOrDefault((string m) => m.Length > 0) ?? "";
			if (maker.Length > 0)
			{
				lines.Add(maker);
			}
			return string.Join("\n", lines.Where((string l) => l.Length > 0));
		}
	}

	private static string Maker(RamModule r)
	{
		string m = r.Maker.Trim();
		if (Regex.IsMatch(m, "^(0x)?[0-9A-Fa-f]{4,}$") || m.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
		{
			m = "";
		}
		string part = r.Part.Trim();
		if (part.StartsWith("F4-") || part.StartsWith("F5-"))
		{
			m = "G.Skill";
		}
		else if (part.StartsWith("CM") && m.Length == 0)
		{
			m = "Corsair";
		}
		else if (part.StartsWith("KF") || part.StartsWith("KVR"))
		{
			m = "Kingston";
		}
		return (m + " " + part).Trim();
	}

	public string CpuShortName => Regex.Replace(CpuName.Replace("(R)", "").Replace("(TM)", "").Replace(" Processor", "").Replace("AMD ", "").Replace("Intel ", "").Replace(" CPU", ""), "\\s+\\d+-Core|\\s+@.*$", "").Trim();

	public string CpuSpec
	{
		get
		{
			List<string> lines = new List<string> { CpuShortName };
			if (Cores > 0)
			{
				lines.Add($"{Cores} core • {Threads} thread");
			}
			List<string> l3 = new List<string>();
			if (MaxMhz > 0)
			{
				l3.Add("base " + (MaxMhz / 1000.0).ToString("0.0#") + " GHz");
			}
			if (L3Kb > 0)
			{
				l3.Add("cache L3 " + ((L3Kb >= 1024) ? ((L3Kb / 1024) + " MB") : (L3Kb + " KB")));
			}
			if (l3.Count > 0)
			{
				lines.Add(string.Join(" • ", l3));
			}
			return string.Join("\n", lines);
		}
	}
}

public static class HardwareInfo
{
	private static HardwareSpecs? _cache;

	/// <summary>L'ultima lettura, se c'è già stata: non avvia niente.</summary>
	public static HardwareSpecs? Cached => _cache;

	public static async Task<HardwareSpecs> LoadAsync(bool refresh = false)
	{
		if (_cache != null && !refresh)
		{
			return _cache;
		}
		const string script = "$m=@(Get-CimInstance Win32_PhysicalMemory | ForEach-Object { [pscustomobject]@{ Size=[int64]$_.Capacity; Speed=[int]$(if($_.ConfiguredClockSpeed){$_.ConfiguredClockSpeed}else{$_.Speed}); Type=[int]$_.SMBIOSMemoryType; Man=[string]$_.Manufacturer; Part=([string]$_.PartNumber).Trim() } }); "
			+ "$slots=0; try { $slots=[int](Get-CimInstance Win32_PhysicalMemoryArray | Measure-Object -Property MemoryDevices -Sum).Sum } catch {}; "
			+ "$p=Get-CimInstance Win32_Processor | Select-Object -First 1; $cpu=[pscustomobject]@{ Name=([string]$p.Name).Trim(); Cores=[int]$p.NumberOfCores; Threads=[int]$p.NumberOfLogicalProcessors; Max=[int]$p.MaxClockSpeed; L3=[int]$p.L3CacheSize; Socket=[string]$p.SocketDesignation }; "
			+ "$sysDisk=-1; try { $sysDisk=[int](Get-Partition -DriveLetter $env:SystemDrive.Substring(0,1) -ErrorAction Stop).DiskNumber } catch {}; "
			+ "$d=@(Get-PhysicalDisk | ForEach-Object { $pd=$_; $r=$null; try { $r=$pd | Get-StorageReliabilityCounter -ErrorAction Stop } catch {}; $vols=@(); try { $vols=@(Get-Partition -DiskNumber ([int]$pd.DeviceId) -ErrorAction Stop | Where-Object { $_.DriveLetter } | ForEach-Object { $v=$_ | Get-Volume -ErrorAction SilentlyContinue; [pscustomobject]@{ Letter=[string]$_.DriveLetter; Label=[string]$v.FileSystemLabel; Size=[int64]$v.Size; Free=[int64]$v.SizeRemaining } }) } catch {}; "
			+ "[pscustomobject]@{ Num=[int]$pd.DeviceId; Name=[string]$pd.FriendlyName; Media=[string]$pd.MediaType; Bus=[string]$pd.BusType; Size=[int64]$pd.Size; Health=[string]$pd.HealthStatus; Temp=$(if($r -and $r.Temperature){[int]$r.Temperature}else{0}); Wear=$(if($r -and $r.Wear){[int]$r.Wear}else{0}); Hours=$(if($r -and $r.PowerOnHours){[int]$r.PowerOnHours}else{0}); Vols=$vols } }); "
			+ "ConvertTo-Json -InputObject @{ mem=$m; slots=$slots; cpu=$cpu; disks=$d; sys=$sysDisk } -Depth 6 -Compress | Out-File -Encoding utf8 $out";
		JsonElement? root = await DriverManager.PsJsonAsync(script.Replace("$ErrorActionPreference", ""));
		HardwareSpecs specs = Parse(root);
		_cache = specs;
		return specs;
	}

	private static string S(JsonElement e, string n)
	{
		if (!e.TryGetProperty(n, out var v))
		{
			return "";
		}
		return v.ValueKind switch
		{
			JsonValueKind.String => v.GetString() ?? "",
			JsonValueKind.Number => v.GetRawText(),
			_ => "",
		};
	}

	private static long L(JsonElement e, string n)
	{
		long.TryParse(S(e, n), out var v);
		return v;
	}

	private static IEnumerable<JsonElement> Arr(JsonElement e, string n)
	{
		if (e.TryGetProperty(n, out var v))
		{
			if (v.ValueKind == JsonValueKind.Array)
			{
				return v.EnumerateArray().ToList();
			}
			if (v.ValueKind == JsonValueKind.Object)
			{
				return new JsonElement[] { v };
			}
		}
		return Array.Empty<JsonElement>();
	}

	private static HardwareSpecs Parse(JsonElement? root)
	{
		if (root == null || root.Value.ValueKind != JsonValueKind.Object)
		{
			return new HardwareSpecs { CpuName = SystemInfo.CpuName, Threads = Environment.ProcessorCount };
		}
		JsonElement r = root.Value;
		long sys = L(r, "sys");
		JsonElement cpu = r.TryGetProperty("cpu", out var c) ? c : default;
		bool hasCpu = cpu.ValueKind == JsonValueKind.Object;
		return new HardwareSpecs
		{
			Ram = Arr(r, "mem").Select((JsonElement m) => new RamModule
			{
				Size = L(m, "Size"),
				Speed = (int)L(m, "Speed"),
				Type = (int)L(m, "Type"),
				Maker = S(m, "Man"),
				Part = S(m, "Part")
			}).ToList(),
			Slots = (int)L(r, "slots"),
			CpuName = hasCpu ? S(cpu, "Name") : SystemInfo.CpuName,
			Cores = hasCpu ? (int)L(cpu, "Cores") : 0,
			Threads = hasCpu ? (int)L(cpu, "Threads") : Environment.ProcessorCount,
			MaxMhz = hasCpu ? (int)L(cpu, "Max") : 0,
			L3Kb = hasCpu ? (int)L(cpu, "L3") : 0,
			Socket = hasCpu ? S(cpu, "Socket") : "",
			Disks = Arr(r, "disks").Select((JsonElement d) => new DiskInfo
			{
				Number = (int)L(d, "Num"),
				Name = S(d, "Name").Trim(),
				Media = S(d, "Media"),
				Bus = S(d, "Bus"),
				Size = L(d, "Size"),
				Health = S(d, "Health"),
				Temp = (int)L(d, "Temp"),
				Wear = (int)L(d, "Wear"),
				Hours = (int)L(d, "Hours"),
				IsSystem = L(d, "Num") == sys,
				Volumes = Arr(d, "Vols").Select((JsonElement v) => new VolumeInfo
				{
					Letter = S(v, "Letter"),
					Label = S(v, "Label"),
					Size = L(v, "Size"),
					Free = L(v, "Free")
				}).OrderBy((VolumeInfo v) => v.Letter).ToList()
			}).OrderByDescending((DiskInfo d) => d.IsSystem).ThenBy((DiskInfo d) => d.Number).ToList()
		};
	}
}
