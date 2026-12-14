using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TurboPC.Core;

/// <summary>Una versione di TurboPC pubblicata su GitHub.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string ExeUrl, long Size, string PageUrl, string Notes);

/// <summary>
/// Aggiornamento di TurboPC da GitHub: controlla l'ultima versione pubblicata, scarica TurboPC.exe
/// accanto a quello in uso, lo sostituisce e riavvia il programma.
/// </summary>
public static class SelfUpdate
{
	private const string Repo = "christianintini03-tech/TurboPC";

	private const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";

	/// <summary>Gli exe si scaricano solo dalle release di questo progetto.</summary>
	private const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";

	private static readonly HttpClient Http = CreateClient();

	private static HttpClient CreateClient()
	{
		var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
		http.DefaultRequestHeaders.UserAgent.ParseAdd("TurboPC-Updater");
		return http;
	}

	/// <summary>Versione in uso (dal numero di versione del programma).</summary>
	public static Version Current
	{
		get
		{
			string? info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
			return ParseVersion(info) ?? new Version(0, 0, 0);
		}
	}

	/// <summary>
	/// Si può sostituire l'exe solo nella versione pubblicata (un unico file); la copia di sviluppo,
	/// fatta di più file, apre invece la pagina della release.
	/// </summary>
	public static bool CanInstall => string.IsNullOrEmpty(typeof(SelfUpdate).Assembly.Location) && !string.IsNullOrEmpty(Environment.ProcessPath);

	private static string? OldExePath => Environment.ProcessPath is string exe ? exe + ".old" : null;

	private static Version? ParseVersion(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		string t = text.Trim().TrimStart('v', 'V');
		int cut = t.IndexOfAny(new[] { '+', '-', ' ' });
		if (cut > 0)
		{
			t = t.Substring(0, cut);
		}
		return Version.TryParse(t, out Version? v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;
	}

	/// <summary>Restituisce l'ultima versione pubblicata se è più nuova di quella in uso, altrimenti null (anche senza rete).</summary>
	public static async Task<ReleaseInfo?> CheckAsync(CancellationToken ct = default)
	{
		try
		{
			using var req = new HttpRequestMessage(HttpMethod.Get, LatestApi);
			req.Headers.Accept.ParseAdd("application/vnd.github+json");
			using HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
			if (!resp.IsSuccessStatusCode)
			{
				return null;
			}
			using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
			JsonElement root = doc.RootElement;
			string tag = root.GetProperty("tag_name").GetString() ?? "";
			Version? latest = ParseVersion(tag);
			if (latest == null || latest <= Current)
			{
				return null;
			}
			string page = root.TryGetProperty("html_url", out JsonElement h) ? h.GetString() ?? "" : "";
			string notes = root.TryGetProperty("body", out JsonElement b) ? b.GetString() ?? "" : "";
			foreach (JsonElement asset in root.GetProperty("assets").EnumerateArray())
			{
				string name = asset.GetProperty("name").GetString() ?? "";
				string url = asset.GetProperty("browser_download_url").GetString() ?? "";
				if (name.Equals("TurboPC.exe", StringComparison.OrdinalIgnoreCase) && url.StartsWith(DownloadPrefix, StringComparison.Ordinal))
				{
					return new ReleaseInfo(latest, tag, url, asset.GetProperty("size").GetInt64(), page, notes);
				}
			}
			return null;
		}
		catch
		{
			return null;
		}
	}

	/// <summary>Scarica il nuovo exe nella cartella di quello in uso e controlla che sia completo. Restituisce il percorso del file scaricato.</summary>
	public static async Task<string> DownloadAsync(ReleaseInfo release, IProgress<double>? progress, CancellationToken ct = default)
	{
		if (!release.ExeUrl.StartsWith(DownloadPrefix, StringComparison.Ordinal))
		{
			throw new InvalidOperationException("Indirizzo di download non riconosciuto.");
		}
		string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Percorso del programma sconosciuto.");
		string target = Path.Combine(Path.GetDirectoryName(exe)!, "TurboPC.update.exe");
		try
		{
			using HttpResponseMessage resp = await Http.GetAsync(release.ExeUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
			resp.EnsureSuccessStatusCode();
			long total = resp.Content.Headers.ContentLength ?? release.Size;
			await using (Stream src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
			await using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
			{
				byte[] buffer = new byte[1 << 16];
				long done = 0;
				int read;
				while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
				{
					await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
					done += read;
					if (total > 0)
					{
						progress?.Report((double)done / total);
					}
				}
			}
			var info = new FileInfo(target);
			if (info.Length != release.Size)
			{
				throw new InvalidDataException("Il file scaricato è incompleto.");
			}
			using (FileStream fs = File.OpenRead(target))
			{
				if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z')
				{
					throw new InvalidDataException("Il file scaricato non è un programma valido.");
				}
			}
			return target;
		}
		catch
		{
			TryDelete(target);
			throw;
		}
	}

	/// <summary>
	/// Mette il nuovo exe al posto di quello in uso (Windows permette di rinominare un exe in esecuzione)
	/// e avvia la nuova versione. Chi chiama deve poi chiudere il programma.
	/// </summary>
	public static void InstallAndStart(string downloaded)
	{
		string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Percorso del programma sconosciuto.");
		string old = OldExePath!;
		TryDelete(old);
		File.Move(exe, old);
		try
		{
			File.Move(downloaded, exe);
		}
		catch
		{
			// Rimette tutto com'era.
			File.Move(old, exe);
			throw;
		}
		try
		{
			Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = true });
		}
		catch (Exception ex)
		{
			throw new InvalidOperationException("la nuova versione è installata ma non è partita da sola (" + ex.Message + "). Riapri TurboPC.", ex);
		}
	}

	/// <summary>Da chiamare all'avvio: elimina l'exe della versione precedente rimasto dopo un aggiornamento.</summary>
	public static void CleanupOld()
	{
		if (OldExePath is string old)
		{
			TryDelete(old);
		}
		if (Environment.ProcessPath is string exe)
		{
			TryDelete(Path.Combine(Path.GetDirectoryName(exe)!, "TurboPC.update.exe"));
		}
	}

	/// <summary>Apre la pagina della versione nel browser.</summary>
	public static void OpenPage(ReleaseInfo release)
	{
		string url = release.PageUrl.StartsWith("https://github.com/" + Repo + "/", StringComparison.Ordinal) ? release.PageUrl : "https://github.com/" + Repo + "/releases/latest";
		Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch
		{
		}
	}
}
