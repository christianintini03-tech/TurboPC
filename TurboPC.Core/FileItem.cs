using System;
using System.IO;

namespace TurboPC.Core;

public class FileItem
{
	public string FullPath { get; init; } = "";

	public long Size { get; init; }

	public DateTime Modified { get; init; }

	public DupGroup? Group { get; set; }

	public string Name => Path.GetFileName(FullPath);

	public string Folder => Path.GetDirectoryName(FullPath) ?? "";

	public string SizeText => Fmt.Bytes(Size);

	public string ModifiedText => Modified.ToString("dd/MM/yyyy");
}
