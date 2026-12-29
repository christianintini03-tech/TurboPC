using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Xml.Linq;
using Microsoft.Win32;

namespace TurboPC.Core;

public enum UpdateSource
{
	Windows,
	Driver,
	Nvidia,
	App,
	Store
}

/// <summary>Un aggiornamento trovato da «Aggiorna tutto», di qualsiasi fonte.</summary>
public class UpdateItem : INotifyPropertyChanged
{
	private bool _selected = true;

	public UpdateSource Source { get; init; }

	public string Id { get; init; } = "";

	public string Title { get; init; } = "";

	public string Details { get; init; } = "";

	/// <summary>Solo per il driver NVIDIA: indirizzo del pacchetto da scaricare.</summary>
	public string Url { get; init; } = "";

	/// <summary>Solo per i driver di Windows Update: data del driver e dispositivo a cui è destinato.</summary>
	public DateTime? Date { get; init; }

	public string HardwareId { get; init; } = "";

	public string SourceLabel => Source switch
	{
		UpdateSource.Windows => "WINDOWS UPDATE",
		UpdateSource.Driver => "DRIVER • WINDOWS UPDATE",
		UpdateSource.Nvidia => "DRIVER NVIDIA",
		UpdateSource.App => "APP",
		_ => "MICROSOFT STORE"
	};

	public Brush SourceBrush => Source switch
	{
		UpdateSource.Nvidia => Palette.Ok,
		UpdateSource.App or UpdateSource.Store => Palette.Warn,
		_ => Palette.Accent
	};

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

	public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Risposta di Windows Update: ciò che TurboPC può installare da solo e ciò che chiede qualcosa all'utente (va fatto da Windows Update).</summary>
public sealed record WindowsSearch(List<UpdateItem> Items, List<UpdateItem> NeedUser, string? Error)
{
	/// <summary>Tutti i driver proposti, per dire lo stato di quelli installati. Null se Windows Update non ha risposto.</summary>
	public List<UpdateItem>? Drivers => Error != null ? null : Items.Concat(NeedUser).Where((UpdateItem u) => u.Source == UpdateSource.Driver).ToList();

	public static WindowsSearch Failed(string error) => new WindowsSearch(new List<UpdateItem>(), new List<UpdateItem>(), error);
}

/// <summary>Programmi con una versione nuova secondo winget. Excluded: Sunshine e Moonlight, mai proposti.</summary>
public sealed record AppsSearch(List<UpdateItem> Items, List<string> Excluded, string? Error);

/// <summary>
/// Cerca e installa tutti gli aggiornamenti senza aprire altri programmi:
/// Windows Update (sistema e driver), driver NVIDIA dal sito NVIDIA, app con winget e app dello Store.
/// </summary>
public static class UpdateCenter
{
	private static readonly HttpClient Http = CreateHttp();

	private static HttpClient CreateHttp()
	{
		HttpClient h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
		h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) TurboPC");
		return h;
	}

	private static string Str(JsonElement e, string name)
	{
		if (!e.TryGetProperty(name, out var v))
		{
			return "";
		}
		return v.ValueKind switch
		{
			JsonValueKind.String => v.GetString() ?? "",
			JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
			_ => ""
		};
	}

	// ---------- Windows Update ----------

	private const string WuSession = "$s=New-Object -ComObject Microsoft.Update.Session; $s.ClientApplicationID='TurboPC'; $se=$s.CreateUpdateSearcher(); $se.ServerSelection=2; $se.Online=$true; $res=$se.Search(\"IsInstalled=0 and IsHidden=0\"); ";

	/// <summary>Una ricerca sola per tutto: aggiornamenti di Windows e driver.</summary>
	public static async Task<WindowsSearch> SearchWindowsAsync()
	{
		try
		{
			JsonElement? root = await DriverManager.PsJsonAsync("try { " + WuSession + "$r=@(foreach($u in $res.Updates){ $drv=([int]$u.Type -eq 2); [pscustomobject]@{ Id=$u.Identity.UpdateID; Title=$u.Title; Type=[int]$u.Type; Browse=[bool]$u.BrowseOnly; Input=[bool]$u.InstallationBehavior.CanRequestUserInput; Size=[int64]$u.MaxDownloadSize; Class=[string]$u.DriverClass; Date=$(if($drv -and $u.DriverVerDate){([datetime]$u.DriverVerDate).ToString('yyyy-MM-dd')}else{''}); Hw=$(if($drv){[string]$u.DriverHardwareID}else{''}) } }); ConvertTo-Json -InputObject @{ ok=$true; items=$r } -Depth 4 -Compress | Out-File -Encoding utf8 $out } catch { ConvertTo-Json -InputObject @{ ok=$false; err=$_.Exception.Message; code=('0x{0:X8}' -f $_.Exception.HResult) } -Compress | Out-File -Encoding utf8 $out }");
			return root == null ? WindowsSearch.Failed("Windows Update non ha risposto.") : ParseWindows(root.Value);
		}
		catch (Exception ex)
		{
			return WindowsSearch.Failed("Windows Update: " + ex.Message);
		}
	}

	/// <summary>Legge la risposta di Windows Update. Separata dalla ricerca per poterla provare.</summary>
	public static WindowsSearch ParseWindows(JsonElement r)
	{
		if (!r.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
		{
			string code = Str(r, "code");
			string hint = (code is "0x8024002E" or "0x8024401C" or "0x80244022" or "0x80072EE2" or "0x80072EFD") ? " Controlla la connessione a Internet." : ((code is "0x8024500C" or "0x8024402C") ? " Sui PC aziendali l'accesso diretto a Windows Update può essere bloccato dall'IT." : "");
			return WindowsSearch.Failed($"Windows Update: ricerca non riuscita ({code}).{hint} {Str(r, "err").Trim()}".Trim());
		}
		var result = new WindowsSearch(new List<UpdateItem>(), new List<UpdateItem>(), null);
		if (!r.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
		{
			return result;
		}
		foreach (JsonElement e in items.EnumerateArray())
		{
			bool driver = Str(e, "Type") == "2";
			bool optional = Str(e, "Browse") == "true";
			long.TryParse(Str(e, "Size"), out var size);
			string cls = Str(e, "Class");
			DateTime? date = DateTime.TryParseExact(Str(e, "Date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? d : null;
			List<string> details = new List<string>();
			if (driver)
			{
				details.Add(string.IsNullOrEmpty(cls) ? "Driver" : DriverManager.ClassLabel(cls));
				if (date != null)
				{
					details.Add("driver del " + date.Value.ToString("dd/MM/yyyy"));
				}
			}
			if (optional)
			{
				details.Add("facoltativo (anteprima o aggiornamento di funzionalità)");
			}
			// MaxDownloadSize è il pacchetto completo (anche decine di GB), non quanto si scarica davvero: solo per i driver è attendibile.
			if (driver && size > 0)
			{
				details.Add(Fmt.Bytes(size));
			}
			// Aggiornamenti che durante l'installazione chiedono qualcosa all'utente: non si possono fare senza finestre.
			(Str(e, "Input") == "true" ? result.NeedUser : result.Items).Add(new UpdateItem
			{
				Source = driver ? UpdateSource.Driver : UpdateSource.Windows,
				Id = Str(e, "Id"),
				Title = Str(e, "Title"),
				Details = string.Join("  •  ", details),
				Date = date,
				HardwareId = Str(e, "Hw"),
				IsSelected = !optional
			});
		}
		return result;
	}

	/// <summary>Scarica e installa gli aggiornamenti di Windows scelti: dice se sono riusciti e se serve il riavvio.</summary>
	public static async Task<(bool Ok, bool Reboot)> InstallWindowsAsync(IEnumerable<string> ids, Action<string> log)
	{
		string idList = string.Join(",", ids.Select((string i) => "'" + i.Replace("'", "") + "'"));
		string script = "$ids=@(" + idList + "); try { 'Windows Update: preparo gli aggiornamenti scelti…'; " + WuSession + "$c=New-Object -ComObject Microsoft.Update.UpdateColl; foreach($u in $res.Updates){ if($ids -contains $u.Identity.UpdateID){ if(-not $u.EulaAccepted){ $u.AcceptEula() }; [void]$c.Add($u); '• ' + $u.Title } }; if($c.Count -eq 0){ 'Nessuno degli aggiornamenti scelti è ancora disponibile (forse sono già installati).'; exit 0 }; 'Download in corso (può richiedere diversi minuti)…'; $d=$s.CreateUpdateDownloader(); $d.Updates=$c; [void]$d.Download(); 'Installazione in corso…'; $i=$s.CreateUpdateInstaller(); $i.Updates=$c; $ir=$i.Install(); $bad=$false; for($k=0; $k -lt $c.Count; $k++){ $rc=$ir.GetUpdateResult($k).ResultCode; if($rc -ge 4){ $bad=$true }; $t=switch($rc){ 2 {'OK'} 3 {'Installato con avvisi'} 4 {'NON riuscito'} 5 {'Annullato'} default {'Stato ' + $rc} }; $t + ' — ' + $c.Item($k).Title }; if($ir.RebootRequired){ if($bad){ exit 3011 }; exit 3010 }; if($bad){ exit 1 } } catch { 'Errore Windows Update: ' + $_.Exception.Message + (' (0x{0:X8})' -f $_.Exception.HResult); exit 1 }";
		(int code, string _) = await DriverManager.RunPsUtf8(script, log);
		return (code == 0 || code == 3010, code == 3010 || code == 3011);
	}

	// ---------- Driver NVIDIA ----------

	/// <summary>Versione «pubblica» NVIDIA (es. 621.47) dalla versione del driver di Windows (es. 32.0.16.2147).</summary>
	public static string? NvidiaVersion(string windowsVersion)
	{
		string digits = new string(windowsVersion.Where(char.IsDigit).ToArray());
		if (digits.Length < 5)
		{
			return null;
		}
		string last = digits.Substring(digits.Length - 5);
		return last.Substring(0, 3) + "." + last.Substring(3);
	}

	/// <summary>Risposta del sito NVIDIA per la scheda installata. Error diverso da null = non verificato.</summary>
	public sealed record NvidiaCheck(string Gpu, string? Installed, string? Latest, string Url, string Size, string? Error)
	{
		/// <summary>Null se una delle due versioni non si conosce.</summary>
		public bool? UpToDate => decimal.TryParse(Installed, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal a) && decimal.TryParse(Latest, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal b) ? a >= b : null;
	}

	/// <summary>Chiede al sito NVIDIA l'ultima versione per la scheda installata. Null se non c'è una scheda NVIDIA.</summary>
	public static async Task<NvidiaCheck?> CheckNvidiaAsync()
	{
		DisplayDriver? gpu = GpuMonitor.DisplayDrivers().FirstOrDefault((DisplayDriver d) => d.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));
		if (gpu == null)
		{
			return null;
		}
		string? installed = NvidiaVersion(gpu.Version);
		NvidiaCheck Fail(string error) => new NvidiaCheck(gpu.Name, installed, null, "", "", error);
		try
		{
			// Elenco ufficiale dei prodotti NVIDIA: serve l'identificativo esatto della scheda (desktop e portatile sono diversi).
			string xml = await Http.GetStringAsync("https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3");
			XElement? product = XDocument.Parse(xml).Descendants("LookupValue").FirstOrDefault((XElement v) => string.Equals(((string?)v.Element("Name"))?.Trim(), gpu.Name.Trim(), StringComparison.OrdinalIgnoreCase));
			if (product == null)
			{
				return Fail($"«{gpu.Name}» non trovata nell'elenco di NVIDIA, usa NVIDIA App.");
			}
			string pfid = (string?)product.Element("Value") ?? "";
			string psid = (string?)product.Attribute("ParentID") ?? "";
			string url = $"https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid={psid}&pfid={pfid}&osID=57&languageCode=1033&isWHQL=1&dch=1&upCRD=0&sort1=0&numberOfResults=1";
			using JsonDocument doc = JsonDocument.Parse(await Http.GetStringAsync(url));
			if (!doc.RootElement.TryGetProperty("IDS", out var ids) || ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0 || !ids[0].TryGetProperty("downloadInfo", out var info))
			{
				return Fail("il sito NVIDIA non ha indicato l'ultima versione.");
			}
			string latest = Str(info, "Version");
			if (!decimal.TryParse(latest, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
			{
				return Fail("versione non riconosciuta.");
			}
			return new NvidiaCheck(gpu.Name, installed, latest, Str(info, "DownloadURL"), Uri.UnescapeDataString(Str(info, "DownloadURLFileSize")), null);
		}
		catch (Exception ex)
		{
			return Fail("controllo non riuscito (" + ex.Message + "). Puoi sempre usare NVIDIA App.");
		}
	}

	public static async Task<(UpdateItem? Item, string? Note)> SearchNvidiaAsync() => NvidiaItem(await CheckNvidiaAsync());

	/// <summary>Voce da installare (o nota) a partire dalla risposta del sito NVIDIA: così il sito si interroga una volta sola.</summary>
	public static (UpdateItem? Item, string? Note) NvidiaItem(NvidiaCheck? c)
	{
		if (c == null)
		{
			return (null, null);
		}
		if (c.Error != null)
		{
			return (null, "Driver NVIDIA: " + c.Error);
		}
		if (c.UpToDate == true)
		{
			return (null, $"Driver NVIDIA aggiornato ({c.Installed}).");
		}
		return (new UpdateItem
		{
			Source = UpdateSource.Nvidia,
			Id = c.Latest!,
			Title = $"Driver NVIDIA Game Ready {c.Latest} per {c.Gpu}",
			Details = $"Installato ora: {c.Installed ?? "sconosciuto"}" + (c.Size.Length > 0 ? "  •  " + c.Size : "") + "  •  dal sito NVIDIA, installazione senza finestre",
			Url = c.Url
		}, null);
	}

	private static string? FindWinRar()
	{
		foreach (string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
		{
			string p = Path.Combine(pf, "WinRAR", "WinRAR.exe");
			if (File.Exists(p))
			{
				return p;
			}
		}
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\WinRAR.exe");
			if (k?.GetValue(null) is string s && File.Exists(s))
			{
				return s;
			}
		}
		catch
		{
		}
		return null;
	}

	private static string? Find7Zip()
	{
		foreach (string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
		{
			string p = Path.Combine(pf, "7-Zip", "7z.exe");
			if (File.Exists(p))
			{
				return p;
			}
		}
		return null;
	}

	/// <summary>Scarica il driver NVIDIA, ne controlla la firma e lo installa senza finestre. True se riuscito.</summary>
	public static async Task<bool> InstallNvidiaAsync(UpdateItem item, Action<string> log)
	{
		if (!Uri.TryCreate(item.Url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.Host.EndsWith(".download.nvidia.com", StringComparison.OrdinalIgnoreCase))
		{
			log("Driver NVIDIA: indirizzo di download non valido, installazione annullata.");
			return false;
		}
		string dir = Path.Combine(Path.GetTempPath(), "TurboPC-NVIDIA");
		string pkg = Path.Combine(dir, Path.GetFileName(uri.LocalPath));
		string extracted = Path.Combine(dir, "estratto");
		try
		{
			Directory.CreateDirectory(dir);
			log("Driver NVIDIA " + item.Id + ": download in corso…");
			using (HttpResponseMessage resp = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead))
			{
				resp.EnsureSuccessStatusCode();
				long total = resp.Content.Headers.ContentLength ?? 0;
				await using Stream src = await resp.Content.ReadAsStreamAsync();
				await using FileStream dst = new FileStream(pkg, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
				byte[] buf = new byte[1 << 20];
				long done = 0;
				int lastPct = -1;
				int n;
				while ((n = await src.ReadAsync(buf)) > 0)
				{
					await dst.WriteAsync(buf.AsMemory(0, n));
					done += n;
					if (total > 0)
					{
						int pct = (int)(done * 100 / total) / 10 * 10;
						if (pct != lastPct)
						{
							lastPct = pct;
							log($"  scaricato {pct}% ({Fmt.Bytes(done)} di {Fmt.Bytes(total)})");
						}
					}
				}
			}
			log("Controllo della firma digitale di NVIDIA…");
			(int sigCode, string sigOut) = await DriverManager.RunPsUtf8("$sg=Get-AuthenticodeSignature -LiteralPath '" + pkg.Replace("'", "''") + "'; if($sg.Status -eq 'Valid' -and $sg.SignerCertificate.Subject -match 'O=NVIDIA Corporation'){ 'FIRMA-OK' } else { 'Firma non valida: ' + $sg.Status + ' ' + $sg.SignerCertificate.Subject; exit 2 }", null);
			if (sigCode != 0 || !sigOut.Contains("FIRMA-OK"))
			{
				log("Il file scaricato non ha una firma NVIDIA valida: non lo installo. " + sigOut.Trim());
				return false;
			}
			log("  firma valida (NVIDIA Corporation).");
			// Il pacchetto è un archivio autoestraente: lo estraiamo e lanciamo setup.exe in modalità silenziosa.
			string? sevenZip = Find7Zip();
			string? winrar = sevenZip == null ? FindWinRar() : null;
			if (sevenZip != null || winrar != null)
			{
				if (Directory.Exists(extracted))
				{
					Directory.Delete(extracted, recursive: true);
				}
				Directory.CreateDirectory(extracted);
				log("Estrazione del pacchetto…");
				if (sevenZip != null)
				{
					await Cmd.RunAsync(sevenZip, $"x -y -o\"{extracted}\" \"{pkg}\"");
				}
				else
				{
					await Cmd.RunAsync(winrar!, $"x -ibck -y -o+ \"{pkg}\" \"{extracted}\\\"");
				}
				string setup = Path.Combine(extracted, "setup.exe");
				if (File.Exists(setup))
				{
					log("Installazione del driver (lo schermo può spegnersi per qualche secondo)…");
					(int code, string _) = await Cmd.RunAsync(setup, "-s -n");
					if (code == 0)
					{
						log("OK — driver NVIDIA " + item.Id + " installato.");
						return true;
					}
					log($"Installazione NVIDIA terminata con codice {code}.");
					return false;
				}
				log("Estrazione non riuscita: apro l'installazione di NVIDIA.");
			}
			// Senza un programma per estrarre: si apre l'installazione di NVIDIA, da completare a mano.
			log("Si apre l'installazione di NVIDIA: segui i passaggi nella finestra.");
			using Process? p = Process.Start(new ProcessStartInfo(pkg) { UseShellExecute = true });
			if (p != null)
			{
				await p.WaitForExitAsync();
			}
			return p != null && p.ExitCode == 0;
		}
		catch (Exception ex)
		{
			log("Driver NVIDIA: " + ex.Message);
			return false;
		}
		finally
		{
			try
			{
				if (Directory.Exists(dir))
				{
					Directory.Delete(dir, recursive: true);
				}
			}
			catch
			{
			}
		}
	}

	// ---------- App (winget) ----------

	private static bool IsNoise(string line)
	{
		string t = line.Trim();
		return t.Length == 0 || t is "-" or "\\" or "|" or "/" || t.Any((char c) => c is '█' or '▒' or '░');
	}

	public static async Task<AppsSearch> SearchAppsAsync()
	{
		(int code, string output) = await Cmd.RunAsync("winget", "upgrade --accept-source-agreements --disable-interactivity", null, Encoding.UTF8);
		if (code == -1)
		{
			return new AppsSearch(new List<UpdateItem>(), new List<string>(), "App: winget non è disponibile su questo PC (si installa con «Programma di installazione app» dal Microsoft Store).");
		}
		return ParseApps(output);
	}

	/// <summary>Legge la tabella di «winget upgrade». Sunshine e Moonlight non entrano nell'elenco.</summary>
	public static AppsSearch ParseApps(string output)
	{
		List<string> excluded = new List<string>();
		List<string> lines = output.Replace("\r", "\n").Split('\n').Where((string l) => !IsNoise(l)).ToList();
		int sep = lines.FindIndex((string l) => l.Trim().Length > 20 && l.Trim().All((char c) => c == '-'));
		List<UpdateItem> list = new List<UpdateItem>();
		if (sep <= 0)
		{
			return new AppsSearch(list, excluded, null);
		}
		// Colonne prese dalle posizioni dell'intestazione: i nomi delle colonne cambiano con la lingua.
		string header = lines[sep - 1];
		List<int> starts = new List<int>();
		for (int i = 0; i < header.Length; i++)
		{
			if (header[i] != ' ' && (i == 0 || header[i - 1] == ' '))
			{
				starts.Add(i);
			}
		}
		if (starts.Count < 4)
		{
			return new AppsSearch(list, excluded, null);
		}
		string Col(string l, int k)
		{
			int a = starts[k];
			int b = (k + 1 < starts.Count) ? starts[k + 1] : l.Length;
			if (a >= l.Length)
			{
				return "";
			}
			return l.Substring(a, Math.Min(b, l.Length) - a).Trim();
		}
		for (int i = sep + 1; i < lines.Count; i++)
		{
			string l = lines[i];
			if (l.Length < starts[3])
			{
				break;
			}
			string id = Col(l, 1);
			if (id.Length == 0 || id.Contains(' '))
			{
				break;
			}
			if (StreamingApps.Is(Col(l, 0), id))
			{
				excluded.Add(Col(l, 0).TrimEnd('…'));
				continue;
			}
			string current = Col(l, 2);
			string available = Col(l, 3);
			list.Add(new UpdateItem
			{
				Source = UpdateSource.App,
				Id = id,
				Title = Col(l, 0).TrimEnd('…'),
				Details = $"{current} → {available}  •  {id}"
			});
		}
		return new AppsSearch(list, excluded, null);
	}

	/// <summary>Aggiorna una app con winget, senza finestre. True se riuscito.</summary>
	public static async Task<bool> InstallAppAsync(UpdateItem item, Action<string> log)
	{
		if (StreamingApps.Is(item.Title, item.Id))
		{
			log(item.Title + ": non aggiornato. " + StreamingApps.Reason + ".");
			return false;
		}
		log("App: aggiorno " + item.Title + "…");
		(int code, string _) = await Cmd.RunAsync("winget", $"upgrade --id \"{item.Id.Replace("\"", "")}\" --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", (string l) =>
		{
			if (!IsNoise(l) && !l.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase))
			{
				log("  " + l.Trim());
			}
		}, Encoding.UTF8);
		log(code == 0 ? ("OK — " + item.Title) : ($"NON riuscito — {item.Title} (codice 0x{code:X8})"));
		return code == 0;
	}

	// ---------- Microsoft Store ----------

	public static UpdateItem StoreItem()
	{
		return new UpdateItem
		{
			Source = UpdateSource.Store,
			Id = "store",
			Title = "App del Microsoft Store",
			Details = "Avvia il controllo degli aggiornamenti dello Store: le app si aggiornano da sole in background nei minuti successivi"
		};
	}

	public static async Task<bool> StartStoreUpdatesAsync(Action<string> log)
	{
		log("Microsoft Store: avvio il controllo degli aggiornamenti…");
		(int code, string _) = await DriverManager.RunPsUtf8("try { $r = Get-CimInstance -Namespace 'root\\cimv2\\mdm\\dmmap' -ClassName 'MDM_EnterpriseModernAppManagement_AppManagement01' -ErrorAction Stop | Invoke-CimMethod -MethodName UpdateScanMethod -ErrorAction Stop; exit [int]$r.ReturnValue } catch { 'Errore Store: ' + $_.Exception.Message; exit 1 }", log);
		log(code == 0 ? "OK — lo Store aggiorna le app in background." : "Lo Store non ha accettato la richiesta: aprilo e usa «Scarica aggiornamenti».");
		return code == 0;
	}
}
