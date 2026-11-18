param(
    [Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Versione
)
# Pubblica una nuova versione di TurboPC: versione -> compilazione -> commit + tag -> release GitHub con l'exe.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$gh = 'C:\Program Files\GitHub CLI\gh.exe'
if (-not (Test-Path $gh)) { $gh = 'gh' }

if (git tag --list "v$Versione") { throw "La versione $Versione esiste già." }

$changelog = Get-Content CHANGELOG.md -Raw -Encoding UTF8
$m = [regex]::Match($changelog, "(?ms)^## $([regex]::Escape($Versione))\b[^\r\n]*\r?\n(.*?)(?=^## |\z)")
if (-not $m.Success) { throw "Aggiungi prima la sezione '## $Versione' in CHANGELOG.md." }
$note = $m.Groups[1].Value.Trim()

Write-Host "1/4 Aggiorno il numero di versione a $Versione"
$ai = 'Properties\AssemblyInfo.cs'
(Get-Content $ai -Raw) -replace 'AssemblyFileVersion\("[^"]*"\)', "AssemblyFileVersion(""$Versione.0"")" `
    -replace 'AssemblyInformationalVersion\("[^"]*"\)', "AssemblyInformationalVersion(""$Versione"")" `
    -replace 'AssemblyVersion\("[^"]*"\)', "AssemblyVersion(""$Versione.0"")" | Set-Content $ai -NoNewline -Encoding UTF8

Write-Host "2/4 Compilo"
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o ..\dist
if ($LASTEXITCODE -ne 0) { throw "Compilazione non riuscita." }

Write-Host "3/4 Salvo su GitHub"
# git scrive avvisi (es. fine riga LF/CRLF) su stderr: non devono fermare lo script, contano i codici di uscita.
$ErrorActionPreference = 'Continue'
git add -A 2>$null
git commit -m "Versione $Versione"
if ($LASTEXITCODE -ne 0) { throw "Commit non riuscito." }
git tag -a "v$Versione" -m "TurboPC $Versione"
if ($LASTEXITCODE -ne 0) { throw "Tag non riuscito." }
git push --follow-tags 2>&1 | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Invio a GitHub non riuscito." }
$ErrorActionPreference = 'Stop'

Write-Host "4/4 Creo la release"
$notesFile = New-TemporaryFile
Set-Content $notesFile $note -Encoding UTF8
& $gh release create "v$Versione" "..\dist\TurboPC.exe" --title "TurboPC $Versione" --notes-file $notesFile
Remove-Item $notesFile
Write-Host "Fatto: TurboPC $Versione pubblicato."
