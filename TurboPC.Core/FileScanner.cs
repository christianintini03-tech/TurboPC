using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.VisualBasic.FileIO;

namespace TurboPC.Core;

public static class FileScanner
{
	private static EnumerationOptions Options => new EnumerationOptions
	{
		IgnoreInaccessible = true,
		RecurseSubdirectories = true,
		AttributesToSkip = (FileAttributes.System | FileAttributes.ReparsePoint),
		ReturnSpecialDirectories = false
	};

	private static IEnumerable<FileInfo> Walk(string root, CancellationToken ct)
	{
		IEnumerator<FileInfo> e = null;
		try
		{
			e = new DirectoryInfo(root).EnumerateFiles("*", Options).GetEnumerator();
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
			while (!ct.IsCancellationRequested)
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

	public static List<FileItem> FindLarge(string root, long minBytes, int max, CancellationToken ct, Action<int>? progress = null)
	{
		List<FileItem> list = new List<FileItem>();
		int num = 0;
		foreach (FileInfo item in Walk(root, ct))
		{
			if (++num % 2000 == 0)
			{
				progress?.Invoke(num);
			}
			try
			{
				if (item.Length >= minBytes)
				{
					list.Add(new FileItem
					{
						FullPath = item.FullName,
						Size = item.Length,
						Modified = item.LastWriteTime
					});
				}
			}
			catch
			{
			}
		}
		return list.OrderByDescending((FileItem x) => x.Size).Take(max).ToList();
	}

	public static List<DupGroup> FindDuplicates(string root, long minBytes, CancellationToken ct, Action<int>? progress = null)
	{
		Dictionary<long, List<FileInfo>> dictionary = new Dictionary<long, List<FileInfo>>();
		int num = 0;
		foreach (FileInfo item in Walk(root, ct))
		{
			if (++num % 2000 == 0)
			{
				progress?.Invoke(num);
			}
			try
			{
				long length = item.Length;
				if (length >= minBytes)
				{
					if (!dictionary.TryGetValue(length, out var value))
					{
						value = (dictionary[length] = new List<FileInfo>());
					}
					value.Add(item);
				}
			}
			catch
			{
			}
		}
		List<DupGroup> list2 = new List<DupGroup>();
		foreach (KeyValuePair<long, List<FileInfo>> sizeGroup in dictionary.Where((KeyValuePair<long, List<FileInfo>> kv) => kv.Value.Count > 1))
		{
			if (ct.IsCancellationRequested)
			{
				break;
			}
			foreach (IGrouping<string, (FileInfo, string)> item2 in from f in sizeGroup.Value
				select (File: f, Hash: HashOf(f.FullName, 65536L)) into x
				where x.Hash != null
				group x by x.Hash into g
				where g.Count() > 1
				select g)
			{
				if (ct.IsCancellationRequested)
				{
					break;
				}
				foreach (IGrouping<string, (FileInfo, string)> item3 in from x in item2.Select(((FileInfo File, string Hash) x) => (File: x.File, Hash: (sizeGroup.Key <= 65536) ? x.Hash : HashOf(x.File.FullName, long.MaxValue)))
					where x.Hash != null
					group x by x.Hash into g
					where g.Count() > 1
					select g)
				{
					DupGroup dupGroup = new DupGroup
					{
						FileSize = sizeGroup.Key
					};
					foreach (var item4 in item3)
					{
						DateTime modified = DateTime.MinValue;
						try
						{
							modified = item4.Item1.LastWriteTime;
						}
						catch
						{
						}
						dupGroup.Files.Add(new FileItem
						{
							FullPath = item4.Item1.FullName,
							Size = sizeGroup.Key,
							Modified = modified,
							Group = dupGroup
						});
					}
					list2.Add(dupGroup);
				}
			}
		}
		return list2.OrderByDescending((DupGroup g) => g.FileSize * (g.Files.Count - 1)).Take(200).ToList();
	}

	internal static string? HashOf(string path, long maxBytes)
	{
		try
		{
			using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
			using SHA256 sHA = SHA256.Create();
			byte[] array = new byte[65536];
			long num = maxBytes;
			while (num > 0)
			{
				int num2 = fileStream.Read(array, 0, (int)Math.Min(array.Length, num));
				if (num2 <= 0)
				{
					break;
				}
				sHA.TransformBlock(array, 0, num2, null, 0);
				num -= num2;
			}
			sHA.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
			return Convert.ToHexString(sHA.Hash);
		}
		catch
		{
			return null;
		}
	}

	public static void SendToRecycleBin(string path)
	{
		FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
	}
}
