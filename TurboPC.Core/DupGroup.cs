using System;
using System.Collections.ObjectModel;

namespace TurboPC.Core;

public class DupGroup
{
	public long FileSize { get; init; }

	public ObservableCollection<FileItem> Files { get; } = new ObservableCollection<FileItem>();

	public string Title => $"{Files.Count} copie identiche da {Fmt.Bytes(FileSize)}";

	public string Wasted => "Spazio recuperabile: " + Fmt.Bytes(FileSize * Math.Max(0, Files.Count - 1));
}
