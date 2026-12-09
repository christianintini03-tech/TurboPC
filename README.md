# TurboPC

App per Windows 10/11 che pulisce, ottimizza e controlla il PC, spiegando in italiano cosa fa ogni modifica.

- **Scaricare una versione:** pagina *Releases* del repository. Ogni versione ha il suo `TurboPC.exe` (non serve installare nulla; chiede i permessi di amministratore all'avvio).
- **Novità di ogni versione:** [CHANGELOG.md](CHANGELOG.md).

## Compilare

Serve .NET 10 SDK.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
```

L'exe compilato finisce in `dist\TurboPC.exe` (cartella esclusa da git).

## Cartelle

- `TurboPC\`, `TurboPC.Core\`, `TurboPC.Views\`, `themes\`: codice dell'app.
- `dist\`: exe compilato (non salvato su git).
- `TurboMac\`: istruzioni per la versione macOS (`ISTRUZIONI-TURBOMAC.md`); il pacchetto `.zip` non è salvato su git.

## Pubblicare una nuova versione

1. Aggiungi le novità in cima a `CHANGELOG.md` sotto `## X.Y.Z — data`.
2. Esegui:

```powershell
.\rilascia.ps1 -Versione X.Y.Z
```

Lo script aggiorna il numero di versione, compila, salva su GitHub (commit + tag `vX.Y.Z`) e crea la release con l'exe allegato.
