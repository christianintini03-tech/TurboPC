using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace TurboPC.Core;

/// <summary>
/// Prepara una cartella da conservare prima di formattare il PC: elenco dei programmi installati
/// (HTML leggibile + CSV), elenco winget per la reinstallazione automatica, script .bat e copia di TurboPC.
/// </summary>
public static class ReinstallBackup
{
	public const string WingetFile = "winget-programmi.json";

	public const string BatFile = "Reinstalla-programmi.bat";

	public record WingetPackage(string Id, string Source);

	public record Result(string Folder, int Apps, int Components, int Winget, string? WingetError, bool ExeCopied);

	private static readonly Regex ComponentRx = new Regex("Visual C\\+\\+|Redistributable|\\.NET (Runtime|Framework|Desktop|Host|SDK)|Windows Desktop Runtime|ASP\\.NET|Driver|Runtime|Hotfix|Security Update|Update for|Aggiornamento|Microsoft Edge Update|WebView2|Windows SDK|Bonjour|Java\\(TM\\) .*Update|Microsoft Update Health|Windows PC Health|vs_|VSTO|Intel\\(R\\)|Realtek|NVIDIA (PhysX|HD Audio|USBC|Graphics Driver)|AMD (Chipset|Software)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public static bool IsComponent(InstalledApp a)
	{
		return ComponentRx.IsMatch(a.Name);
	}

	public static async Task<Result> CreateAsync(string parentDir, Action<string> log)
	{
		string folder = Path.Combine(parentDir, "TurboPC - Programmi installati " + DateTime.Now.ToString("yyyy-MM-dd HH.mm"));
		Directory.CreateDirectory(folder);

		log("Lettura dei programmi installati…");
		List<InstalledApp> all = await Task.Run(AppManager.Load);
		List<InstalledApp> apps = all.Where((InstalledApp a) => !IsComponent(a)).ToList();
		List<InstalledApp> comps = all.Where(IsComponent).ToList();

		log("Creazione dell'elenco per la reinstallazione automatica (winget)… può richiedere un minuto.");
		List<WingetPackage> winget = new List<WingetPackage>();
		string? wingetError = null;
		string jsonPath = Path.Combine(folder, WingetFile);
		try
		{
			var (code, output) = await Cmd.RunAsync("winget.exe", "export -o \"" + jsonPath + "\" --accept-source-agreements --disable-interactivity --nowarn", null, Encoding.UTF8);
			if (File.Exists(jsonPath))
			{
				winget = ParseWinget(jsonPath);
			}
			else
			{
				wingetError = "winget non ha creato l'elenco (codice " + code + "). " + output.Trim();
			}
		}
		catch (Exception ex)
		{
			wingetError = "winget non è disponibile su questo PC: " + ex.Message;
		}

		log("Scrittura dei file…");
		File.WriteAllText(Path.Combine(folder, "Programmi-installati.html"), BuildHtml(apps, comps, winget, wingetError), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		File.WriteAllText(Path.Combine(folder, "Programmi-installati.csv"), BuildCsv(all), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		if (winget.Count > 0)
		{
			File.WriteAllText(Path.Combine(folder, BatFile), BuildBat(), Encoding.ASCII);
		}
		File.WriteAllText(Path.Combine(folder, "LEGGIMI.txt"), BuildReadme(winget.Count > 0), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

		bool exeCopied = false;
		try
		{
			string? exe = Environment.ProcessPath;
			if (exe != null && Path.GetFileName(exe).Equals("TurboPC.exe", StringComparison.OrdinalIgnoreCase))
			{
				File.Copy(exe, Path.Combine(folder, "TurboPC.exe"), overwrite: true);
				exeCopied = true;
			}
		}
		catch
		{
		}
		return new Result(folder, apps.Count, comps.Count, winget.Count, wingetError, exeCopied);
	}

	public static List<WingetPackage> ParseWinget(string path)
	{
		List<WingetPackage> list = new List<WingetPackage>();
		using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
		if (!doc.RootElement.TryGetProperty("Sources", out var sources))
		{
			return list;
		}
		foreach (JsonElement src in sources.EnumerateArray())
		{
			string name = "winget";
			if (src.TryGetProperty("SourceDetails", out var det) && det.TryGetProperty("Name", out var n))
			{
				name = n.GetString() ?? name;
			}
			if (!src.TryGetProperty("Packages", out var pkgs))
			{
				continue;
			}
			foreach (JsonElement p in pkgs.EnumerateArray())
			{
				if (p.TryGetProperty("PackageIdentifier", out var id) && id.GetString() is string s && s.Length > 0)
				{
					list.Add(new WingetPackage(s, name));
				}
			}
		}
		return list.OrderBy((WingetPackage p) => p.Id, StringComparer.OrdinalIgnoreCase).ToList();
	}

	private static string H(string s)
	{
		return WebUtility.HtmlEncode(s);
	}

	private static string BuildHtml(List<InstalledApp> apps, List<InstalledApp> comps, List<WingetPackage> winget, string? wingetError)
	{
		StringBuilder sb = new StringBuilder();
		sb.Append("<!doctype html><html lang=\"it\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
		sb.Append("<title>Programmi installati</title><style>");
		sb.Append(":root{--bg:#f6f7fb;--card:#fff;--text:#1b2230;--sub:#5d6878;--line:#e3e7ef;--acc:#4C8DFF;--ok:#12a36d}");
		sb.Append("@media (prefers-color-scheme:dark){:root{--bg:#0e1217;--card:#1a222d;--text:#e8ecf2;--sub:#93a0b4;--line:#2a3545;--acc:#6aa0ff;--ok:#34d399}}");
		sb.Append("body{margin:0;background:var(--bg);color:var(--text);font:14px/1.5 'Segoe UI',system-ui,sans-serif}main{max-width:980px;margin:0 auto;padding:28px 16px 60px}");
		sb.Append("h1{font-size:26px;margin:0 0 4px}h2{font-size:18px;margin:28px 0 10px}.sub{color:var(--sub)}.card{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:16px 18px;margin:12px 0}");
		sb.Append("table{width:100%;border-collapse:collapse;background:var(--card);border:1px solid var(--line);border-radius:12px;overflow:hidden}th,td{text-align:left;padding:8px 12px;border-bottom:1px solid var(--line);vertical-align:top}th{font-size:12px;color:var(--sub);text-transform:uppercase;letter-spacing:.04em}");
		sb.Append("tr:last-child td{border-bottom:0}a{color:var(--acc)}code{font:13px Consolas,monospace}.pill{display:inline-block;font-size:11px;padding:1px 8px;border-radius:99px;border:1px solid var(--line);color:var(--sub)}");
		sb.Append(".ok{color:var(--ok);font-weight:600}ol li{margin:4px 0}details summary{cursor:pointer;font-weight:600;margin:24px 0 10px}td.n{width:28px;color:var(--sub)}@media print{a{color:inherit;text-decoration:none}details{display:block}}");
		sb.Append("</style></head><body><main>");
		sb.Append("<h1>Programmi installati</h1>");
		sb.Append($"<div class=\"sub\">PC «{H(Environment.MachineName)}» • {H(SystemInfo.OsName)} • creato con TurboPC il {DateTime.Now:dd/MM/yyyy} alle {DateTime.Now:HH:mm}</div>");

		sb.Append("<div class=\"card\"><b>Come usare questo elenco dopo la formattazione</b><ol>");
		if (winget.Count > 0)
		{
			sb.Append($"<li>Fai doppio clic su <code>{BatFile}</code> (in questa cartella): reinstalla da solo <span class=\"ok\">{winget.Count} programmi</span> nell'ultima versione.</li>");
			sb.Append("<li>Su un Windows appena installato aspetta qualche minuto e lascia finire gli aggiornamenti: se il .bat dice che <i>winget</i> non c'è, aggiorna «Programma di installazione app» dal Microsoft Store e riprova.</li>");
			sb.Append("<li>Poi scorri «Tutti i programmi» qui sotto e installa a mano quelli che mancano (il link «Cerca» apre una ricerca web per scaricarli).</li>");
		}
		else
		{
			sb.Append("<li>Scorri «Tutti i programmi» qui sotto e reinstalla quelli che ti servono: il link «Cerca» apre una ricerca web per scaricarli.</li>");
		}
		sb.Append("<li>Ricorda licenze e numeri di serie (Office, Adobe, antivirus, programmi tecnici): annotali prima di formattare.</li></ol></div>");

		if (winget.Count > 0)
		{
			sb.Append($"<h2>Si reinstallano da soli ({winget.Count})</h2><div class=\"sub\">Nomi tecnici dei pacchetti riconosciuti da winget, il gestore di pacchetti di Windows.</div><table><tr><th></th><th>Pacchetto</th><th>Origine</th></tr>");
			int i = 0;
			foreach (WingetPackage p in winget)
			{
				string src = p.Source.Equals("msstore", StringComparison.OrdinalIgnoreCase) ? $"<a href=\"https://apps.microsoft.com/detail/{Uri.EscapeDataString(p.Id)}\">Microsoft Store</a>" : "winget";
				sb.Append($"<tr><td class=\"n\">{++i}</td><td><code>{H(p.Id)}</code></td><td>{src}</td></tr>");
			}
			sb.Append("</table>");
		}
		else if (wingetError != null)
		{
			sb.Append($"<div class=\"card\"><b>Reinstallazione automatica non disponibile.</b> <span class=\"sub\">{H(wingetError)}</span></div>");
		}

		sb.Append($"<h2>Tutti i programmi ({apps.Count})</h2><table><tr><th></th><th>Programma</th><th>Versione</th><th>Produttore</th><th></th></tr>");
		AppendRows(sb, apps);
		sb.Append("</table>");
		if (comps.Count > 0)
		{
			sb.Append($"<details><summary>Componenti, runtime e driver ({comps.Count}) — di solito si reinstallano da soli</summary><table><tr><th></th><th>Componente</th><th>Versione</th><th>Produttore</th><th></th></tr>");
			AppendRows(sb, comps);
			sb.Append("</table></details>");
		}
		sb.Append("<p class=\"sub\" style=\"margin-top:28px\">Le app del Microsoft Store compaiono solo nella sezione winget. Elenco completo anche in <code>Programmi-installati.csv</code> (si apre con Excel).</p>");
		sb.Append("</main></body></html>");
		return sb.ToString();
	}

	private static void AppendRows(StringBuilder sb, List<InstalledApp> list)
	{
		int i = 0;
		foreach (InstalledApp a in list)
		{
			string q = Uri.EscapeDataString(a.Name + " download");
			sb.Append($"<tr><td class=\"n\">{++i}</td><td><b>{H(a.Name)}</b></td><td>{H(a.Version)}</td><td>{H(a.Publisher)}</td><td><a href=\"https://www.bing.com/search?q={q}\">Cerca</a></td></tr>");
		}
	}

	private static string BuildCsv(List<InstalledApp> all)
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("Programma;Versione;Produttore;Dimensione;Tipo");
		foreach (InstalledApp a in all)
		{
			sb.AppendLine(string.Join(";", Csv(a.Name), Csv(a.Version), Csv(a.Publisher), Csv(a.SizeText), IsComponent(a) ? "Componente" : "Programma"));
		}
		return sb.ToString();
	}

	private static string Csv(string s)
	{
		if (s.IndexOfAny(new char[] { ';', '"', '\n' }) < 0)
		{
			return s;
		}
		return "\"" + s.Replace("\"", "\"\"") + "\"";
	}

	private static string BuildBat()
	{
		return string.Join("\r\n", new string[]
		{
			"@echo off",
			"title Reinstallazione programmi - TurboPC",
			"cd /d \"%~dp0\"",
			"echo.",
			"echo  Reinstallazione automatica dei programmi salvati con TurboPC",
			"echo  ------------------------------------------------------------",
			"echo  Vengono installate le ultime versioni. Alcuni programmi possono",
			"echo  chiedere conferma (finestra di Controllo account utente).",
			"echo.",
			"where winget >nul 2>nul",
			"if errorlevel 1 (",
			"  echo  winget non e' ancora disponibile su questo PC.",
			"  echo  Aspetta che Windows finisca gli aggiornamenti oppure aggiorna",
			"  echo  \"Programma di installazione app\" dal Microsoft Store, poi riprova.",
			"  echo.",
			"  start \"\" \"ms-windows-store://pdp/?productid=9NBLGGH4NNS1\"",
			"  pause",
			"  exit /b 1",
			")",
			"winget import -i \"%~dp0" + WingetFile + "\" --ignore-unavailable --ignore-versions --accept-package-agreements --accept-source-agreements",
			"echo.",
			"echo  Finito. Controlla Programmi-installati.html per quelli da installare a mano.",
			"pause",
			""
		});
	}

	private static string BuildReadme(bool hasWinget)
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("PROGRAMMI INSTALLATI - creato con TurboPC il " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
		sb.AppendLine();
		sb.AppendLine("PRIMA DI FORMATTARE: copia questa cartella su una chiavetta USB o su OneDrive.");
		sb.AppendLine("La formattazione cancella il disco, compresa questa cartella se si trova sul PC.");
		sb.AppendLine();
		sb.AppendLine("DOPO LA FORMATTAZIONE:");
		if (hasWinget)
		{
			sb.AppendLine("1. Doppio clic su " + BatFile + ": reinstalla automaticamente i programmi riconosciuti.");
			sb.AppendLine("2. Apri Programmi-installati.html e installa a mano quelli che mancano.");
		}
		else
		{
			sb.AppendLine("1. Apri Programmi-installati.html e reinstalla i programmi che ti servono.");
		}
		sb.AppendLine();
		sb.AppendLine("TurboPC.exe e' incluso: funziona su qualsiasi PC Windows 10/11 a 64 bit senza installazione.");
		return sb.ToString();
	}

	/// <summary>Avvia la reinstallazione da una cartella di backup in una finestra visibile.</summary>
	/// <summary>
	/// L'elenco senza Sunshine e Moonlight, da usare se sul PC ci sono già: «winget import» li aggiornerebbe.
	/// Null se nell'elenco non ci sono.
	/// </summary>
	public static string? WithoutStreaming(string json)
	{
		JsonNode? root = JsonNode.Parse(json);
		int removed = 0;
		foreach (JsonNode? src in root?["Sources"] as JsonArray ?? new JsonArray())
		{
			if (src?["Packages"] is JsonArray pkgs)
			{
				foreach (JsonNode? p in pkgs.Where((JsonNode? p) => StreamingApps.Is((string?)p?["PackageIdentifier"])).ToList())
				{
					pkgs.Remove(p);
					removed++;
				}
			}
		}
		return removed == 0 ? null : root!.ToJsonString();
	}

	public static void RunImport(string jsonPath)
	{
		if (WithoutStreaming(File.ReadAllText(jsonPath)) is string filtered && AppManager.Load().Any((InstalledApp a) => !a.CanUninstall))
		{
			jsonPath = Path.Combine(Path.GetTempPath(), "turbopc-reinstalla.json");
			File.WriteAllText(jsonPath, filtered);
		}
		string args = "/k winget import -i \"" + jsonPath + "\" --ignore-unavailable --ignore-versions --accept-package-agreements --accept-source-agreements";
		Process.Start(new ProcessStartInfo("cmd.exe", args)
		{
			UseShellExecute = true,
			WorkingDirectory = Path.GetDirectoryName(jsonPath) ?? ""
		});
	}
}
