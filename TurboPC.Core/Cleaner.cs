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

	private static IEnumerable<FileInfo> Files(CleanCategory c)
	{
		DateTime now = DateTime.UtcNow;
		foreach (CleanPath item in PathsOf(c))
		{
			string text = Environment.ExpandEnvironmentVariables(item.Dir);
			if (text.Contains('%') || text.Length < 4)
			{
				continue;
			}
			DirectoryInfo directoryInfo = new DirectoryInfo(text);
			if (!directoryInfo.Exists)
			{
				continue;
			}
			foreach (FileInfo item2 in SafeFiles(directoryInfo, item.Pattern, Options(item.Recursive)))
			{
				if (c.MinAge > TimeSpan.Zero)
				{
					try
					{
						if (now - item2.LastWriteTimeUtc < c.MinAge)
						{
							continue;
						}
					}
					catch
					{
						continue;
					}
				}
				yield return item2;
			}
		}
	}

	public static (long Size, int Count) Scan(CleanCategory c)
	{
		if (c.IsRecycleBin)
		{
			try
			{
				Native.SHQUERYRBINFO pSHQueryRBInfo = new Native.SHQUERYRBINFO
				{
					cbSize = Marshal.SizeOf<Native.SHQUERYRBINFO>()
				};
				return (Native.SHQueryRecycleBin(null, ref pSHQueryRBInfo) == 0) ? (Size: pSHQueryRBInfo.i64Size, Count: (int)Math.Min(pSHQueryRBInfo.i64NumItems, 2147483647L)) : (Size: 0L, Count: 0);
			}
			catch
			{
				return (Size: 0L, Count: 0);
			}
		}
		long num = 0L;
		int num2 = 0;
		foreach (FileInfo item in Files(c))
		{
			try
			{
				num += item.Length;
				num2++;
			}
			catch
			{
			}
		}
		return (Size: num, Count: num2);
	}

	public static (long Freed, int Deleted) Clean(CleanCategory c)
	{
		if (c.IsRecycleBin)
		{
			(long, int) tuple = Scan(c);
			try
			{
				Native.SHEmptyRecycleBin(IntPtr.Zero, null, 7u);
			}
			catch
			{
			}
			(long, int) tuple2 = Scan(c);
			return (Freed: Math.Max(0L, tuple.Item1 - tuple2.Item1), Deleted: Math.Max(0, tuple.Item2 - tuple2.Item2));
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
		foreach (FileInfo item in Files(c).ToList())
		{
			try
			{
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
		return (Freed: num, Deleted: num2);
	}
}
