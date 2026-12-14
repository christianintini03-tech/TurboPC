using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>La pulizia lavora solo in una cartella temporanea creata per ogni test.</summary>
public class CleanerTests : IDisposable
{
	private readonly string _root = Path.Combine(Path.GetTempPath(), "TurboPC-test-pulizia-" + Guid.NewGuid().ToString("N"));

	public CleanerTests()
	{
		Directory.CreateDirectory(_root);
	}

	public void Dispose()
	{
		try
		{
			// Prima le giunzioni (senza seguirle), poi il resto.
			foreach (string d in Directory.GetDirectories(_root, "*", SearchOption.AllDirectories))
			{
				if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0)
				{
					Directory.Delete(d);
				}
			}
			Directory.Delete(_root, recursive: true);
		}
		catch
		{
		}
	}

	private string Write(string relative, int bytes, TimeSpan? age = null)
	{
		string path = Path.Combine(_root, relative);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllBytes(path, new byte[bytes]);
		File.SetLastWriteTimeUtc(path, DateTime.UtcNow - (age ?? TimeSpan.FromDays(3)));
		return path;
	}

	private static CleanCategory Category(TimeSpan minAge, params CleanPath[] paths)
	{
		var c = new CleanCategory { Key = "test", Name = "Test", MinAge = minAge };
		c.Paths.AddRange(paths);
		return c;
	}

	[Fact]
	public void File_trovato_da_due_percorsi_sovrapposti_conta_una_volta()
	{
		string file = Write(@"cache\sotto\a.bin", 5);
		CleanCategory c = Category(TimeSpan.Zero,
			new CleanPath(Path.Combine(_root, "cache")),
			new CleanPath(Path.Combine(_root, @"cache\sotto")),
			new CleanPath(Path.Combine(_root, @"CACHE\sotto\")),          // stesso percorso, maiuscole e barra finale diverse
			new CleanPath(Path.Combine(_root, @"cache\sotto\..\sotto")));  // stesso percorso scritto in altro modo

		CleanScan scan = Cleaner.Scan(c);
		Assert.Equal(1, scan.Count);
		Assert.Equal(5, scan.Size);

		CleanResult result = Cleaner.Clean(c);
		Assert.Equal(1, result.Deleted);
		Assert.Equal(5, result.Freed);
		Assert.Equal(0, result.NotRemoved);
		Assert.False(File.Exists(file));
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetShortPathName(string longPath, StringBuilder shortPath, int size);

	[Fact]
	public void Nome_corto_e_nome_lungo_della_stessa_cartella_contano_una_volta()
	{
		Write(@"Cartella con nome lungo\b.bin", 7);
		string longDir = Path.Combine(_root, "Cartella con nome lungo");
		var sb = new StringBuilder(1024);
		int n = GetShortPathName(longDir, sb, sb.Capacity);
		string shortDir = n > 0 ? sb.ToString(0, n) : longDir; // se il disco non ha nomi corti il test resta valido (stesso percorso)

		CleanScan scan = Cleaner.Scan(Category(TimeSpan.Zero, new CleanPath(longDir), new CleanPath(shortDir)));

		Assert.Equal(1, scan.Count);
		Assert.Equal(7, scan.Size);
	}

	[Fact]
	public void File_bloccato_non_viene_rimosso_ed_e_contato()
	{
		string locked = Write(@"c\bloccato.bin", 10);
		string free = Write(@"c\libero.bin", 3);
		CleanCategory c = Category(TimeSpan.Zero, new CleanPath(Path.Combine(_root, "c")));

		CleanResult result;
		using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			result = Cleaner.Clean(c);
		}

		Assert.Equal(1, result.Deleted);
		Assert.Equal(3, result.Freed);
		Assert.Equal(1, result.NotRemoved);
		Assert.True(File.Exists(locked));
		Assert.False(File.Exists(free));
	}

	[Fact]
	public void File_troppo_recenti_sono_ignorati_e_contati()
	{
		string recent = Write(@"t\nuovo.tmp", 4, TimeSpan.FromMinutes(5));
		Write(@"t\vecchio.tmp", 6, TimeSpan.FromDays(2));
		CleanCategory c = Category(TimeSpan.FromHours(2), new CleanPath(Path.Combine(_root, "t")));

		CleanScan scan = Cleaner.Scan(c);
		Assert.Equal(1, scan.Count);
		Assert.Equal(6, scan.Size);
		Assert.Equal(1, scan.Ignored);

		CleanResult result = Cleaner.Clean(c);
		Assert.Equal(1, result.Deleted);
		Assert.Equal(1, result.Ignored);
		Assert.True(File.Exists(recent));
	}

	[Fact]
	public void Il_filtro_sul_nome_resta_valido()
	{
		Write(@"f\thumbcache_32.db", 8);
		Write(@"f\importante.db", 9);
		Write(@"f\sotto\thumbcache_64.db", 1);

		CleanScan scan = Cleaner.Scan(Category(TimeSpan.Zero, new CleanPath(Path.Combine(_root, "f"), "thumbcache_*.db", Recursive: false)));

		Assert.Equal(1, scan.Count);
		Assert.Equal(8, scan.Size);
	}

	[Fact]
	public void Le_giunzioni_non_vengono_seguite()
	{
		string outside = Write(@"fuori\prezioso.bin", 50);
		Write(@"dentro\cache.bin", 2);
		string junction = Path.Combine(_root, @"dentro\collegamento");
		string outsideDir = Path.Combine(_root, "fuori");
		using (Process p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + junction + "\" \"" + outsideDir + "\"") { CreateNoWindow = true, UseShellExecute = false })!)
		{
			p.WaitForExit();
		}
		Assert.True(Directory.Exists(junction), "giunzione di prova non creata");

		CleanCategory c = Category(TimeSpan.Zero, new CleanPath(Path.Combine(_root, "dentro")));
		CleanScan scan = Cleaner.Scan(c);
		Assert.Equal(1, scan.Count);
		Assert.Equal(2, scan.Size);

		Cleaner.Clean(c);
		Assert.True(File.Exists(outside));

		// Anche una voce che punta direttamente alla giunzione non viene seguita.
		CleanScan direct = Cleaner.Scan(Category(TimeSpan.Zero, new CleanPath(junction)));
		Assert.Equal(0, direct.Count);
	}
}
