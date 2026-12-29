using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TurboPC.Core;

/// <summary>Scatta la fotografia del PC: sola lettura, niente numeri di serie e niente dati personali.</summary>
public static class SnapshotReader
{
	private static readonly string[] DriverClasses = { "DISPLAY", "SYSTEM", "HDC", "SCSIADAPTER", "NET", "MEDIA", "FIRMWARE" };

	public static async Task<MachineSnapshot> TakeAsync(string label = "")
	{
		HardwareSpecs? hw = null;
		try
		{
			hw = await HardwareInfo.LoadAsync();
		}
		catch
		{
		}
		return await Task.Run(() => Build(label, hw));
	}

	private static MachineSnapshot Build(string label, HardwareSpecs? hw)
	{
		var s = new MachineSnapshot { Date = DateTime.Now, Label = label, BootTime = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64) };
		void Add(string group, string key, string name, Func<string?> read)
		{
			string? v = null;
			try
			{
				v = read()?.Trim();
			}
			catch
			{
			}
			s.Facts.Add(new SnapshotFact { Group = group, Key = key, Name = name, Value = string.IsNullOrEmpty(v) ? null : v });
		}
		PcIdentity pc = DriverManager.Identity();
		Add(MachineSnapshot.Hardware, "cpu", "Processore", () => SystemInfo.CpuName);
		Add(MachineSnapshot.Hardware, "cpu_threads", "Thread del processore", () => Environment.ProcessorCount.ToString());
		Add(MachineSnapshot.Hardware, "board", "PC / scheda madre", () => (DriverManager.Brand(pc.Manufacturer) + " " + pc.Model).Trim());
		Add(MachineSnapshot.Hardware, "bios", "BIOS", () => pc.Bios.Length == 0 ? null : pc.Bios + (pc.BiosDate is DateTime d ? " del " + d.ToString("dd/MM/yyyy") : ""));
		Add(MachineSnapshot.Hardware, "ram", "RAM", () => hw == null || hw.Ram.Count == 0 ? null : hw.RamSpec.Replace("\n", " • "));
		Add(MachineSnapshot.Hardware, "gpu", "Schede video", () => string.Join(", ", GpuMonitor.Adapters.Select((GpuAdapter a) => a.ShortName).Distinct().OrderBy((string n) => n, StringComparer.Ordinal)));
		Add(MachineSnapshot.Hardware, "disks", "Dischi interni", () => hw == null || hw.Disks.Count == 0 ? null : string.Join(", ", hw.Disks.Where((DiskInfo d) => !d.Bus.Equals("USB", StringComparison.OrdinalIgnoreCase)).Select((DiskInfo d) => d.Name).OrderBy((string n) => n, StringComparer.Ordinal)));

		Add(MachineSnapshot.Windows, "os", "Edizione", () => SystemInfo.OsName);
		Add(MachineSnapshot.Windows, "build", "Versione di Windows", SystemFacts.WindowsBuild);

		List<PnpDriver>? devices = DeviceInventory.Present();
		if (devices == null)
		{
			Add(MachineSnapshot.Drivers, "drivers", "Elenco dei driver", () => null);
		}
		else
		{
			foreach (DriverGroup g in DeviceInventory.Group(devices.Where((PnpDriver d) => !d.IsVirtual && !d.IsRemovable && DriverClasses.Contains(d.Class))))
			{
				string name = g.ClassLabel + " – " + (g.Name.StartsWith(g.Provider, StringComparison.OrdinalIgnoreCase) && g.Count > 1 ? g.Provider : g.Name);
				Add(MachineSnapshot.Drivers, "drv:" + g.Key, name, () => FriendlyVersion(g));
			}
		}

		Add(MachineSnapshot.Settings, "hags", "Pianificazione GPU con accelerazione hardware", () => RegUtil.Get(RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers", "HwSchMode") switch { 2 => "attiva", 1 => "disattivata", null => "predefinita di Windows", object o => o.ToString() });
		Add(MachineSnapshot.Settings, "gamemode", "Modalità gioco di Windows", () => RegUtil.Get(RegistryHive.CurrentUser, "Software\\Microsoft\\GameBar", "AutoGameModeEnabled") switch { 0 => "disattivata", 1 => "attiva", null => "predefinita di Windows", object o => o.ToString() });
		Add(MachineSnapshot.Settings, "hvci", "Integrità della memoria (impostazione)", () => RegUtil.Get(RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\DeviceGuard\\Scenarios\\HypervisorEnforcedCodeIntegrity", "Enabled") switch { 1 => "attiva", 0 => "disattivata", null => "predefinita di Windows", object o => o.ToString() });
		Add(MachineSnapshot.Settings, "display", "Schermo principale", () => Display.ForWindow(0) is Display.Info i ? i.Width + "×" + i.Height + " a " + i.RefreshHz + " Hz" : null);
		return s;
	}

	/// <summary>Per NVIDIA la versione conosciuta da tutti (621.47) insieme a quella di Windows.</summary>
	public static string FriendlyVersion(DriverGroup g) =>
		g.Class == "DISPLAY" && g.Provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) && UpdateCenter.NvidiaVersion(g.Version) is string v ? v + " (" + g.Version + ")" : g.Version;
}
