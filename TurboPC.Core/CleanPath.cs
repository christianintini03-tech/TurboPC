namespace TurboPC.Core;

public record CleanPath(string Dir, string Pattern = "*", bool Recursive = true);
