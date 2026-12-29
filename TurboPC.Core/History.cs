using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace TurboPC.Core;

public static class History
{
	public static ObservableCollection<HistoryEntry> Entries { get; } = new ObservableCollection<HistoryEntry>();

	/// <summary>Cartella dei dati della versione normale (anche quando gira quella di collaudo).</summary>
	public static string RealDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TurboPC");

	public static string DataDir
	{
		get
		{
			string text = TestMode.DataDir ?? RealDataDir;
			try
			{
				Directory.CreateDirectory(text);
			}
			catch
			{
			}
			return text;
		}
	}

	private static string FilePath => Path.Combine(DataDir, "cronologia.log");

	public static void Load()
	{
		try
		{
			if (!File.Exists(FilePath))
			{
				return;
			}
			string[] array = File.ReadAllLines(FilePath);
			int num = 0;
			int num2 = array.Length - 1;
			while (num2 >= 0 && num < 300)
			{
				string[] array2 = array[num2].Split('\t');
				if (array2.Length >= 3 && DateTime.TryParse(array2[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result))
				{
					Entries.Add(new HistoryEntry
					{
						Time = result,
						Category = array2[1],
						Message = array2[2]
					});
					num++;
				}
				num2--;
			}
		}
		catch
		{
		}
	}

	public static void Add(string category, string message)
	{
		HistoryEntry entry = new HistoryEntry
		{
			Time = DateTime.Now,
			Category = category,
			Message = message
		};
		try
		{
			string text = message.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
			File.AppendAllText(FilePath, entry.Time.ToString("o", CultureInfo.InvariantCulture) + "\t" + category + "\t" + text + Environment.NewLine);
		}
		catch
		{
		}
		Application current = Application.Current;
		Dispatcher val = ((current != null) ? ((DispatcherObject)current).Dispatcher : null);
		if (val == null)
		{
			return;
		}
		if (val.CheckAccess())
		{
			Entries.Insert(0, entry);
			return;
		}
		val.InvokeAsync((Action)(() =>
		{
			Entries.Insert(0, entry);
		}));
	}

	public static void Clear()
	{
		Entries.Clear();
		try
		{
			File.Delete(FilePath);
		}
		catch
		{
		}
	}
}
