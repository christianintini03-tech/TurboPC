using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.VisualBasic.FileIO;

namespace TurboPC.Core;

/// <summary>Impronta del contenuto di un file e spostamento nel Cestino, per l'analisi delle cartelle.</summary>
public static class FileScanner
{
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
