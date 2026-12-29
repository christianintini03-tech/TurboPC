using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using Microsoft.Win32;

namespace TurboPC.Core;

public record PcIdentity(string Manufacturer, string Model, string Bios, DateTime? BiosDate);

public static class DriverManager
{
	private static readonly Dictionary<string, string> Classes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["DISPLAY"] = "Scheda video",
		["NET"] = "Rete e Wi-Fi",
		["MEDIA"] = "Audio",
		["BLUETOOTH"] = "Bluetooth",
		["HDC"] = "Controller dischi",
		["SCSIADAPTER"] = "Controller dischi",
		["SYSTEM"] = "Chipset e scheda madre",
		["FIRMWARE"] = "Firmware / BIOS",
		["CAMERA"] = "Fotocamera",
		["IMAGE"] = "Fotocamera / scanner",
		["BIOMETRIC"] = "Lettore impronte / Windows Hello",
		["USB"] = "USB",
		["HIDCLASS"] = "Periferiche (tastiera, mouse, touchpad)",
		["PRINTER"] = "Stampanti",
		["MONITOR"] = "Monitor",
		["OTHERHARDWARE"] = "Altro hardware",
		["NETWORKING"] = "Rete e Wi-Fi",
		["VIDEO"] = "Scheda video",
		["SOUND"] = "Audio",
		["STORAGE"] = "Controller dischi",
		["MOTHERBOARD"] = "Chipset e scheda madre"
	};

	public static bool IsKnownClass(string cls) => Classes.ContainsKey(cls);

	public static string ClassLabel(string cls)
	{
		return Classes.GetValueOrDefault(cls ?? "", cls ?? "Altro");
	}

	public static PcIdentity Identity()
	{
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			string man = ((k?.GetValue("SystemManufacturer") as string) ?? "").Trim();
			string model = ((k?.GetValue("SystemProductName") as string) ?? "").Trim();
			string board = (((k?.GetValue("BaseBoardManufacturer") as string) ?? "") + " " + ((k?.GetValue("BaseBoardProduct") as string) ?? "")).Trim();
			if (IsPlaceholder(man) || IsPlaceholder(model))
			{
				man = ((k?.GetValue("BaseBoardManufacturer") as string) ?? man).Trim();
				model = ((k?.GetValue("BaseBoardProduct") as string) ?? "").Trim();
			}
			DateTime? date = null;
			if (DateTime.TryParseExact((k?.GetValue("BIOSReleaseDate") as string) ?? "", "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
			{
				date = d;
			}
			return new PcIdentity(man, model, ((k?.GetValue("BIOSVersion") as string) ?? "").Trim(), date);
		}
		catch
		{
			return new PcIdentity("", "", "", null);
		}
	}

	public static string Brand(string m)
	{
		if (m.StartsWith("ASUSTeK", StringComparison.OrdinalIgnoreCase))
		{
			return "ASUS";
		}
		if (m.StartsWith("Micro-Star", StringComparison.OrdinalIgnoreCase))
		{
			return "MSI";
		}
		return m.Replace(" Inc.", "").Replace(" INC.", "").Replace(" COMPUTER", "").Replace(" Corporation", "").Trim();
	}

	private static bool IsPlaceholder(string s)
	{
		return s.Length == 0 || s.Contains("To Be Filled", StringComparison.OrdinalIgnoreCase) || s.Contains("System Product", StringComparison.OrdinalIgnoreCase) || s.Contains("System manufacturer", StringComparison.OrdinalIgnoreCase) || s.Equals("Default string", StringComparison.OrdinalIgnoreCase);
	}

	internal static async Task<JsonElement?> PsJsonAsync(string script, Action<string>? log = null)
	{
		string tmp = Path.Combine(Path.GetTempPath(), "turbopc-" + Guid.NewGuid().ToString("N") + ".json");
		try
		{
			string full = "$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; $out='" + tmp.Replace("'", "''") + "'; " + script;
			await RunPsUtf8(full, log);
			if (!File.Exists(tmp))
			{
				return null;
			}
			using JsonDocument doc = JsonDocument.Parse(await File.ReadAllTextAsync(tmp, Encoding.UTF8));
			return doc.RootElement.Clone();
		}
		finally
		{
			try
			{
				File.Delete(tmp);
			}
			catch
			{
			}
		}
	}

	internal static Task<(int ExitCode, string Output)> RunPsUtf8(string script, Action<string>? log)
	{
		string s = "$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " + script;
		string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(s));
		return Cmd.RunAsync("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, log, Encoding.UTF8);
	}

	public static List<ActionItem> VendorTools(PcIdentity pc)
	{
		List<ActionItem> list = new List<ActionItem>();
		HashSet<string> vendors = new HashSet<string>(GpuMonitor.Adapters.Select((GpuAdapter a) => a.Vendor).Where((string v) => v.Length > 0));
		string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		if (vendors.Contains("NVIDIA"))
		{
			string app = Path.Combine(pf, "NVIDIA Corporation", "NVIDIA App", "CEF", "NVIDIA App.exe");
			list.Add(File.Exists(app) ? Tool("", "NVIDIA App", "Scheda video NVIDIA: apri NVIDIA App › Driver per scaricare e installare l'ultimo driver Game Ready o Studio.", "Apri NVIDIA App", app) : Tool("", "Driver NVIDIA", "Scheda video NVIDIA: scarica NVIDIA App, che avvisa e installa da sola i nuovi driver.", "Scarica NVIDIA App", "https://www.nvidia.com/it-it/software/nvidia-app/"));
		}
		if (vendors.Contains("AMD"))
		{
			string app = Path.Combine(pf, "AMD", "CNext", "CNext", "RadeonSoftware.exe");
			list.Add(File.Exists(app) ? Tool("", "AMD Software: Adrenalin", "Grafica AMD Radeon: apri AMD Software › Driver e software per controllare gli aggiornamenti (anche del chipset).", "Apri AMD Software", app) : Tool("", "Driver AMD", "Grafica o chipset AMD: lo strumento ufficiale rileva automaticamente cosa aggiornare.", "Sito driver AMD", "https://www.amd.com/it/support/download/drivers.html"));
		}
		if (vendors.Contains("Intel") || SystemInfo.CpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase))
		{
			list.Add(Tool("", "Intel Driver & Support Assistant", "Processore, grafica, Wi-Fi o Bluetooth Intel: lo strumento ufficiale trova e installa i driver aggiornati.", "Apri Intel DSA", "https://www.intel.it/content/www/it/it/support/detect.html"));
		}
		else if (SystemInfo.CpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase) && !vendors.Contains("AMD"))
		{
			list.Add(Tool("", "Chipset AMD", "Processore AMD: scarica i driver del chipset dal sito ufficiale.", "Sito driver AMD", "https://www.amd.com/it/support/download/drivers.html"));
		}
		(string Name, string Url)? oem = OemSupport(pc.Manufacturer);
		string model = (pc.Model.Length > 0) ? pc.Model : "il tuo PC";
		if (oem.HasValue)
		{
			list.Add(Tool("", "Supporto " + oem.Value.Name, $"Driver e BIOS specifici per {model}: chipset, audio, rete e aggiornamenti del BIOS sono spesso disponibili solo qui.", "Sito " + oem.Value.Name, oem.Value.Url));
		}
		if (pc.Model.Length > 0)
		{
			list.Add(Tool("", "Cerca driver e BIOS per il tuo modello", $"Cerca online la pagina dei driver di «{Brand(pc.Manufacturer)} {pc.Model}».", "Cerca online", "https://www.bing.com/search?q=" + Uri.EscapeDataString(("driver BIOS " + Brand(pc.Manufacturer) + " " + pc.Model).Trim())));
		}
		list.Add(Tool("\uE777", "Windows Update", "La pagina di Windows con gli aggiornamenti di sistema, le pause e la cronologia.", "Apri", "ms-settings:windowsupdate"));
		list.Add(Tool("", "Aggiornamenti facoltativi di Windows", "Pagina di Windows Update con i driver aggiuntivi proposti da Microsoft.", "Apri", "ms-settings:windowsupdate-optionalupdates"));
		list.Add(Tool("", "Gestione dispositivi", "Elenco di tutti i dispositivi: un triangolo giallo indica un driver mancante o con problemi.", "Apri", "devmgmt.msc"));
		return list;
	}

	/// <summary>Pagina di supporto ufficiale di chi ha fatto il PC o la scheda madre.</summary>
	public static (string Name, string Url)? OemSupport(string manufacturer)
	{
		string m = manufacturer.ToLowerInvariant();
		return m switch
		{
			_ when m.Contains("lenovo") => ("Lenovo", "https://pcsupport.lenovo.com/it/it/"),
			_ when m.Contains("dell") || m.Contains("alienware") => ("Dell", "https://www.dell.com/support/home/it-it"),
			_ when m.Contains("hp") || m.Contains("hewlett") => ("HP", "https://support.hp.com/it-it/drivers"),
			_ when m.Contains("asus") => ("ASUS", "https://www.asus.com/it/support/download-center/"),
			_ when m.Contains("acer") => ("Acer", "https://www.acer.com/it-it/support/drivers-and-manuals"),
			_ when m.Contains("micro-star") || m.Contains("msi") => ("MSI", "https://it.msi.com/support/download"),
			_ when m.Contains("gigabyte") || m.Contains("aorus") => ("Gigabyte", "https://www.gigabyte.com/it/Support"),
			_ when m.Contains("asrock") => ("ASRock", "https://www.asrock.com/support/index.it.asp"),
			_ when m.Contains("microsoft") => ("Microsoft Surface", "https://support.microsoft.com/it-it/surface/download-drivers-and-firmware-for-surface-09bb2e09-2a4b-cb69-0951-078a7739e120"),
			_ when m.Contains("samsung") => ("Samsung", "https://www.samsung.com/it/support/"),
			_ when m.Contains("medion") => ("Medion", "https://www.medion.com/it/service/start/"),
			_ => null,
		};
	}

	private static ActionItem Tool(string icon, string title, string what, string button, string target)
	{
		return new ActionItem
		{
			Icon = icon,
			Title = title,
			WhatItDoes = what,
			ButtonText = button,
			IsQuick = true,
			Run = ActionCatalog.Open(target)
		};
	}
}
