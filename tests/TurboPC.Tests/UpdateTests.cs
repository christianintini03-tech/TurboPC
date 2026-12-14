using System;
using System.Collections.Generic;
using System.IO;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

public class VersionTests
{
	[Theory]
	[InlineData("v2.7.1", "2.7.1.0")]
	[InlineData("2.7.1", "2.7.1.0")]
	[InlineData("v2.7.1.4", "2.7.1.4")]
	[InlineData("V2.7", "2.7.0.0")]
	[InlineData("v2.8.0-beta", "2.8.0.0")]
	public void Versioni_lette_con_quattro_numeri(string tag, string expected)
	{
		Assert.Equal(Version.Parse(expected), SelfUpdate.ParseVersion(tag));
	}

	[Theory]
	[InlineData("")]
	[InlineData("ultima")]
	[InlineData("v2")]
	[InlineData("2.x.1")]
	public void Testi_che_non_sono_versioni(string tag)
	{
		Assert.Null(SelfUpdate.ParseVersion(tag));
	}

	[Theory]
	[InlineData("2.7.1.1", "2.7.1", true)]   // il quarto numero conta
	[InlineData("2.7.1", "2.7.1.0", false)]  // stessa versione scritta in due modi
	[InlineData("2.7.1.0", "2.7.1", false)]
	[InlineData("2.7.2", "2.7.1.9", true)]
	[InlineData("2.7.1", "2.7.1.1", false)]
	public void Confronto_tra_versioni(string latest, string current, bool newer)
	{
		Assert.Equal(newer, SelfUpdate.IsNewer(Version.Parse(latest), Version.Parse(current)));
	}

	[Fact]
	public void Versione_mostrata()
	{
		Assert.Equal("2.7.1", SelfUpdate.Display(new Version(2, 7, 1, 0)));
		Assert.Equal("2.7.1.3", SelfUpdate.Display(new Version(2, 7, 1, 3)));
	}
}

public class SignatureTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "TurboPC-test-firma-" + Guid.NewGuid().ToString("N"));

	public SignatureTests()
	{
		Directory.CreateDirectory(_dir);
	}

	public void Dispose()
	{
		try
		{
			Directory.Delete(_dir, recursive: true);
		}
		catch
		{
		}
	}

	[Fact]
	public void Senza_editore_configurato_l_installazione_automatica_e_spenta()
	{
		Assert.Null(SelfUpdate.ExpectedPublisher);
		Assert.False(SelfUpdate.CanInstall);
		Assert.Contains("firmate", SelfUpdate.WhyNoInstall);
		Assert.False(new AuthenticodeVerifier(null).Verify(Environment.ProcessPath!).Ok);
	}

	[Fact]
	public void Exe_non_firmato_viene_rifiutato()
	{
		string fake = Path.Combine(_dir, "TurboPC.exe");
		File.WriteAllBytes(fake, new byte[] { (byte)'M', (byte)'Z', 0, 0, 1, 2, 3 });

		VerifyResult r = new AuthenticodeVerifier("TurboPC").Verify(fake);

		Assert.False(r.Ok);
	}

	[Fact]
	public void Firma_valida_ma_di_un_altro_editore_viene_rifiutata()
	{
		string signed = @"C:\Program Files\dotnet\dotnet.exe"; // firmato da «.NET», solo letto
		Assert.True(File.Exists(signed), "serve un file firmato di riferimento");

		Assert.True(new AuthenticodeVerifier(".NET").Verify(signed).Ok);           // la verifica funziona
		Assert.False(new AuthenticodeVerifier("TurboPC").Verify(signed).Ok);       // editore sbagliato
		Assert.False(new AuthenticodeVerifier(".NET", "00112233445566778899AABBCCDDEEFF00112233").Verify(signed).Ok); // certificato diverso
	}

	[Fact]
	public void Hash_scaricato_accanto_all_exe_non_basta()
	{
		// Un exe non firmato con accanto il suo hash corretto resta non verificabile.
		string fake = Path.Combine(_dir, "TurboPC.exe");
		File.WriteAllBytes(fake, new byte[] { (byte)'M', (byte)'Z', 9, 9 });
		string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(fake)));
		File.WriteAllText(fake + ".sha256", hash);

		Assert.False(new AuthenticodeVerifier("TurboPC").Verify(fake).Ok);
	}
}

/// <summary>Verifica simulata: accetta o rifiuta a comando.</summary>
internal sealed class FakeVerifier : IUpdateVerifier
{
	public bool Accept;
	public VerifyResult Verify(string exePath) => new VerifyResult(Accept, Accept ? "ok" : "firma non verificabile");
}

/// <summary>Sostituzione dell'exe su file temporanei veri; l'avvio della nuova versione è simulato.</summary>
internal sealed class TempFilePlatform : IInstallPlatform
{
	public bool Confirms;
	public List<string> StartedExe = new List<string>();
	public string? ContentWhenStarted;

	public bool Exists(string path) => File.Exists(path);

	public void Move(string from, string to) => File.Move(from, to);

	public void Delete(string path) => File.Delete(path);

	public bool StartAndWaitForConfirmation(string exe, TimeSpan timeout)
	{
		StartedExe.Add(exe);
		ContentWhenStarted = File.ReadAllText(exe);
		// Mentre la nuova versione parte, la precedente deve essere ancora conservata.
		if (!File.Exists(exe + ".old"))
		{
			throw new InvalidOperationException("la versione precedente non è stata conservata");
		}
		return Confirms;
	}
}

public class InstallerTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "TurboPC-test-aggiorna-" + Guid.NewGuid().ToString("N"));
	private readonly string _exe;
	private readonly string _download;

	public InstallerTests()
	{
		Directory.CreateDirectory(_dir);
		_exe = Path.Combine(_dir, "TurboPC.exe");
		_download = Path.Combine(_dir, "TurboPC.update.exe");
		File.WriteAllText(_exe, "versione vecchia");
		File.WriteAllText(_download, "versione nuova");
	}

	public void Dispose()
	{
		try
		{
			Directory.Delete(_dir, recursive: true);
		}
		catch
		{
		}
	}

	[Fact]
	public void Aggiornamento_non_verificabile_viene_rifiutato_senza_toccare_niente()
	{
		var platform = new TempFilePlatform { Confirms = true };

		InstallReport r = new UpdateInstaller(new FakeVerifier { Accept = false }, platform).Install(_exe, _download);

		Assert.Equal(InstallOutcome.Rejected, r.Outcome);
		Assert.Equal("versione vecchia", File.ReadAllText(_exe));
		Assert.False(File.Exists(_exe + ".old"));
		Assert.False(File.Exists(_download)); // il file non verificato viene eliminato
		Assert.Empty(platform.StartedExe);
	}

	[Fact]
	public void Aggiornamento_reale_rifiutato_con_la_verifica_vera_non_configurata()
	{
		var platform = new TempFilePlatform { Confirms = true };

		InstallReport r = new UpdateInstaller(new AuthenticodeVerifier(SelfUpdate.ExpectedPublisher), platform).Install(_exe, _download);

		Assert.Equal(InstallOutcome.Rejected, r.Outcome);
		Assert.Equal("versione vecchia", File.ReadAllText(_exe));
		Assert.Empty(platform.StartedExe);
	}

	[Fact]
	public void Nuova_versione_confermata_la_precedente_resta_finche_non_si_chiude()
	{
		var platform = new TempFilePlatform { Confirms = true };

		InstallReport r = new UpdateInstaller(new FakeVerifier { Accept = true }, platform).Install(_exe, _download);

		Assert.Equal(InstallOutcome.Confirmed, r.Outcome);
		Assert.Equal("versione nuova", platform.ContentWhenStarted);
		Assert.Equal("versione nuova", File.ReadAllText(_exe));
		Assert.Equal("versione vecchia", File.ReadAllText(_exe + ".old")); // eliminata solo dalla nuova versione, dopo
	}

	[Fact]
	public void Nuova_versione_che_non_conferma_rimette_la_precedente()
	{
		var platform = new TempFilePlatform { Confirms = false };

		InstallReport r = new UpdateInstaller(new FakeVerifier { Accept = true }, platform).Install(_exe, _download);

		Assert.Equal(InstallOutcome.RolledBack, r.Outcome);
		Assert.Equal("versione vecchia", File.ReadAllText(_exe));
		Assert.False(File.Exists(_exe + ".old"));
		Assert.False(File.Exists(_exe + ".non-partito"));
	}
}
