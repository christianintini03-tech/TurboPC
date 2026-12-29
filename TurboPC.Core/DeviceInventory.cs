using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TurboPC.Core;

/// <summary>Un dispositivo presente nel PC con il driver che sta usando.</summary>
public sealed record PnpDriver(string InstanceId, string Name, string Class, string Provider, string Version, DateTime? Date, IReadOnlyList<string> HardwareIds)
{
	public bool IsVirtual => InstanceId.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase) || InstanceId.StartsWith("SWD\\", StringComparison.OrdinalIgnoreCase);

	/// <summary>Collegato a una porta esterna: compare e sparisce senza che il PC cambi davvero.</summary>
	public bool IsRemovable => InstanceId.StartsWith("USB", StringComparison.OrdinalIgnoreCase) || InstanceId.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) || InstanceId.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Più dispositivi con lo stesso driver, riuniti in una riga.</summary>
public sealed record DriverGroup(string Key, string Name, string Class, string Provider, string Version, DateTime? Date, IReadOnlyList<string> HardwareIds, int Count, bool Virtual, bool Removable)
{
	public string ClassLabel => DriverManager.ClassLabel(Class);
}

/// <summary>Dispositivi presenti e driver installati, letti dal registro (sola lettura, senza avviare altri programmi).</summary>
public static class DeviceInventory
{
	private const uint PresentOnly = 0x100; // CM_GETIDLIST_FILTER_PRESENT

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_Device_ID_List_SizeW(out uint len, string? filter, uint flags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_Device_ID_ListW(string? filter, [Out] char[] buffer, uint len, uint flags);

	/// <summary>Classi in cui un solo pacchetto di driver copre molti dispositivi: una riga per produttore.</summary>
	private static readonly HashSet<string> Merged = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SYSTEM", "USB", "HIDCLASS", "HDC", "SCSIADAPTER" };

	private static readonly string[] Order = { "DISPLAY", "SYSTEM", "FIRMWARE", "NET", "MEDIA", "BLUETOOTH", "HDC", "SCSIADAPTER" };

	/// <summary>Null se l'elenco dei dispositivi non si può leggere (diverso da «nessun dispositivo»).</summary>
	public static List<PnpDriver>? Present()
	{
		try
		{
			if (CM_Get_Device_ID_List_SizeW(out uint len, null, PresentOnly) != 0 || len == 0)
			{
				return null;
			}
			char[] buf = new char[len];
			if (CM_Get_Device_ID_ListW(null, buf, len, PresentOnly) != 0)
			{
				return null;
			}
			var list = new List<PnpDriver>();
			foreach (string id in new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries))
			{
				if (Read(id) is PnpDriver d)
				{
					list.Add(d);
				}
			}
			return list;
		}
		catch
		{
			return null;
		}
	}

	private static PnpDriver? Read(string id)
	{
		try
		{
			using RegistryKey? dev = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\" + id);
			if (dev?.GetValue("Driver") is not string driver)
			{
				return null;
			}
			using RegistryKey? cls = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Class\\" + driver);
			using RegistryKey? parent = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Class\\" + driver.Split('\\')[0]);
			string provider = Clean(cls?.GetValue("ProviderName") as string);
			string version = (cls?.GetValue("DriverVersion") as string ?? "").Trim();
			string name = Clean(dev.GetValue("FriendlyName") as string);
			if (name.Length == 0)
			{
				name = Clean(dev.GetValue("DeviceDesc") as string);
			}
			if (version.Length == 0 || name.Length == 0)
			{
				return null;
			}
			var ids = new List<string>();
			ids.AddRange(dev.GetValue("HardwareID") as string[] ?? Array.Empty<string>());
			ids.AddRange(dev.GetValue("CompatibleIDs") as string[] ?? Array.Empty<string>());
			return new PnpDriver(id, name, (parent?.GetValue("Class") as string ?? "").ToUpperInvariant(), provider, version, ParseDate(cls?.GetValue("DriverDate") as string), ids);
		}
		catch
		{
			return null;
		}
	}

	/// <summary>I nomi nel registro possono essere «@oem12.inf,%nome%;Testo vero».</summary>
	public static string Clean(string? s)
	{
		s = (s ?? "").Trim();
		int i = s.LastIndexOf(';');
		return s.StartsWith('@') && i >= 0 ? s.Substring(i + 1).Trim() : s;
	}

	private static DateTime? ParseDate(string? s) =>
		DateTime.TryParseExact(s ?? "", new[] { "M-d-yyyy", "MM-dd-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? d : null;

	/// <summary>I driver dei produttori (non quelli generici Microsoft), riuniti per pacchetto.</summary>
	public static List<DriverGroup> Group(IEnumerable<PnpDriver> devices)
	{
		var list = new List<DriverGroup>();
		foreach (IGrouping<string, PnpDriver> g in devices
			.Where((PnpDriver d) => d.Provider.Length > 0 && !d.Provider.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) && DriverManager.IsKnownClass(d.Class))
			.GroupBy((PnpDriver d) => (d.Class + "|" + d.Provider.TrimEnd('.') + (Merged.Contains(d.Class) ? "" : "|" + d.Name)).ToLowerInvariant()))
		{
			PnpDriver first = g.OrderByDescending((PnpDriver d) => d.Date ?? DateTime.MinValue).ThenBy((PnpDriver d) => d.Name.Length).First();
			// Un produttore può avere più pacchetti (chipset, audio…): versioni diverse nella stessa riga si elencano tutte.
			List<string> versions = g.Select((PnpDriver d) => d.Version).Distinct().OrderBy((string v) => v, StringComparer.Ordinal).ToList();
			bool merged = Merged.Contains(first.Class) && g.Count() > 1;
			list.Add(new DriverGroup(g.Key, merged ? first.Provider + ": " + g.Count() + " componenti" : first.Name, first.Class, first.Provider, string.Join(", ", versions), first.Date, g.SelectMany((PnpDriver d) => d.HardwareIds).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), g.Count(), g.All((PnpDriver d) => d.IsVirtual), g.All((PnpDriver d) => d.IsRemovable)));
		}
		return list.OrderBy((DriverGroup d) => Array.IndexOf(Order, d.Class) is int i && i >= 0 ? i : 99).ThenBy((DriverGroup d) => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
	}
}
