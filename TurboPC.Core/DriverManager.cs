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

public class InstalledDriver
{
	public string Device { get; init; } = "";

	public string ClassLabel { get; init; } = "";

	public string Version { get; init; } = "";

	public DateTime? Date { get; init; }

	public string Provider { get; init; } = "";

	public int Count { get; init; } = 1;

	public int AgeDays => Date.HasValue ? Math.Max(0, (int)(DateTime.Today - Date.Value).TotalDays) : 0;

	public string DeviceText => (Count > 1) ? $"{Device} (+{Count - 1} componenti)" : Device;

	public string AgeText
	{
		get
		{
			if (!Date.HasValue)
			{
				return "";
			}
			int d = AgeDays;
			string ago = (d < 31) ? "questo mese" : ((d < 365) ? $"{d / 30} mesi fa" : ((d < 730) ? "più di 1 anno fa" : $"{d / 365} anni fa"));
			return Date.Value.ToString("dd/MM/yyyy") + "  (" + ago + ")";
		}
	}

	public Brush AgeBrush => (AgeDays > 1095) ? Palette.Warn : Palette.Ok;

	public string Details => "Versione " + Version + ((Provider.Length > 0) ? ("  •  " + Provider) : "");
}

public class DriverUpdate : INotifyPropertyChanged
{
	private bool _selected = true;

	public string Id { get; init; } = "";

	public string Title { get; init; } = "";

	public string ClassLabel { get; init; } = "";

	public DateTime? Date { get; init; }

	public long Size { get; init; }

	/// <summary>ID hardware a cui il driver è destinato (da Windows Update).</summary>
	public string HardwareId { get; init; } = "";

	public bool IsSelected
	{
		get
		{
			return _selected;
		}
		set
		{
			_selected = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsSelected"));
		}
	}

	public string Details => ClassLabel + (Date.HasValue ? ("  •  driver del " + Date.Value.ToString("dd/MM/yyyy")) : "") + ((Size > 0) ? ("  •  " + Fmt.Bytes(Size)) : "");

	public event PropertyChangedEventHandler? PropertyChanged;
}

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

	private static string Str(JsonElement e, string name)
	{
		return (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String) ? (v.GetString() ?? "") : ((e.TryGetProperty(name, out v) && v.ValueKind == JsonValueKind.Number) ? v.GetRawText() : "");
	}

	private static DateTime? Date(JsonElement e, string name)
	{
		return DateTime.TryParseExact(Str(e, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
	}

	public static async Task<List<InstalledDriver>> LoadInstalledAsync()
	{
		string classes = string.Join(",", Classes.Keys.Select((string k) => "'" + k + "'"));
		JsonElement? root = await PsJsonAsync("$c=@(" + classes + "); $r=@(Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceName -and $_.DeviceClass -and ($c -contains $_.DeviceClass) } | ForEach-Object { [pscustomobject]@{ Name=$_.DeviceName; Class=$_.DeviceClass; Ver=$_.DriverVersion; Date=$(if($_.DriverDate){$_.DriverDate.ToString('yyyy-MM-dd')}else{''}); Prov=$_.DriverProviderName } }); ConvertTo-Json -InputObject $r -Compress | Out-File -Encoding utf8 $out");
		List<InstalledDriver> list = new List<InstalledDriver>();
		if (root == null || root.Value.ValueKind != JsonValueKind.Array)
		{
			return list;
		}
		var raw = root.Value.EnumerateArray().Select((JsonElement e) => new
		{
			Name = Str(e, "Name"),
			Class = Str(e, "Class").ToUpperInvariant(),
			Ver = Str(e, "Ver"),
			Date = Date(e, "Date"),
			Prov = Str(e, "Prov")
		}).ToList();
		bool IsGeneric(string prov)
		{
			return prov.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) || prov.Length == 0;
		}
		foreach (var g in raw.Where(r => !IsGeneric(r.Prov)).GroupBy(r => (r.Class == "SYSTEM" || r.Class == "USB" || r.Class == "HIDCLASS" || r.Class == "HDC" || r.Class == "SCSIADAPTER") ? (r.Class + "|" + r.Prov + "|" + r.Ver) : (r.Class + "|" + r.Name + "|" + r.Ver)))
		{
			var first = g.OrderBy(r => r.Name.Length).First();
			if (first.Class is "HIDCLASS" or "USB" && IsGeneric(first.Prov))
			{
				continue;
			}
			list.Add(new InstalledDriver
			{
				Device = (first.Class == "SYSTEM" && g.Count() > 1) ? (first.Prov + " – driver di sistema") : first.Name,
				ClassLabel = ClassLabel(first.Class),
				Version = first.Ver,
				Date = first.Date,
				Provider = first.Prov,
				Count = g.Count()
			});
		}
		string[] order = new string[] { "Scheda video", "Chipset e scheda madre", "Firmware / BIOS", "Rete e Wi-Fi", "Audio", "Bluetooth", "Controller dischi" };
		return list.OrderBy((InstalledDriver d) => (Array.IndexOf(order, d.ClassLabel) is var i && i >= 0) ? i : 99).ThenBy((InstalledDriver d) => d.ClassLabel).ThenBy((InstalledDriver d) => d.Device).ToList();
	}

	private const string WuSearch = "$s=New-Object -ComObject Microsoft.Update.Session; $s.ClientApplicationID='TurboPC'; $se=$s.CreateUpdateSearcher(); $se.ServerSelection=2; $se.Online=$true; $res=$se.Search(\"IsInstalled=0 and Type='Driver' and IsHidden=0\"); ";

	public static async Task<(List<DriverUpdate> Updates, string? Error)> SearchUpdatesAsync()
	{
		try
		{
			JsonElement? root = await PsJsonAsync("try { " + WuSearch + "$r=@(foreach($u in $res.Updates){ [pscustomobject]@{ Id=$u.Identity.UpdateID; Title=$u.Title; Class=[string]$u.DriverClass; Date=$(if($u.DriverVerDate){([datetime]$u.DriverVerDate).ToString('yyyy-MM-dd')}else{''}); Size=[int64]$u.MaxDownloadSize; Hw=[string]$u.DriverHardwareID } }); ConvertTo-Json -InputObject @{ ok=$true; items=$r } -Depth 4 -Compress | Out-File -Encoding utf8 $out } catch { ConvertTo-Json -InputObject @{ ok=$false; err=$_.Exception.Message; code=('0x{0:X8}' -f $_.Exception.HResult) } -Compress | Out-File -Encoding utf8 $out }");
			if (root == null)
			{
				return (new List<DriverUpdate>(), "Windows Update non ha risposto.");
			}
			JsonElement r = root.Value;
			if (!r.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
			{
				string code = Str(r, "code");
				string msg = Str(r, "err").Trim();
				string hint = (code is "0x8024002E" or "0x8024401C" or "0x80244022" or "0x80072EE2" or "0x80072EFD") ? " Controlla la connessione a Internet." : ((code == "0x8024500C" || code == "0x8024402C") ? " Sui PC aziendali l'accesso diretto a Windows Update può essere bloccato dall'IT." : "");
				return (new List<DriverUpdate>(), $"Ricerca non riuscita ({code}).{hint} {msg}".Trim());
			}
			List<DriverUpdate> list = new List<DriverUpdate>();
			if (r.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement e in items.EnumerateArray())
				{
					long.TryParse(Str(e, "Size"), out var size);
					string cls = Str(e, "Class");
					list.Add(new DriverUpdate
					{
						Id = Str(e, "Id"),
						Title = Str(e, "Title"),
						ClassLabel = string.IsNullOrEmpty(cls) ? "Driver" : ClassLabel(cls),
						Date = Date(e, "Date"),
						Size = size,
						HardwareId = Str(e, "Hw")
					});
				}
			}
			return (list, null);
		}
		catch (Exception ex)
		{
			return (new List<DriverUpdate>(), ex.Message);
		}
	}

	public static async Task<bool> InstallAsync(IEnumerable<string> ids, Action<string> log)
	{
		string idList = string.Join(",", ids.Select((string i) => "'" + i.Replace("'", "") + "'"));
		string script = "$ids=@(" + idList + "); try { 'Ricerca degli aggiornamenti scelti…'; " + WuSearch + "$c=New-Object -ComObject Microsoft.Update.UpdateColl; foreach($u in $res.Updates){ if($ids -contains $u.Identity.UpdateID){ if(-not $u.EulaAccepted){ $u.AcceptEula() }; [void]$c.Add($u); '• ' + $u.Title } }; if($c.Count -eq 0){ 'Nessuno degli aggiornamenti scelti è ancora disponibile (forse sono già installati).'; exit 0 }; ''; 'Download in corso (può richiedere qualche minuto)…'; $d=$s.CreateUpdateDownloader(); $d.Updates=$c; [void]$d.Download(); 'Installazione in corso…'; $i=$s.CreateUpdateInstaller(); $i.Updates=$c; $ir=$i.Install(); ''; for($k=0; $k -lt $c.Count; $k++){ $rc=$ir.GetUpdateResult($k).ResultCode; $t=switch($rc){ 2 {'OK installato'} 3 {'Installato con avvisi'} 4 {'NON riuscito'} 5 {'Annullato'} default {'Stato ' + $rc} }; $t + ' — ' + $c.Item($k).Title }; if($ir.RebootRequired){ ''; 'RIAVVIO NECESSARIO: riavvia il PC per completare l''installazione.'; exit 3010 } } catch { 'Errore: ' + $_.Exception.Message + (' (0x{0:X8})' -f $_.Exception.HResult); exit 1 }";
		(int code, string _) = await RunPsUtf8(script, log);
		if (code == 0 || code == 3010)
		{
			log("✔ Operazione completata.");
			return code == 3010;
		}
		log($"Terminato con codice {code}.");
		return false;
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
