using Microsoft.Win32;

namespace TurboPC.Core;

public record RegSet(RegistryHive Hive, string Path, string Name, object On, object? Off, RegistryValueKind Kind = RegistryValueKind.DWord, bool OnIfMissing = false);
