using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;

namespace TurboPC.Core;

public class CategoryStat
{
	public string Name { get; init; } = "";

	public string Icon { get; init; } = "";

	public Brush Brush { get; init; } = Palette.Accent;

	public int Count { get; set; }

	public long Bytes { get; set; }

	public double Percent { get; set; }

	public string BytesText => Fmt.Bytes(Bytes);

	public string Detail => $"{Count:N0} file  •  {Percent:0.#}%";
}

public class FolderStat
{
	public string Name { get; init; } = "";

	public string FullPath { get; init; } = "";

	public long Bytes { get; set; }

	public int Files { get; set; }

	public double Percent { get; set; }

	public string BytesText => Fmt.Bytes(Bytes);

	public string Detail => $"{Files:N0} file  •  {Percent:0.#}% della cartella";
}

public enum SuggestionKind
{
	Info,
	TrashDuplicates,
	OrganizeByType,
	TrashFiles,
	DeleteEmptyFolders
}

public class Suggestion
{
	public string Icon { get; init; } = "";

	public string Title { get; init; } = "";

	public string Detail { get; init; } = "";

	public SuggestionKind Kind { get; init; }

	public string ActionLabel { get; init; } = "";

	public Brush Brush { get; init; } = Palette.Accent;

	public List<string> Paths { get; init; } = new List<string>();

	public long Bytes { get; init; }

	public bool HasAction => Kind != SuggestionKind.Info;

	/// <summary>Per la riorganizzazione: file → cartella di destinazione.</summary>
	public List<(string File, string TargetDir)> Moves { get; init; } = new List<(string, string)>();
}

public class FolderReport
{
	public string Root { get; init; } = "";

	public int FileCount { get; set; }

	public int FolderCount { get; set; }

	public long TotalBytes { get; set; }

	public bool Cancelled { get; set; }

	/// <summary>Falso se la ricerca dei duplicati non è stata chiesta (o è stata interrotta): «nessun duplicato» non si può dire.</summary>
	public bool DuplicatesSearched { get; set; }

	public List<CategoryStat> Categories { get; } = new List<CategoryStat>();

	public List<FolderStat> Subfolders { get; } = new List<FolderStat>();

	public List<FileItem> Largest { get; } = new List<FileItem>();

	public List<DupGroup> Duplicates { get; } = new List<DupGroup>();

	public List<string> EmptyFolders { get; } = new List<string>();

	public List<Suggestion> Suggestions { get; } = new List<Suggestion>();

	public long DuplicateWaste => Duplicates.Sum((DupGroup g) => g.FileSize * Math.Max(0, g.Files.Count - 1));
}

public record MoveRecord(string From, string To);

public static class FolderAnalyzer
{
	private record Cat(string Name, string Icon, string Color, string[] Ext);

	private static readonly Cat[] Cats = new Cat[]
	{
		new Cat("Immagini", "", "#4C8DFF", new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif", ".tif", ".tiff", ".raw", ".cr2", ".nef", ".arw", ".dng", ".svg", ".ico", ".psd" }),
		new Cat("Video", "", "#A78BFA", new[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".m4v", ".webm", ".flv", ".mpg", ".mpeg", ".3gp", ".ts" }),
		new Cat("Musica e audio", "", "#F472B6", new[] { ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".wma", ".opus", ".aiff" }),
		new Cat("Documenti", "", "#34D399", new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".xlsm", ".ppt", ".pptx", ".odt", ".ods", ".odp", ".txt", ".rtf", ".csv", ".md", ".epub", ".msg", ".eml", ".one", ".xps" }),
		new Cat("Archivi compressi", "", "#FBBF24", new[] { ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".tgz", ".cab" }),
		new Cat("Installer e immagini disco", "", "#F87171", new[] { ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".iso", ".img", ".vhd", ".vhdx", ".dmg", ".apk" }),
		new Cat("Progetti e codice", "", "#22D3EE", new[] { ".cs", ".js", ".py", ".java", ".cpp", ".c", ".h", ".html", ".css", ".json", ".xml", ".sql", ".ps1", ".bat", ".sh", ".dwg", ".dxf", ".step", ".stp", ".sldprt", ".sldasm", ".ipt", ".iam" })
	};

	private static readonly Cat Other = new Cat("Altro", "", "#93A0B4", Array.Empty<string>());

	private static readonly Dictionary<string, Cat> ByExt = Cats.SelectMany((Cat c) => c.Ext.Select((string e) => (e, c))).GroupBy(x => x.e, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().c, StringComparer.OrdinalIgnoreCase);

	private static readonly string[] TempExt = { ".tmp", ".temp", ".crdownload", ".part", ".partial", ".download", ".opdownload", ".bak", ".old" };

	private static readonly Regex CopyName = new Regex("(\\(\\d+\\)|\\s-\\sCopia|\\s-\\sCopy|^Copia di |^Copy of )", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private const long DupMinBytes = 102400L;

	private static Cat CategoryOf(string path)
	{
		if (!ByExt.TryGetValue(Path.GetExtension(path), out var c))
		{
			return Other;
		}
		return c;
	}

	private static Brush BrushOf(string hex)
	{
		SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
		b.Freeze();
		return b;
	}

	/// <summary>Cartelle in cui non proponiamo mai di spostare o cancellare file.</summary>
	public static bool IsProtected(string root)
	{
		string full = Path.GetFullPath(root).TrimEnd('\\') + "\\";
		if (Path.GetPathRoot(full)?.Equals(full, StringComparison.OrdinalIgnoreCase) ?? true)
		{
			return true;
		}
		string[] array = new string[]
		{
			Environment.GetFolderPath(Environment.SpecialFolder.Windows),
			Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
			Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
			Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
			Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
		};
		foreach (string p in array)
		{
			if (!string.IsNullOrEmpty(p) && full.StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\') + "\\";
		return full.Equals(profile, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>Quanti file grandi tenere: bastano per filtrarli poi per dimensione senza rileggere il disco.</summary>
	public const int MaxLargest = 200;

	/// <summary>I file più grandi già trovati, da una certa dimensione in su.</summary>
	public static List<FileItem> LargestOver(FolderReport r, long minBytes) => r.Largest.Where((FileItem f) => f.Size >= minBytes).ToList();

	/// <param name="duplicates">Falso per saltare la ricerca dei duplicati, che deve leggere il contenuto dei file.</param>
	public static FolderReport Analyze(string root, CancellationToken ct, Action<string>? progress = null, bool duplicates = true)
	{
		root = Path.GetFullPath(root);
		FolderReport report = new FolderReport { Root = root };
		EnumerationOptions opts = new EnumerationOptions
		{
			IgnoreInaccessible = true,
			RecurseSubdirectories = true,
			AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint,
			ReturnSpecialDirectories = false
		};
		Dictionary<string, CategoryStat> cats = new Dictionary<string, CategoryStat>();
		Dictionary<string, FolderStat> subs = new Dictionary<string, FolderStat>(StringComparer.OrdinalIgnoreCase);
		Dictionary<long, List<FileInfo>> bySize = new Dictionary<long, List<FileInfo>>();
		List<FileInfo> rootFiles = new List<FileInfo>();
		List<FileInfo> tempFiles = new List<FileInfo>();
		List<FileInfo> installers = new List<FileInfo>();
		List<FileInfo> archives = new List<FileInfo>();
		List<FileInfo> copyNamed = new List<FileInfo>();
		long oldBytes = 0L;
		int oldCount = 0;
		DateTime oldLimit = DateTime.Now.AddYears(-2);
		PriorityQueue<FileInfo, long> top = new PriorityQueue<FileInfo, long>();

		foreach (DirectoryInfo d in SafeEnum(() => new DirectoryInfo(root).EnumerateDirectories("*", new EnumerationOptions
		{
			IgnoreInaccessible = true,
			RecurseSubdirectories = false,
			AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint
		})))
		{
			subs[d.Name] = new FolderStat { Name = d.Name, FullPath = d.FullName };
		}

		foreach (FileInfo f in SafeEnum(() => new DirectoryInfo(root).EnumerateFiles("*", opts)))
		{
			if (ct.IsCancellationRequested)
			{
				report.Cancelled = true;
				break;
			}
			long len;
			DateTime mod;
			try
			{
				len = f.Length;
				mod = f.LastWriteTime;
			}
			catch
			{
				continue;
			}
			report.FileCount++;
			report.TotalBytes += len;
			if (report.FileCount % 1500 == 0)
			{
				progress?.Invoke($"Analisi in corso… {report.FileCount:N0} file ({Fmt.Bytes(report.TotalBytes)})");
			}
			Cat cat = CategoryOf(f.Name);
			if (!cats.TryGetValue(cat.Name, out var cs))
			{
				cs = (cats[cat.Name] = new CategoryStat { Name = cat.Name, Icon = cat.Icon, Brush = BrushOf(cat.Color) });
			}
			cs.Count++;
			cs.Bytes += len;

			string dir = f.DirectoryName ?? root;
			bool inRoot = string.Equals(dir.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
			if (inRoot)
			{
				rootFiles.Add(f);
			}
			else
			{
				string rel = Path.GetRelativePath(root, dir);
				string first = rel.Split('\\')[0];
				if (!subs.TryGetValue(first, out var fs))
				{
					fs = (subs[first] = new FolderStat { Name = first, FullPath = Path.Combine(root, first) });
				}
				fs.Bytes += len;
				fs.Files++;
			}

			top.Enqueue(f, len);
			if (top.Count > MaxLargest)
			{
				top.Dequeue();
			}
			if (duplicates && len >= DupMinBytes)
			{
				if (!bySize.TryGetValue(len, out var list))
				{
					list = (bySize[len] = new List<FileInfo>());
				}
				list.Add(f);
			}
			string ext = f.Extension.ToLowerInvariant();
			if (TempExt.Contains(ext) || f.Name.StartsWith("~$", StringComparison.Ordinal))
			{
				tempFiles.Add(f);
			}
			if ((ext == ".exe" || ext == ".msi") && mod < DateTime.Now.AddDays(-30) && LooksLikeDownloadFolder(dir))
			{
				installers.Add(f);
			}
			if (cat.Name == "Archivi compressi")
			{
				archives.Add(f);
			}
			if (CopyName.IsMatch(Path.GetFileNameWithoutExtension(f.Name)))
			{
				copyNamed.Add(f);
			}
			if (mod < oldLimit)
			{
				oldCount++;
				oldBytes += len;
			}
		}

		double total = Math.Max(1L, report.TotalBytes);
		foreach (CategoryStat c in cats.Values.OrderByDescending((CategoryStat c) => c.Bytes))
		{
			c.Percent = 100.0 * c.Bytes / total;
			report.Categories.Add(c);
		}
		report.FolderCount = subs.Count;
		foreach (FolderStat s in subs.Values.Where((FolderStat s) => s.Bytes > 0).OrderByDescending((FolderStat s) => s.Bytes).Take(15))
		{
			s.Percent = 100.0 * s.Bytes / total;
			report.Subfolders.Add(s);
		}
		List<FileInfo> largest = new List<FileInfo>();
		while (top.Count > 0)
		{
			largest.Add(top.Dequeue());
		}
		foreach (FileInfo f in largest.AsEnumerable().Reverse())
		{
			report.Largest.Add(ToItem(f));
		}

		if (duplicates && !ct.IsCancellationRequested)
		{
			progress?.Invoke("Ricerca dei file duplicati…");
			FindDuplicates(bySize, report, ct);
			report.DuplicatesSearched = !ct.IsCancellationRequested;
		}
		if (ct.IsCancellationRequested)
		{
			report.Cancelled = true;
		}
		if (!ct.IsCancellationRequested)
		{
			progress?.Invoke("Ricerca delle cartelle vuote…");
			foreach (DirectoryInfo d in SafeEnum(() => new DirectoryInfo(root).EnumerateDirectories("*", opts)))
			{
				if (ct.IsCancellationRequested)
				{
					break;
				}
				try
				{
					if (!Directory.EnumerateFileSystemEntries(d.FullName).Any())
					{
						report.EmptyFolders.Add(d.FullName);
					}
				}
				catch
				{
				}
			}
		}
		BuildSuggestions(report, rootFiles, tempFiles, installers, archives, copyNamed, oldCount, oldBytes);
		return report;
	}

	private static bool LooksLikeDownloadFolder(string dir)
	{
		string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
		if (!dir.StartsWith(downloads, StringComparison.OrdinalIgnoreCase) && dir.IndexOf("download", StringComparison.OrdinalIgnoreCase) < 0)
		{
			return dir.IndexOf("scaric", StringComparison.OrdinalIgnoreCase) >= 0;
		}
		return true;
	}

	private static IEnumerable<T> SafeEnum<T>(Func<IEnumerable<T>> source)
	{
		IEnumerator<T>? e = null;
		try
		{
			e = source().GetEnumerator();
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
				T current;
				try
				{
					if (!e.MoveNext())
					{
						break;
					}
					current = e.Current;
				}
				catch
				{
					break;
				}
				yield return current;
			}
		}
	}

	private static FileItem ToItem(FileInfo f, DupGroup? g = null)
	{
		DateTime mod = DateTime.MinValue;
		long len = 0L;
		try
		{
			mod = f.LastWriteTime;
			len = f.Length;
		}
		catch
		{
		}
		return new FileItem { FullPath = f.FullName, Size = len, Modified = mod, Group = g };
	}

	private static void FindDuplicates(Dictionary<long, List<FileInfo>> bySize, FolderReport report, CancellationToken ct)
	{
		List<DupGroup> groups = new List<DupGroup>();
		foreach (KeyValuePair<long, List<FileInfo>> kv in bySize.Where((KeyValuePair<long, List<FileInfo>> kv) => kv.Value.Count > 1))
		{
			if (ct.IsCancellationRequested)
			{
				break;
			}
			long size = kv.Key;
			var quick = kv.Value.Select((FileInfo f) => (File: f, Hash: FileScanner.HashOf(f.FullName, 65536L))).Where(x => x.Hash != null).GroupBy(x => x.Hash).Where(g => g.Count() > 1);
			foreach (var q in quick)
			{
				var full = (size <= 65536) ? q.Select(x => (x.File, x.Hash)).GroupBy(x => x.Hash) : q.Select(x => (x.File, Hash: FileScanner.HashOf(x.File.FullName, long.MaxValue))).Where(x => x.Hash != null).GroupBy(x => x.Hash);
				foreach (var g in full.Where(g => g.Count() > 1))
				{
					DupGroup dg = new DupGroup { FileSize = size };
					// La copia da tenere va per prima: la più vecchia, a parità quella col percorso più corto.
					foreach (var x in g.OrderBy(x => SafeTime(x.File)).ThenBy(x => x.File.FullName.Length))
					{
						dg.Files.Add(ToItem(x.File, dg));
					}
					groups.Add(dg);
				}
			}
		}
		report.Duplicates.AddRange(groups.OrderByDescending((DupGroup g) => g.FileSize * (g.Files.Count - 1)).Take(300));
	}

	private static DateTime SafeTime(FileInfo f)
	{
		try
		{
			return f.LastWriteTime;
		}
		catch
		{
			return DateTime.MaxValue;
		}
	}

	private static void BuildSuggestions(FolderReport r, List<FileInfo> rootFiles, List<FileInfo> tempFiles, List<FileInfo> installers, List<FileInfo> archives, List<FileInfo> copyNamed, int oldCount, long oldBytes)
	{
		bool prot = IsProtected(r.Root);

		if (r.Duplicates.Count > 0)
		{
			int copies = r.Duplicates.Sum((DupGroup g) => g.Files.Count - 1);
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Danger,
				Title = $"Elimina {copies:N0} copie duplicate e recupera {Fmt.Bytes(r.DuplicateWaste)}",
				Detail = $"Ci sono {r.Duplicates.Count:N0} gruppi di file identici (stesso contenuto, anche se con nome diverso). Per ogni gruppo viene tenuta la copia più vecchia e le altre vanno nel Cestino. Puoi controllarle una per una nella sezione «Duplicati» qui sotto.",
				Kind = (prot ? SuggestionKind.Info : SuggestionKind.TrashDuplicates),
				ActionLabel = "Sposta le copie nel Cestino",
				Paths = r.Duplicates.SelectMany((DupGroup g) => g.Files.Skip(1).Select((FileItem f) => f.FullPath)).ToList(),
				Bytes = r.DuplicateWaste
			});
		}

		// Riorganizzazione dei file sparsi nella cartella principale.
		List<FileInfo> loose = rootFiles.Where((FileInfo f) => !f.Attributes.HasFlag(FileAttributes.Hidden) && !f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && f.Extension != ".lnk" && f.Extension != ".url").ToList();
		var byCat = loose.GroupBy((FileInfo f) => CategoryOf(f.Name).Name).Where(g => g.Key != Other.Name).ToList();
		if (loose.Count >= 10 && byCat.Count >= 2)
		{
			List<(string, string)> moves = new List<(string, string)>();
			foreach (var g in byCat)
			{
				foreach (FileInfo f in g)
				{
					moves.Add((f.FullName, Path.Combine(r.Root, g.Key)));
				}
			}
			string summary = string.Join(", ", byCat.OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()})"));
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Accent,
				Title = $"Riordina {moves.Count:N0} file sparsi in sottocartelle per tipo",
				Detail = $"Nella cartella principale ci sono {loose.Count:N0} file mescolati. Proposta: {summary}. I file vengono solo spostati (nessuna cancellazione) e puoi annullare l'operazione con un clic.",
				Kind = (prot ? SuggestionKind.Info : SuggestionKind.OrganizeByType),
				ActionLabel = "Riorganizza ora",
				Moves = moves
			});
		}

		if (installers.Count > 0)
		{
			long b = installers.Sum((FileInfo f) => SafeLen(f));
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Warn,
				Title = $"{installers.Count:N0} vecchi installer scaricati ({Fmt.Bytes(b)})",
				Detail = "File .exe/.msi scaricati più di 30 giorni fa: di solito il programma è già installato e l'installer non serve più (si può sempre riscaricare l'ultima versione dal sito ufficiale).",
				Kind = (prot ? SuggestionKind.Info : SuggestionKind.TrashFiles),
				ActionLabel = "Sposta nel Cestino",
				Paths = installers.Select((FileInfo f) => f.FullName).ToList(),
				Bytes = b
			});
		}

		List<FileInfo> extracted = archives.Where((FileInfo a) => Directory.Exists(Path.Combine(a.DirectoryName ?? "", Path.GetFileNameWithoutExtension(a.Name)))).ToList();
		if (extracted.Count > 0)
		{
			long b = extracted.Sum((FileInfo f) => SafeLen(f));
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Warn,
				Title = $"{extracted.Count:N0} archivi già estratti ({Fmt.Bytes(b)})",
				Detail = "Accanto a questi file .zip/.rar/.7z c'è già una cartella con lo stesso nome: il contenuto è stato estratto e l'archivio è probabilmente superfluo.",
				Kind = (prot ? SuggestionKind.Info : SuggestionKind.TrashFiles),
				ActionLabel = "Sposta gli archivi nel Cestino",
				Paths = extracted.Select((FileInfo f) => f.FullName).ToList(),
				Bytes = b
			});
		}

		if (tempFiles.Count > 0)
		{
			long b = tempFiles.Sum((FileInfo f) => SafeLen(f));
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Warn,
				Title = $"{tempFiles.Count:N0} file temporanei o download interrotti ({Fmt.Bytes(b)})",
				Detail = "File .tmp, .crdownload, .part, .bak e file «~$» lasciati da Office: sono residui che si possono eliminare.",
				Kind = (prot ? SuggestionKind.Info : SuggestionKind.TrashFiles),
				ActionLabel = "Sposta nel Cestino",
				Paths = tempFiles.Select((FileInfo f) => f.FullName).ToList(),
				Bytes = b
			});
		}

		if (r.EmptyFolders.Count > 0)
		{
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Accent,
				Title = $"{r.EmptyFolders.Count:N0} cartelle vuote",
				Detail = "Non contengono nulla e rendono più difficile orientarsi: puoi rimuoverle.",
				Kind = (prot ? SuggestionKind.Info : SuggestionKind.DeleteEmptyFolders),
				ActionLabel = "Elimina cartelle vuote",
				Paths = r.EmptyFolders.ToList()
			});
		}

		List<FileItem> huge = r.Largest.Where((FileItem f) => f.Size >= 1073741824L).ToList();
		if (huge.Count > 0)
		{
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Accent,
				Title = $"{huge.Count} file oltre 1 GB ({Fmt.Bytes(huge.Sum((FileItem f) => f.Size))})",
				Detail = "Video, immagini disco o backup molto grandi: se non li usi spesso conviene spostarli su un disco esterno o su OneDrive. Li trovi in «File più grandi».",
				Kind = SuggestionKind.Info
			});
		}

		if (oldCount > 50 && oldBytes > 524288000L)
		{
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Accent,
				Title = $"{oldCount:N0} file non modificati da oltre 2 anni ({Fmt.Bytes(oldBytes)})",
				Detail = "Valuta di raccoglierli in una cartella «Archivio» o di spostarli su un disco esterno: libererai spazio e la cartella sarà più ordinata.",
				Kind = SuggestionKind.Info
			});
		}

		HashSet<string> dupPaths = new HashSet<string>(r.Duplicates.SelectMany((DupGroup g) => g.Files.Select((FileItem f) => f.FullPath)), StringComparer.OrdinalIgnoreCase);
		List<FileInfo> copies2 = copyNamed.Where((FileInfo f) => !dupPaths.Contains(f.FullName)).ToList();
		if (copies2.Count >= 5)
		{
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Accent,
				Title = $"{copies2.Count:N0} file con nomi da copia («(1)», «- Copia»)",
				Detail = "Non sono identici all'originale, quindi sono versioni diverse: controllali e tieni solo quella giusta. Esempi: " + string.Join(", ", copies2.Take(3).Select((FileInfo f) => f.Name)) + ".",
				Kind = SuggestionKind.Info
			});
		}

		FolderStat? big = r.Subfolders.FirstOrDefault();
		if (big != null && big.Percent >= 60.0 && r.Subfolders.Count > 1)
		{
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Accent,
				Title = $"«{big.Name}» occupa il {big.Percent:0}% dello spazio",
				Detail = $"Da sola pesa {big.BytesText}: analizzala a parte per capire cosa contiene.",
				Kind = SuggestionKind.Info
			});
		}

		if (prot)
		{
			r.Suggestions.Insert(0, new Suggestion
			{
				Icon = "",
				Brush = Palette.Warn,
				Title = "Cartella di sistema: solo analisi",
				Detail = "Per sicurezza, nella radice di un disco, nella cartella utente e nelle cartelle di Windows, dei programmi o di AppData TurboPC mostra i suggerimenti ma non sposta né elimina nulla in automatico.",
				Kind = SuggestionKind.Info
			});
		}
		if (r.Suggestions.Count == 0)
		{
			r.Suggestions.Add(new Suggestion
			{
				Icon = "",
				Brush = Palette.Ok,
				Title = "Cartella già in ordine",
				Detail = "Nessun duplicato, file temporaneo o disordine evidente.",
				Kind = SuggestionKind.Info
			});
		}
	}

	private static long SafeLen(FileInfo f)
	{
		try
		{
			return f.Length;
		}
		catch
		{
			return 0L;
		}
	}

	// ---------- Azioni ----------

	public static (int Ok, int Failed) TrashAll(IEnumerable<string> paths)
	{
		int ok = 0;
		int failed = 0;
		foreach (string p in paths)
		{
			try
			{
				FileScanner.SendToRecycleBin(p);
				ok++;
			}
			catch
			{
				failed++;
			}
		}
		return (ok, failed);
	}

	public static (int Ok, int Failed) DeleteEmptyFolders(IEnumerable<string> dirs)
	{
		int ok = 0;
		int failed = 0;
		// Prima le più profonde, così anche i genitori rimasti vuoti si possono togliere.
		foreach (string d in dirs.OrderByDescending((string d) => d.Length))
		{
			try
			{
				if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any())
				{
					Directory.Delete(d);
					ok++;
				}
			}
			catch
			{
				failed++;
			}
		}
		return (ok, failed);
	}

	private static string UndoFile => Path.Combine(History.DataDir, "ultima-riorganizzazione.json");

	public static (int Ok, int Failed) Organize(IEnumerable<(string File, string TargetDir)> moves)
	{
		List<MoveRecord> done = new List<MoveRecord>();
		int failed = 0;
		foreach (var (file, targetDir) in moves)
		{
			try
			{
				if (!File.Exists(file))
				{
					continue;
				}
				Directory.CreateDirectory(targetDir);
				string dest = UniquePath(Path.Combine(targetDir, Path.GetFileName(file)));
				File.Move(file, dest);
				done.Add(new MoveRecord(file, dest));
			}
			catch
			{
				failed++;
			}
		}
		try
		{
			File.WriteAllText(UndoFile, JsonSerializer.Serialize(done));
		}
		catch
		{
		}
		return (done.Count, failed);
	}

	public static bool CanUndo
	{
		get
		{
			try
			{
				return File.Exists(UndoFile);
			}
			catch
			{
				return false;
			}
		}
	}

	public static (int Ok, int Failed) UndoOrganize()
	{
		List<MoveRecord> list;
		try
		{
			list = JsonSerializer.Deserialize<List<MoveRecord>>(File.ReadAllText(UndoFile)) ?? new List<MoveRecord>();
		}
		catch
		{
			return (0, 0);
		}
		int ok = 0;
		int failed = 0;
		HashSet<string> dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (MoveRecord m in list)
		{
			try
			{
				if (File.Exists(m.To) && !File.Exists(m.From))
				{
					File.Move(m.To, m.From);
					ok++;
					dirs.Add(Path.GetDirectoryName(m.To) ?? "");
				}
				else
				{
					failed++;
				}
			}
			catch
			{
				failed++;
			}
		}
		// Rimuove le cartelle create dalla riorganizzazione se sono rimaste vuote.
		DeleteEmptyFolders(dirs.Where((string d) => d.Length > 0));
		try
		{
			File.Delete(UndoFile);
		}
		catch
		{
		}
		return (ok, failed);
	}

	private static string UniquePath(string path)
	{
		if (!File.Exists(path))
		{
			return path;
		}
		string dir = Path.GetDirectoryName(path) ?? "";
		string name = Path.GetFileNameWithoutExtension(path);
		string ext = Path.GetExtension(path);
		for (int i = 2; ; i++)
		{
			string p = Path.Combine(dir, $"{name} ({i}){ext}");
			if (!File.Exists(p))
			{
				return p;
			}
		}
	}
}
