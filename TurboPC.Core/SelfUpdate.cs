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

public enum UpdateStatus
{
	UpToDate,
	NewVersion,
	Failed
}

/// <summary>Esito di un controllo degli aggiornamenti. Release c'è solo se Status è NewVersion.</summary>
public sealed record UpdateCheck(UpdateStatus Status, Version? Latest, ReleaseInfo? Release, string Message, DateTime At)
{
	public static UpdateCheck Fail(string message, DateTime at) => new UpdateCheck(UpdateStatus.Failed, null, null, message, at);
}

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
			return ParseVersion(info) ?? new Version(0, 0, 0, 0);
		}
	}

	/// <summary>
	/// Editore atteso nella firma Authenticode dell'exe (nome del certificato di firma del codice).
	/// Finché è null l'installazione automatica è disattivata: le release non sono ancora firmate e un exe
	/// non firmato (o un hash scaricato insieme all'exe) non basta a dimostrare che viene da questo progetto.
	/// Per attivarla: firmare dist\TurboPC.exe in rilascia.ps1 con un certificato di firma del codice
	/// e scrivere qui il nome dell'editore (ed eventualmente l'impronta in <see cref="ExpectedThumbprint"/>).
	/// </summary>
	public static readonly string? ExpectedPublisher = null;

	/// <summary>Facoltativo: impronta del certificato di firma, per accettare solo quel certificato.</summary>
	public static readonly string? ExpectedThumbprint = null;

	/// <summary>
	/// Si può sostituire l'exe solo nella versione pubblicata (un unico file) e solo se la verifica della firma è configurata;
	/// altrimenti «Aggiorna» apre la pagina della release per scaricarla a mano.
	/// </summary>
	public static bool CanInstall => ExpectedPublisher != null && string.IsNullOrEmpty(typeof(SelfUpdate).Assembly.Location) && !string.IsNullOrEmpty(Environment.ProcessPath);

	/// <summary>Perché l'installazione automatica non è disponibile (vuoto se lo è).</summary>
	public static string WhyNoInstall => ExpectedPublisher == null ? "L'installazione automatica è disattivata finché le versioni pubblicate non sono firmate digitalmente: scarica la nuova versione dalla pagina di GitHub." : CanInstall ? "" : "Questa copia di TurboPC non si aggiorna da sola.";

	private static string? OldExePath => Environment.ProcessPath is string exe ? exe + ".old" : null;

	/// <summary>
	/// Legge un numero di versione da un tag («v2.7.1», «2.7.1.4», «v2.7»). Vengono tenuti tutti e quattro i numeri
	/// (quelli mancanti valgono 0), così «2.7.1.1» è più nuova di «2.7.1». Null se il testo non è una versione.
	/// </summary>
	public static Version? ParseVersion(string? text)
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
		if (t.IndexOf('.') < 0 || !Version.TryParse(t, out Version? v))
		{
			return null;
		}
		return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
	}

	/// <summary>Versione da mostrare: tre numeri, o quattro se il quarto non è zero.</summary>
	public static string Display(Version v)
	{
		return v.Revision > 0 ? v.ToString(4) : v.ToString(3);
	}

	/// <summary>Vero se <paramref name="latest"/> è più nuova di <paramref name="current"/> (confronto su quattro numeri).</summary>
	public static bool IsNewer(Version latest, Version current)
	{
		return Normalize(latest) > Normalize(current);
	}

	private static Version Normalize(Version v)
	{
		return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
	}

	/// <summary>Pagina con tutte le versioni pubblicate.</summary>
	public const string ReleasesPage = "https://github.com/" + Repo + "/releases";

	/// <summary>Restituisce l'ultima versione pubblicata se è più nuova di quella in uso, altrimenti null (anche senza rete).</summary>
	public static async Task<ReleaseInfo?> CheckAsync(CancellationToken ct = default)
	{
		return (await CheckDetailedAsync(ct).ConfigureAwait(false)).Release;
	}

	/// <summary>
	/// Controllo con il risultato preciso: versione nuova, già aggiornato, oppure controllo non riuscito (e perché).
	/// Fa una sola richiesta a GitHub, con un limite di 20 secondi.
	/// </summary>
	public static async Task<UpdateCheck> CheckDetailedAsync(CancellationToken ct = default)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(TimeSpan.FromSeconds(20));
		try
		{
			using var req = new HttpRequestMessage(HttpMethod.Get, LatestApi);
			req.Headers.Accept.ParseAdd("application/vnd.github+json");
			using HttpResponseMessage resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
			string body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
			return Interpret((int)resp.StatusCode, body, Current, DateTime.Now);
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			return UpdateCheck.Fail("GitHub non ha risposto in tempo. Controlla la connessione e riprova.", DateTime.Now);
		}
		catch (HttpRequestException)
		{
			return UpdateCheck.Fail("Nessuna connessione a internet, oppure GitHub non è raggiungibile.", DateTime.Now);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			return UpdateCheck.Fail("Controllo non riuscito: " + ex.Message, DateTime.Now);
		}
	}

	/// <summary>Interpreta la risposta di GitHub (senza rete: provata nei test).</summary>
	public static UpdateCheck Interpret(int httpStatus, string? json, Version current, DateTime at)
	{
		if (httpStatus == 403 || httpStatus == 429)
		{
			return UpdateCheck.Fail("GitHub ha limitato i controlli per un po' (troppe richieste da questa rete). Riprova tra un'ora.", at);
		}
		if (httpStatus == 404)
		{
			return UpdateCheck.Fail("Su GitHub non risulta nessuna versione pubblicata.", at);
		}
		if (httpStatus < 200 || httpStatus >= 300)
		{
			return UpdateCheck.Fail("GitHub ha risposto con un errore (codice " + httpStatus + "). Riprova più tardi.", at);
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json ?? "");
			JsonElement root = doc.RootElement;
			string tag = root.TryGetProperty("tag_name", out JsonElement t) ? t.GetString() ?? "" : "";
			Version? latest = ParseVersion(tag);
			if (latest == null)
			{
				return UpdateCheck.Fail("La risposta di GitHub non contiene un numero di versione leggibile.", at);
			}
			if (!IsNewer(latest, current))
			{
				return new UpdateCheck(UpdateStatus.UpToDate, latest, null, "Hai già l'ultima versione (" + Display(current) + ").", at);
			}
			string page = root.TryGetProperty("html_url", out JsonElement h) ? h.GetString() ?? "" : "";
			string notes = root.TryGetProperty("body", out JsonElement b) ? b.GetString() ?? "" : "";
			string exeUrl = "";
			long size = 0;
			if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement asset in assets.EnumerateArray())
				{
					string name = asset.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
					string url = asset.TryGetProperty("browser_download_url", out JsonElement u) ? u.GetString() ?? "" : "";
					if (name.Equals("TurboPC.exe", StringComparison.OrdinalIgnoreCase) && url.StartsWith(DownloadPrefix, StringComparison.Ordinal))
					{
						exeUrl = url;
						size = asset.TryGetProperty("size", out JsonElement s) && s.TryGetInt64(out long l) ? l : 0;
						break;
					}
				}
			}
			var release = new ReleaseInfo(latest, tag, exeUrl, size, page, notes);
			string msg = "È disponibile TurboPC " + Display(latest) + " (ora hai " + Display(current) + ")."
				+ (exeUrl.Length == 0 ? " Nella pagina della versione manca ancora l'exe: riprova tra poco o scaricalo dalla pagina." : "");
			return new UpdateCheck(UpdateStatus.NewVersion, latest, release, msg, at);
		}
		catch (JsonException)
		{
			return UpdateCheck.Fail("La risposta di GitHub non è leggibile.", at);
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
	/// Installa l'exe scaricato solo se la firma è verificata, avvia la nuova versione e aspetta che confermi di essere partita.
	/// Se non conferma rimette la versione precedente. Chi chiama, con esito Confirmed, deve chiudere il programma.
	/// </summary>
	public static InstallReport Install(string downloaded)
	{
		string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Percorso del programma sconosciuto.");
		var installer = new UpdateInstaller(new AuthenticodeVerifier(ExpectedPublisher, ExpectedThumbprint), new WindowsInstallPlatform());
		return installer.Install(exe, downloaded);
	}

	/// <summary>Nome dell'evento con cui la nuova versione conferma di essere partita (dipende dal percorso dell'exe).</summary>
	public static string ConfirmEventName(string exe)
	{
		uint h = 2166136261;
		foreach (char ch in exe.ToLowerInvariant())
		{
			h = (h ^ ch) * 16777619;
		}
		return "Local\\TurboPC-avviato-" + h.ToString("x8");
	}

	/// <summary>La nuova versione, appena avviata dopo un aggiornamento, conferma alla precedente di essere partita.</summary>
	public static void ConfirmStarted()
	{
		try
		{
			if (Environment.ProcessPath is string exe && EventWaitHandle.TryOpenExisting(ConfirmEventName(exe), out EventWaitHandle? ev))
			{
				using (ev)
				{
					ev.Set();
				}
			}
		}
		catch
		{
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
			TryDelete(exe + ".non-partito");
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
