using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace TurboPC.Core;

/// <summary>Esito della verifica dell'exe scaricato.</summary>
public sealed record VerifyResult(bool Ok, string Reason);

/// <summary>Controlla che un exe sia autentico prima di installarlo.</summary>
public interface IUpdateVerifier
{
	VerifyResult Verify(string exePath);
}

/// <summary>
/// Verifica Authenticode: la firma deve essere valida per Windows (catena fino a un'autorità attendibile, file non modificato)
/// e l'editore del certificato deve essere esattamente quello atteso. Un hash scaricato insieme all'exe non basta.
/// </summary>
public sealed class AuthenticodeVerifier : IUpdateVerifier
{
	private readonly string? _publisher;

	private readonly string? _thumbprint;

	/// <param name="expectedPublisher">Nome dell'editore (CN del certificato). Null = verifica non configurata: rifiuta sempre.</param>
	/// <param name="expectedThumbprint">Facoltativo: impronta del certificato, per fissare proprio quel certificato.</param>
	public AuthenticodeVerifier(string? expectedPublisher, string? expectedThumbprint = null)
	{
		_publisher = expectedPublisher;
		_thumbprint = expectedThumbprint;
	}

	/// <summary>
	/// Legge la firma di un exe senza pretendere un editore preciso: valida o no, e chi l'ha firmato.
	/// Serve a mostrare all'utente chi ha firmato un programma prima di avviarlo (per esempio PresentMon).
	/// </summary>
	public static (bool Valid, string Signer, string Detail) Inspect(string exePath)
	{
		if (!File.Exists(exePath))
		{
			return (false, "", "file non trovato");
		}
		int trust = WinTrust.VerifyEmbeddedSignature(exePath);
		if (trust != 0)
		{
			return (false, "", "firma digitale assente o non valida (codice 0x" + trust.ToString("X8") + ")");
		}
		try
		{
#pragma warning disable SYSLIB0057
			using X509Certificate2 cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(exePath));
#pragma warning restore SYSLIB0057
			string subject = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
			return (true, subject, "firmato da «" + subject + "»");
		}
		catch (Exception ex)
		{
			return (false, "", "certificato non leggibile (" + ex.Message + ")");
		}
	}

	public VerifyResult Verify(string exePath)
	{
		if (string.IsNullOrWhiteSpace(_publisher))
		{
			return new VerifyResult(false, "la verifica della firma non è configurata in questa versione");
		}
		if (!File.Exists(exePath))
		{
			return new VerifyResult(false, "file non trovato");
		}
		int trust = WinTrust.VerifyEmbeddedSignature(exePath);
		if (trust != 0)
		{
			return new VerifyResult(false, "firma digitale assente o non valida (codice 0x" + trust.ToString("X8") + ")");
		}
		string subject;
		string thumb;
		try
		{
#pragma warning disable SYSLIB0057
			using X509Certificate2 cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(exePath));
#pragma warning restore SYSLIB0057
			subject = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
			thumb = cert.Thumbprint;
		}
		catch (Exception ex)
		{
			return new VerifyResult(false, "certificato non leggibile (" + ex.Message + ")");
		}
		if (!string.Equals(subject, _publisher, StringComparison.Ordinal))
		{
			return new VerifyResult(false, "firmato da «" + subject + "», non dall'editore atteso");
		}
		if (_thumbprint != null && !string.Equals(thumb, _thumbprint.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
		{
			return new VerifyResult(false, "certificato diverso da quello atteso");
		}
		return new VerifyResult(true, "firmato da «" + subject + "»");
	}

	private static class WinTrust
	{
		private static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

		[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		private struct FileInfoData
		{
			public uint cbStruct;
			public string pcwszFilePath;
			public nint hFile;
			public nint pgKnownSubject;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct TrustData
		{
			public uint cbStruct;
			public nint pPolicyCallbackData;
			public nint pSIPClientData;
			public uint dwUIChoice;
			public uint fdwRevocationChecks;
			public uint dwUnionChoice;
			public nint pFile;
			public uint dwStateAction;
			public nint hWVTStateData;
			public nint pwszURLReference;
			public uint dwProvFlags;
			public uint dwUIContext;
			public nint pSignatureSettings;
		}

		[DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
		private static extern int WinVerifyTrust(nint hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref TrustData data);

		/// <summary>0 = firma incorporata valida e attendibile.</summary>
		public static int VerifyEmbeddedSignature(string path)
		{
			var file = new FileInfoData { cbStruct = (uint)Marshal.SizeOf<FileInfoData>(), pcwszFilePath = path };
			nint pFile = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoData>());
			try
			{
				Marshal.StructureToPtr(file, pFile, false);
				var data = new TrustData
				{
					cbStruct = (uint)Marshal.SizeOf<TrustData>(),
					dwUIChoice = 2,          // WTD_UI_NONE
					fdwRevocationChecks = 0, // WTD_REVOKE_NONE (la catena viene comunque verificata)
					dwUnionChoice = 1,       // WTD_CHOICE_FILE
					pFile = pFile,
					dwStateAction = 1,       // WTD_STATEACTION_VERIFY
					dwProvFlags = 0x1000     // WTD_DISABLE_MD2_MD4
				};
				int result = WinVerifyTrust(-1, GenericVerifyV2, ref data);
				data.dwStateAction = 2;      // WTD_STATEACTION_CLOSE
				WinVerifyTrust(-1, GenericVerifyV2, ref data);
				return result;
			}
			finally
			{
				Marshal.DestroyStructure<FileInfoData>(pFile);
				Marshal.FreeHGlobal(pFile);
			}
		}
	}
}

/// <summary>Esito dell'installazione di un aggiornamento.</summary>
public enum InstallOutcome
{
	/// <summary>L'exe scaricato non è verificabile: non è stato toccato niente.</summary>
	Rejected,
	/// <summary>La nuova versione è partita e ha confermato: la versione in uso può chiudersi.</summary>
	Confirmed,
	/// <summary>La nuova versione non ha confermato: è stata rimessa la versione precedente.</summary>
	RolledBack,
	/// <summary>La nuova versione non ha confermato e nemmeno il ritorno alla precedente è riuscito.</summary>
	RollbackFailed
}

public sealed record InstallReport(InstallOutcome Outcome, string Message);

/// <summary>File e processi usati dall'installazione; nei test sono simulati.</summary>
public interface IInstallPlatform
{
	bool Exists(string path);

	void Move(string from, string to);

	void Delete(string path);

	/// <summary>Avvia la nuova versione e aspetta che confermi di essere partita; falso se non conferma entro il tempo o si chiude prima.</summary>
	bool StartAndWaitForConfirmation(string exe, TimeSpan timeout);
}

/// <summary>
/// Sostituisce l'exe in uso con quello scaricato, solo se verificato.
/// La versione precedente resta accanto («.old») finché la nuova non conferma di essersi avviata;
/// se non conferma, la precedente torna al suo posto.
/// </summary>
public sealed class UpdateInstaller
{
	private readonly IUpdateVerifier _verifier;

	private readonly IInstallPlatform _platform;

	public TimeSpan ConfirmTimeout { get; init; } = TimeSpan.FromSeconds(60.0);

	public UpdateInstaller(IUpdateVerifier verifier, IInstallPlatform platform)
	{
		_verifier = verifier;
		_platform = platform;
	}

	public InstallReport Install(string currentExe, string downloaded)
	{
		VerifyResult v;
		try
		{
			v = _verifier.Verify(downloaded);
		}
		catch (Exception ex)
		{
			v = new VerifyResult(false, ex.Message);
		}
		if (!v.Ok)
		{
			TryDelete(downloaded);
			return new InstallReport(InstallOutcome.Rejected, "Aggiornamento rifiutato: " + v.Reason + ". Il programma in uso non è stato toccato.");
		}
		string old = currentExe + ".old";
		TryDelete(old);
		_platform.Move(currentExe, old);
		try
		{
			_platform.Move(downloaded, currentExe);
		}
		catch
		{
			_platform.Move(old, currentExe);
			throw;
		}
		bool confirmed;
		try
		{
			confirmed = _platform.StartAndWaitForConfirmation(currentExe, ConfirmTimeout);
		}
		catch
		{
			confirmed = false;
		}
		if (confirmed)
		{
			// La copia precedente («.old») la elimina la nuova versione, quando la vecchia si è chiusa.
			return new InstallReport(InstallOutcome.Confirmed, "Nuova versione avviata.");
		}
		try
		{
			string failed = currentExe + ".non-partito";
			TryDelete(failed);
			_platform.Move(currentExe, failed);
			_platform.Move(old, currentExe);
			TryDelete(failed);
			return new InstallReport(InstallOutcome.RolledBack, "La nuova versione non è partita: è stata rimessa quella di prima.");
		}
		catch (Exception ex)
		{
			return new InstallReport(InstallOutcome.RollbackFailed, "La nuova versione non è partita e non è stato possibile rimettere quella di prima (" + ex.Message + "). La copia precedente è in " + old + ".");
		}
	}

	private void TryDelete(string path)
	{
		try
		{
			if (_platform.Exists(path))
			{
				_platform.Delete(path);
			}
		}
		catch
		{
		}
	}
}

/// <summary>File e processi veri. La conferma arriva da un evento con nome che la nuova versione segnala appena avviata.</summary>
public sealed class WindowsInstallPlatform : IInstallPlatform
{
	public bool Exists(string path) => File.Exists(path);

	public void Move(string from, string to) => File.Move(from, to);

	public void Delete(string path) => File.Delete(path);

	public bool StartAndWaitForConfirmation(string exe, TimeSpan timeout)
	{
		using var started = new EventWaitHandle(false, EventResetMode.ManualReset, SelfUpdate.ConfirmEventName(exe));
		using Process? p = Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = true });
		if (p == null)
		{
			return false;
		}
		DateTime until = DateTime.UtcNow + timeout;
		while (DateTime.UtcNow < until)
		{
			if (started.WaitOne(500))
			{
				return true;
			}
			try
			{
				if (p.HasExited)
				{
					return started.WaitOne(0);
				}
			}
			catch
			{
			}
		}
		return false;
	}
}
