namespace TurboPC.Core;

/// <summary>Anteprima di una voce della pulizia: ogni file è contato una volta sola.</summary>
/// <param name="Ignored">File trovati ma lasciati stare (troppo recenti o non leggibili).</param>
public readonly record struct CleanScan(long Size, int Count, int Ignored);

/// <summary>Risultato della pulizia di una voce.</summary>
/// <param name="NotRemoved">File che andavano eliminati ma non si è potuto (in uso, senza permessi, diventati collegamenti).</param>
/// <param name="Ignored">File lasciati stare apposta (troppo recenti o non leggibili).</param>
public readonly record struct CleanResult(long Freed, int Deleted, int NotRemoved, int Ignored);
