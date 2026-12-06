<#
.SYNOPSIS
    Publie TreeGauge (.NET 8 WPF) en exécutable unique autonome (Single-File Self-Contained + ReadyToRun)
    avec historisation du numéro de version dans le nom de l'exécutable (TreeGauge_<Version>.exe),
    scellement SHA-256, fichier compagnon .sha256 et journal cumulatif VERSIONS_HISTORY.md / SHA256SUMS.txt.
.EXAMPLE
    .\publish_singlefile.ps1
    .\publish_singlefile.ps1 -Configuration Release -Runtime win-x64 -OutputDir ".\publish\win-x64"
#>
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "Net8")
)
$ErrorActionPreference = 'Stop'

# Vérification SDK .NET 8+
$sdks = & dotnet --list-sdks 2>$null
if (-not $sdks) {
    throw "Aucun SDK .NET trouvé. Installez le SDK .NET 8 (ex. : winget install Microsoft.DotNet.SDK.8) puis relancez ce script."
}

# Lecture automatique du numéro de version depuis Directory.Build.props
$propsPath = Join-Path $PSScriptRoot "Directory.Build.props"
$appVersion = "1.0.0"
if (Test-Path -LiteralPath $propsPath) {
    [xml]$propsXml = Get-Content -LiteralPath $propsPath -Raw
    $verNode = $propsXml.SelectSingleNode("//Version")
    if ($verNode -and -not [string]::IsNullOrWhiteSpace($verNode.InnerText)) {
        $appVersion = $verNode.InnerText.Trim()
    }
}

$wpfProj = Join-Path $PSScriptRoot "src\TreeGauge.Wpf\TreeGauge.Wpf.csproj"
Write-Host "[TreeGauge $appVersion .NET 8] Publication Single-File Self-Contained + ReadyToRun..." -ForegroundColor Cyan

& dotnet publish $wpfProj `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:PublishReadyToRun=true `
    -p:PublishReadyToRunComposite=true `
    -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Deterministic=true `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) { throw "Échec dotnet publish (code $LASTEXITCODE)." }

$rawExePath = Join-Path $OutputDir "TreeGauge.exe"
if (-not (Test-Path -LiteralPath $rawExePath)) { throw "Exécutable introuvable : $rawExePath" }

# Historisation dans le nom du fichier exécutable : TreeGauge_<Version>.exe (conserve toutes les versions précédentes)
$versionedExeName = "TreeGauge_$appVersion.exe"
$exePath = Join-Path $OutputDir $versionedExeName
Move-Item -LiteralPath $rawExePath -Destination $exePath -Force

# Supprime un éventuel ancien .sha256 générique sans numéro de version
$legacySha = Join-Path $OutputDir "TreeGauge.exe.sha256"
if (Test-Path -LiteralPath $legacySha) { Remove-Item -LiteralPath $legacySha -Force }

# Scellement SHA-256 interne dans le slot ExecutableIntegrityVerifier (si non compressé)
$exeBytes    = [System.IO.File]::ReadAllBytes($exePath)
$prefixBytes = [System.Text.Encoding]::Unicode.GetBytes("TG_SELF_SHA256_SLOT_V1|")
$zerosBytes  = [System.Text.Encoding]::Unicode.GetBytes(("0" * 64))
$suffixBytes = [System.Text.Encoding]::Unicode.GetBytes("|END")
$patternLen  = $prefixBytes.Length + $zerosBytes.Length + $suffixBytes.Length

$slotMatches = New-Object 'System.Collections.Generic.List[int]'
$maxIdx = $exeBytes.Length - $patternLen
$searchPos = 0
while ($searchPos -le $maxIdx) {
    $idx = [System.Array]::IndexOf($exeBytes, $prefixBytes[0], $searchPos, ($maxIdx - $searchPos + 1))
    if ($idx -lt 0) { break }
    $searchPos = $idx + 1
    if ($exeBytes[$idx + 1] -ne $prefixBytes[1]) { continue }
    $ok = $true
    for ($j = 2; $j -lt $prefixBytes.Length; $j++) { if ($exeBytes[$idx + $j] -ne $prefixBytes[$j]) { $ok = $false; break } }
    if (-not $ok) { continue }
    $hOff = $idx + $prefixBytes.Length
    for ($j = 0; $j -lt $zerosBytes.Length; $j++) { if ($exeBytes[$hOff + $j] -ne $zerosBytes[$j]) { $ok = $false; break } }
    if (-not $ok) { continue }
    $sOff = $hOff + $zerosBytes.Length
    for ($j = 0; $j -lt $suffixBytes.Length; $j++) { if ($exeBytes[$sOff + $j] -ne $suffixBytes[$j]) { $ok = $false; break } }
    if ($ok) { [void]$slotMatches.Add($hOff) }
}

if ($slotMatches.Count -eq 1) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $selfHex = ([System.BitConverter]::ToString($sha.ComputeHash($exeBytes))).Replace("-", "").ToLowerInvariant()
    }
    finally { $sha.Dispose() }
    $patch = [System.Text.Encoding]::Unicode.GetBytes($selfHex)
    [System.Array]::Copy($patch, 0, $exeBytes, $slotMatches[0], 128)
    [System.IO.File]::WriteAllBytes($exePath, $exeBytes)
    Write-Host "[TreeGauge $appVersion] Auto-intégrité SHA-256 interne scellée : $selfHex" -ForegroundColor DarkCyan
} else {
    Write-Host "[INFO] Bundle single-file compressé : vérification d'intégrité assurée par le fichier compagnon $versionedExeName.sha256." -ForegroundColor DarkGray
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$fi = Get-Item -LiteralPath $exePath
$extHash = (Get-FileHash -LiteralPath $exePath -Algorithm SHA256).Hash.ToUpperInvariant()
$shaFile = "$exePath.sha256"
[System.IO.File]::WriteAllText($shaFile, ("{0}  {1}`r`n" -f $extHash.ToLowerInvariant(), $fi.Name), $utf8NoBom)

# Mise à jour cumulative de SHA256SUMS.txt (une ligne par version publiée, sans écraser les anciennes)
$sumsPath = Join-Path $OutputDir "SHA256SUMS.txt"
$existingSums = @()
if (Test-Path -LiteralPath $sumsPath) {
    $existingSums = Get-Content -LiteralPath $sumsPath -Encoding UTF8 | Where-Object { $_ -and ($_ -notmatch ([regex]::Escape($fi.Name) + '$')) }
}
$newSums = @($existingSums) + @("{0}  {1}" -f $extHash.ToLowerInvariant(), $fi.Name)
[System.IO.File]::WriteAllText($sumsPath, (($newSums -join "`r`n") + "`r`n"), $utf8NoBom)

# Mise à jour cumulative de VERSIONS_HISTORY.md
$histPath = Join-Path $OutputDir "VERSIONS_HISTORY.md"
$dateStr = Get-Date -Format "yyyy-MM-dd HH:mm"
$sizeStr = "{0:N2} Mo" -f ($fi.Length / 1MB)
$entryLine = "| ``$appVersion`` | ``$($fi.Name)`` | $dateStr | $sizeStr | ``$extHash`` |"
if (-not (Test-Path -LiteralPath $histPath)) {
    $initMd = @(
        "# Historique des exécutables TreeGauge (.NET 8)",
        "",
        "| Version | Exécutable | Date de build | Taille | SHA-256 |",
        "| :--- | :--- | :--- | ---: | :--- |",
        $entryLine
    ) -join "`r`n"
    [System.IO.File]::WriteAllText($histPath, $initMd + "`r`n", $utf8NoBom)
} else {
    $histLines = Get-Content -LiteralPath $histPath -Encoding UTF8 | Where-Object { $_ -notmatch ("^\|\s*``" + [regex]::Escape($appVersion) + "``\s*\|") }
    $histLines = @($histLines) + @($entryLine)
    [System.IO.File]::WriteAllText($histPath, (($histLines -join "`r`n") + "`r`n"), $utf8NoBom)
}

Write-Host ""
Write-Host ("[TreeGauge $appVersion] SUCCÈS : {0} ({1:N2} Mo)" -f $fi.FullName, ($fi.Length / 1MB)) -ForegroundColor Green
Write-Host "[TreeGauge $appVersion] SHA-256   : $extHash" -ForegroundColor Cyan
Write-Host "[TreeGauge $appVersion] Checksum  : $shaFile" -ForegroundColor Gray
Write-Host "[TreeGauge $appVersion] Registre  : $histPath" -ForegroundColor Gray
