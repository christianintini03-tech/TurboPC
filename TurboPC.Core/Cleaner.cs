using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace TurboPC.Core;

public static class Cleaner
{
	public static List<CleanCategory> BuildCategories()
	{
		List<CleanCategory> list = new List<CleanCategory>
		{
			new CleanCategory
			{
				Key = "temp_user",
				Icon = "\ue74d",
				Name = "File temporanei dell'utente",
				DefaultSelected = true,
				WhatItDoes = "Elimina i file che programmi e installazioni lasciano nella cartella Temp del tuo profilo.",
				Benefit = "Recupera spazio (spesso diversi GB). I programmi li ricreano da soli quando servono.",
				MinAge = TimeSpan.FromHours(2),
				Paths = 
				{
					new CleanPath("%TEMP%")
				}
			},
			new CleanCategory
			{
				Key = "temp_win",
				Icon = "\ue74d",
				Name = "File temporanei di Windows",
				DefaultSelected = true,
				WhatItDoes = "Svuota la cartella Temp di sistema usata da Windows, servizi e programmi di installazione.",
				Benefit = "Recupera spazio sul disco di sistema senza toccare dati o programmi.",
				MinAge = TimeSpan.FromHours(2),
				Paths = 
				{
					new CleanPath("%WINDIR%\\Temp")
				}
			},
			new CleanCategory
			{
				Key = "wu_cache",
				Icon = "\ue895",
				Name = "Cache di Windows Update",
				DefaultSelected = true,
				WhatItDoes = "Elimina i pacchetti di aggiornamento già scaricati e installati rimasti in SoftwareDistribution.",
				Benefit = "Può liberare da centinaia di MB a molti GB e spesso sblocca aggiornamenti che non si installano.",
				Paths = 
				{
					new CleanPath("%WINDIR%\\SoftwareDistribution\\Download")
				},
				Before = () =>
				{
					Cmd.Run("net.exe", "stop wuauserv /y");
				}
			},
			new CleanCategory
			{
				Key = "delivery_opt",
				Icon = "\ue895",
				Name = "Cache di Ottimizzazione recapito",
				DefaultSelected = true,
				WhatItDoes = "Rimuove le copie degli aggiornamenti conservate per essere condivise con altri PC.",
				Benefit = "Spazio recuperato senza alcun effetto sul tuo PC.",
				Paths = 
				{
					new CleanPath("%WINDIR%\\ServiceProfiles\\NetworkService\\AppData\\Local\\Microsoft\\Windows\\DeliveryOptimization\\Cache")
				}
			},
			new CleanCategory
			{
				Key = "browser",
				Icon = "\ue774",
				Name = "Cache dei browser",
				DefaultSelected = true,
				WhatItDoes = "Svuota la cache di Chrome, Edge, Firefox, Brave, Vivaldi e Opera (immagini e file dei siti già visitati).",
				Benefit = "Di solito è la voce che libera più spazio. NON tocca password, cronologia, preferiti né accessi ai siti.",
				DynamicPaths = BrowserCaches
			},
			new CleanCategory
			{
				Key = "wer",
				Icon = "\ue7ba",
				Name = "Segnalazioni errori di Windows",
				DefaultSelected = true,
				WhatItDoes = "Elimina i report sui blocchi dei programmi già archiviati o in attesa di invio.",
				Benefit = "Spazio recuperato; i report servono solo per la diagnostica da parte di Microsoft.",
				Paths = 
				{
					new CleanPath("%PROGRAMDATA%\\Microsoft\\Windows\\WER\\ReportArchive"),
					new CleanPath("%PROGRAMDATA%\\Microsoft\\Windows\\WER\\ReportQueue"),
					new CleanPath("%LOCALAPPDATA%\\Microsoft\\Windows\\WER")
				}
			},
			new CleanCategory
			{
				Key = "dumps",
				Icon = "\ue7ba",
				Name = "File di dump della memoria",
				DefaultSelected = true,
				WhatItDoes = "Elimina le «fotografie» della memoria salvate dopo una schermata blu o il blocco di un programma.",
				Benefit = "Possono occupare anche diversi GB. Servono solo se stai indagando su un crash.",
				Paths = 
				{
					new CleanPath("%WINDIR%\\Minidump"),
					new CleanPath("%WINDIR%", "MEMORY.DMP", Recursive: false),
					new CleanPath("%LOCALAPPDATA%\\CrashDumps")
				}
			},
			new CleanCategory
			{
				Key = "logs",
				Icon = "\ue8a5",
				Name = "Log di sistema",
				DefaultSelected = true,
				WhatItDoes = "Elimina i vecchi file di log della manutenzione di Windows (CBS e DISM).",
				Benefit = "Spazio recuperato; Windows ne crea di nuovi quando servono.",
				MinAge = TimeSpan.FromDays(1),
				Paths = 
				{
					new CleanPath("%WINDIR%\\Logs\\CBS"),
					new CleanPath("%WINDIR%\\Logs\\DISM")
				}
			},
			new CleanCategory
			{
				Key = "recycle",
				Icon = "\ue74d",
				Name = "Cestino",
				IsRecycleBin = true,
				WhatItDoes = "Svuota definitivamente il Cestino di tutti i dischi.",
				Benefit = "Lo spazio dei file cancellati torna davvero disponibile. Attenzione: non potrai più recuperarli."
			},
			new CleanCategory
			{
				Key = "thumbs",
				Icon = "\ue91b",
				Name = "Cache delle miniature",
				WhatItDoes = "Elimina le anteprime di foto e video salvate da Esplora file.",
				Benefit = "Libera spazio e corregge miniature sbagliate. La prima apertura delle cartelle con molte foto sarà più lenta.",
				Paths = 
				{
					new CleanPath("%LOCALAPPDATA%\\Microsoft\\Windows\\Explorer", "thumbcache_*.db", Recursive: false)
				}
			},
			new CleanCategory
			{
				Key = "shaders",
				Icon = "\ue7fc",
				Name = "Cache shader della scheda video",
				WhatItDoes = "Elimina gli shader già compilati da DirectX e dai driver NVIDIA/AMD.",
				Benefit = "Risolve artefatti grafici o scatti dopo un aggiornamento dei driver. I giochi li ricompilano al primo avvio (caricamento iniziale più lento).",
				Paths = 
				{
					new CleanPath("%LOCALAPPDATA%\\D3DSCache"),
					new CleanPath("%LOCALAPPDATA%\\NVIDIA\\DXCache"),
					new CleanPath("%LOCALAPPDATA%\\NVIDIA\\GLCache"),
					new CleanPath("%LOCALAPPDATA%\\AMD\\DxCache")
				}
			}
		};
		foreach (CleanCategory item in list)
		{
			item.IsSelected = item.DefaultSelected;
		}
		return list;
	}

	private static List<CleanPath> BrowserCaches()
	{
		List<CleanPath> list = new List<CleanPath>();
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		string[] array = new string[4] { "Google\\Chrome\\User Data", "Microsoft\\Edge\\User Data", "BraveSoftware\\Brave-Browser\\User Data", "Vivaldi\\User Data" };
		string[] array2 = new string[3] { "Cache", "Code Cache", "GPUCache" };
		string[] array3 = array;
		foreach (string path in array3)
		{
			string text = Path.Combine(folderPath, path);
			try
			{
				if (!Directory.Exists(text))
				{
					continue;
				}
				string[] directories = Directory.GetDirectories(text);
				foreach (string text2 in directories)
				{
					string fileName = Path.GetFileName(text2);
					if (!(fileName != "Default") || fileName.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
					{
						string[] array4 = array2;
						foreach (string path2 in array4)
						{
							list.Add(new CleanPath(Path.Combine(text2, path2)));
						}
					}
				}
				list.Add(new CleanPath(Path.Combine(text, "ShaderCache")));
				list.Add(new CleanPath(Path.Combine(text, "GrShaderCache")));
			}
			catch
			{
			}
		}
		try
		{
			string path3 = Path.Combine(folderPath, "Mozilla\\Firefox\\Profiles");
			if (Directory.Exists(path3))
			{
				array3 = Directory.GetDirectories(path3);
				foreach (string path4 in array3)
				{
					list.Add(new CleanPath(Path.Combine(path4, "cache2")));
				}
			}
		}
		catch
		{
		}
		string path5 = Path.Combine(folderPath, "Opera Software\\Opera Stable");
		array3 = array2;
		foreach (string path6 in array3)
		{
			list.Add(new CleanPath(Path.Combine(path5, path6)));
		}
		return list;
	}

	private static EnumerationOptions Options(bool recursive)
	{
		return new EnumerationOptions
		{
			IgnoreInaccessible = true,
			RecurseSubdirectories = recursive,
			AttributesToSkip = FileAttributes.ReparsePoint,
			ReturnSpecialDirectories = false
		};
	}

	private static List<CleanPath> PathsOf(CleanCategory c)
	{
		List<CleanPath> list = new List<CleanPath>(c.Paths);
		if (c.DynamicPaths != null)
		{
			try
			{
				list.AddRange(c.DynamicPaths());
			}
			catch
			{
			}
		}
		return list;
	}

	private static IEnumerable<FileInfo> SafeFiles(DirectoryInfo dir, string pattern, EnumerationOptions opts)
	{
		IEnumerator<FileInfo> e = null;
		try
		{
			e = dir.EnumerateFiles(pattern, opts).GetEnumerator();
		}
		catch
		{
		}
		if (e == null)
		{
			yield break;
		}
		using (e)
		{
			while (true)
			{
				FileInfo fileInfo = null;
				bool flag;
				try
				{
					flag = e.MoveNext();
					if (flag)
					{
						fileInfo = e.Current;
					}
				}
				catch
				{
					flag = false;
				}
				if (!flag || fileInfo == null)
				{
					break;
				}
				yield return fileInfo;
			}
		}
	}

	private sealed record Collected(List<FileInfo> Files, int Ignored);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern int GetLongPathName(string shortPath, System.Text.StringBuilder longPath, int size);

	/// <summary>Cartella con il nome lungo (per esempio %TEMP% spesso è «C:\Users\NOME~1\...»), così due percorsi uguali si riconoscono.</summary>
	private static string LongPath(string dir)
	{
		try
		{
			var sb = new System.Text.StringBuilder(1024);
			int n = GetLongPathName(dir, sb, sb.Capacity);
			return n > 0 && n < sb.Capacity ? sb.ToString(0, n) : dir;
		}
		catch
		{
			return dir;
		}
	}

	/// <summary>
	/// Tutti i file da pulire di una categoria, ciascuno una volta sola anche se due percorsi si sovrappongono
	/// (per esempio una cartella e una sua sottocartella). Conta i file ignorati: troppo recenti o non leggibili.
	/// I collegamenti (punti di reparse) non vengono seguiti né elencati.
	/// </summary>
	private static Collected Collect(CleanCategory c)
	{
		DateTime now = DateTime.UtcNow;
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var files = new List<FileInfo>();
		int ignored = 0;
		foreach (CleanPath item in PathsOf(c))
		{
			string text = Environment.ExpandEnvironmentVariables(item.Dir);
			if (text.Contains('%') || text.Length < 4)
			{
				continue;
			}
			string root;
			try
			{
				root = Path.GetFullPath(LongPath(text));
			}
			catch
			{
				continue;
			}
			DirectoryInfo directoryInfo = new DirectoryInfo(root);
			if (!directoryInfo.Exists)
			{
				continue;
			}
			try
			{
				if ((directoryInfo.Attributes & FileAttributes.ReparsePoint) != 0)
				{
					continue; // la cartella stessa è un collegamento: non si segue
				}
			}
			catch
			{
				continue;
			}
			foreach (FileInfo item2 in SafeFiles(directoryInfo, item.Pattern, Options(item.Recursive)))
			{
				string full;
				try
				{
					full = Path.GetFullPath(item2.FullName);
				}
				catch
				{
					ignored++;
					continue;
				}
				if (!seen.Add(full))
				{
					continue; // già trovato da un altro percorso
				}
				try
				{
					if (c.MinAge > TimeSpan.Zero && now - item2.LastWriteTimeUtc < c.MinAge)
					{
						ignored++; // troppo recente: potrebbe essere in uso
						continue;
					}
					_ = item2.Length;
				}
				catch
				{
					ignored++;
					continue;
				}
				files.Add(item2);
			}
		}
		return new Collected(files, ignored);
	}

	public static CleanScan Scan(CleanCategory c)
	{
		if (c.IsRecycleBin)
		{
			try
			{
				Native.SHQUERYRBINFO pSHQueryRBInfo = new Native.SHQUERYRBINFO
				{
					cbSize = Marshal.SizeOf<Native.SHQUERYRBINFO>()
				};
				return (Native.SHQueryRecycleBin(null, ref pSHQueryRBInfo) == 0) ? new CleanScan(pSHQueryRBInfo.i64Size, (int)Math.Min(pSHQueryRBInfo.i64NumItems, 2147483647L), 0) : new CleanScan(0L, 0, 0);
			}
			catch
			{
				return new CleanScan(0L, 0, 0);
			}
		}
		Collected files = Collect(c);
		long size = 0L;
		int count = 0;
		int ignored = files.Ignored;
		foreach (FileInfo f in files.Files)
		{
			try
			{
				size += f.Length;
				count++;
			}
			catch
			{
				ignored++;
			}
		}
		return new CleanScan(size, count, ignored);
	}

	public static CleanResult Clean(CleanCategory c)
	{
		if (c.IsRecycleBin)
		{
			CleanScan before = Scan(c);
			try
			{
				Native.SHEmptyRecycleBin(IntPtr.Zero, null, 7u);
			}
			catch
			{
			}
			CleanScan after = Scan(c);
			return new CleanResult(Math.Max(0L, before.Size - after.Size), Math.Max(0, before.Count - after.Count), after.Count, 0);
		}
		try
		{
			c.Before?.Invoke();
		}
		catch
		{
		}
		long num = 0L;
		int num2 = 0;
		int notRemoved = 0;
		Collected files = Collect(c);
		foreach (FileInfo item in files.Files)
		{
			try
			{
				item.Refresh();
				if (!item.Exists)
				{
					continue; // sparito nel frattempo
				}
				if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
				{
					notRemoved++; // diventato un collegamento: non si segue
					continue;
				}
				long length = item.Length;
				if ((item.Attributes & FileAttributes.ReadOnly) != 0)
				{
					item.Attributes = FileAttributes.Normal;
				}
				item.Delete();
				num += length;
				num2++;
			}
			catch
			{
				notRemoved++; // in uso o senza permessi
			}
		}
		foreach (CleanPath item2 in PathsOf(c))
		{
			if (!item2.Recursive)
			{
				continue;
			}
			try
			{
				string text = Environment.ExpandEnvironmentVariables(item2.Dir);
				if (text.Contains('%') || text.Length < 4)
				{
					continue;
				}
				DirectoryInfo directoryInfo = new DirectoryInfo(text);
				if (!directoryInfo.Exists)
				{
					continue;
				}
				foreach (DirectoryInfo item3 in (from d in directoryInfo.EnumerateDirectories("*", Options(recursive: true))
					orderby d.FullName.Length descending
					select d).ToList())
				{
					try
					{
						item3.Delete(recursive: false);
					}
					catch
					{
					}
				}
			}
			catch
			{
			}
		}
		return new CleanResult(num, num2, notRemoved, files.Ignored);
	}
}
