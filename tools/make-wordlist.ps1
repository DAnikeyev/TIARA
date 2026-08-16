<#
.SYNOPSIS
    Regenerates data/words-10k.txt (the trie word list) from its two sources.

.DESCRIPTION
    Takes the google-10000-english frequency list (top ~10k English words by
    frequency, USA variant) and keeps only the words that are composed solely
    of the letters a-z AND exist in data/words-full.txt (the full dictionary).
    Output order preserves the frequency order of the google list, so the
    file stays "top N by frequency" however you later truncate it.

    The exact same filter was used to produce the committed data/words-10k.txt.

.PARAMETER FullList
    Path to the full word list (one lowercase word per line).
    If the file does not exist, it is downloaded from the dwyl/english-words
    GitHub repository first (words_alpha.txt, ~370k words, ~4 MB).

.PARAMETER FrequencyList
    Path to the google-10000-english frequency list.
    If the file does not exist, it is downloaded from the
    first20hours/google-10000-english GitHub repository (USA variant)
    into the OS temp directory (never committed to the repo).

.PARAMETER OutFile
    Path of the generated output file. Default: data/words-10k.txt
    relative to the repository root (parent of this script's directory).

.EXAMPLE
    # Download sources if missing and regenerate the default output:
    pwsh tools/make-wordlist.ps1

.EXAMPLE
    # Use local copies of both source lists:
    pwsh tools/make-wordlist.ps1 -FullList C:\temp\words_alpha.txt -FrequencyList C:\temp\google-10000-english-usa.txt

.EXAMPLE
    # Regenerate into a custom file (e.g. a smaller trie):
    pwsh tools/make-wordlist.ps1 -OutFile data/words-5k.txt
#>
[CmdletBinding()]
param(
    [string]$FullList = "",
    [string]$FrequencyList = "",
    [string]$OutFile = ""
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $FullList)    { $FullList    = Join-Path $repoRoot 'data/words-full.txt' }
if (-not $FrequencyList) { $FrequencyList = Join-Path ([System.IO.Path]::GetTempPath()) 'google-10000-english-usa.txt' }
if (-not $OutFile)     { $OutFile     = Join-Path $repoRoot 'data/words-10k.txt' }

$fullUrl    = 'https://raw.githubusercontent.com/dwyl/english-words/master/words_alpha.txt'
$freqUrl    = 'https://raw.githubusercontent.com/first20hours/google-10000-english/master/google-10000-english-usa.txt'

function Get-SourceFile([string]$Path, [string]$Url) {
    if (Test-Path -LiteralPath $Path) { return }
    Write-Host "Downloading $Url -> $Path"
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Path) | Out-Null
    # Use the default system proxy settings.
    Invoke-WebRequest -Uri $Url -OutFile $Path
}

Get-SourceFile $FullList $fullUrl
Get-SourceFile $FrequencyList $freqUrl

# Full list ->HashSet of valid lowercase a-z words (the membership filter).
$full = [System.Collections.Generic.HashSet[string]]::new()
foreach ($line in [System.IO.File]::ReadLines($FullList)) {
    $w = $line.Trim().ToLowerInvariant()
    if ($w -cmatch '^[a-z]+$') { [void]$full.Add($w) }
}
if ($full.Count -eq 0) { throw "No valid a-z words found in '$FullList'." }

# Frequency list -> keep a-z-only words present in the full list, preserving order.
$kept = [System.Collections.Generic.List[string]]::new()
foreach ($line in [System.IO.File]::ReadLines($FrequencyList)) {
    $w = $line.Trim().ToLowerInvariant()
    if ($w -cmatch '^[a-z]+$' -and $full.Contains($w)) { $kept.Add($w) }
}

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutFile) | Out-Null
# Write LF-only line endings, UTF-8 without BOM, to match the committed file byte-for-byte.
$sw = [System.IO.StreamWriter]::new($OutFile, $false, [System.Text.UTF8Encoding]::new($false))
try {
    foreach ($w in $kept) { $sw.Write($w); $sw.Write("`n") }
}
finally { $sw.Dispose() }

Write-Host ("Wrote {0} words to {1} (from {2} full-list words)." -f $kept.Count, $OutFile, $full.Count)
