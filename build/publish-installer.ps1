#Requires -Version 5.1
<#
.SYNOPSIS
    Собирает два варианта поставки VieNLink:
      1) портативный — папка release\VieNLink-<версия>-win-x64 и ZIP;
      2) установщик — release\VieNLink-<версия>-setup.exe (Inno Setup).

.DESCRIPTION
    Сначала вызывается publish-release.ps1 (self-contained exe, core\, zapret\, ZIP),
    затем компилируется build\installer.iss. Оба варианта подписываются тем же
    сертификатом, что и exe (build\signing.thumbprint, -Thumbprint или без подписи).

.EXAMPLE
    powershell -File build\publish-installer.ps1

.EXAMPLE
    powershell -File build\publish-installer.ps1 -Version 0.9.1 -WithoutCore
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$IsccPath,
    [switch]$WithoutCore,
    [string]$Thumbprint,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [switch]$NoSign,
    # Не собирать портативный ZIP: для релиза нужен только setup.exe (быстрее).
    [switch]$NoPortable,
    # Разрешить сборку, даже если установленный VieNLink.exe запущен (сборка идёт
    # в release\, запущенный exe не трогается).
    [switch]$AllowRunning
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'version.ps1')
$project = Join-Path $root 'VieNLink\VieNLink.csproj'

$shared = Get-VieNLinkVersion -Root $root
if (-not $Version -and $shared) {
    $Version = $shared.Version
}
if (-not $Version) {
    [xml]$projectXml = Get-Content -LiteralPath $project -Encoding UTF8
    $Version = @($projectXml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
    if (-not $Version) { throw 'Не удалось определить версию: задайте -Version.' }
}

# ---------- 1. Портативный вариант: папка + ZIP ----------
$publishArgs = @{}
if ($Version) { $publishArgs.Version = $Version }
if ($WithoutCore) { $publishArgs.WithoutCore = $true }
if ($NoPortable) { $publishArgs.NoZip = $true }
if ($AllowRunning) { $publishArgs.AllowRunning = $true }
& (Join-Path $PSScriptRoot 'publish-release.ps1') @publishArgs

$outDir = Join-Path $root "release\VieNLink-$Version-win-x64"
if (-not (Test-Path -LiteralPath (Join-Path $outDir 'VieNLink.exe'))) {
    throw "Не найдена портативная сборка: $outDir"
}

# ---------- 2. Установщик ----------
if (-not $IsccPath) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    $IsccPath = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}

if (-not $IsccPath) {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { $IsccPath = $command.Source }
}

if (-not $IsccPath -or -not (Test-Path -LiteralPath $IsccPath)) {
    throw 'Не найден ISCC.exe (Inno Setup 6). Установите: winget install JRSoftware.InnoSetup'
}

$iss = Join-Path $PSScriptRoot 'installer.iss'
$setupPath = Join-Path $root "release\VieNLink-$Version-setup.exe"

Write-Host "Сборка установщика VieNLink $Version..." -ForegroundColor Cyan
& $IsccPath "/DAppVersion=$Version" $iss
if ($LASTEXITCODE -ne 0) { throw "ISCC завершился с кодом $LASTEXITCODE." }
if (-not (Test-Path -LiteralPath $setupPath)) { throw "Не найден $setupPath после сборки." }

# ---------- Подпись установщика ----------
if (-not $NoSign) {
    $certificate = $null
    if ($Thumbprint) {
        $certificate = Get-ChildItem Cert:\CurrentUser\My |
            Where-Object { $_.Thumbprint -eq ($Thumbprint -replace '\s', '') } |
            Select-Object -First 1
        if (-not $certificate) {
            Write-Warning "Сертификат с отпечатком $Thumbprint не найден в CurrentUser\My — установщик будет без подписи."
        }
    }
    else {
        # Сертификат CN=VieN: из CurrentUser\My, build\signing.thumbprint или
        # автоматически из приватного бэкапа ключей (build\windows-signing.ps1).
        . (Join-Path $PSScriptRoot 'windows-signing.ps1')
        $certificate = Get-VieNLinkWindowsSigningCertificate -Root $root
    }

    if ($certificate) {
        Write-Host "Подпись установщика: $($certificate.Subject)" -ForegroundColor Cyan
        $signature = Set-AuthenticodeSignature -FilePath $setupPath -Certificate $certificate `
            -TimestampServer $TimestampUrl -HashAlgorithm SHA256
        if ($signature.Status -ne 'Valid') {
            Write-Warning "Статус подписи установщика: $($signature.Status) — $($signature.StatusMessage)"
        }
    }
    else {
        Write-Host 'Сертификат не найден: установщик собран без цифровой подписи.' -ForegroundColor Yellow
    }
}

$setupSize = [math]::Round((Get-Item -LiteralPath $setupPath).Length / 1MB, 1)
$zipPath = Join-Path $root "release\VieNLink-$Version-win-x64.zip"
$zipSize = if (Test-Path -LiteralPath $zipPath) {
    [math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 1)
}
else { 0 }

# Контрольные суммы Windows-ассетов текущей версии. Раньше файл оставался от
# прошлого релиза (clean.ps1 его не трогает) — на GitHub мог уйти старый SHA256SUMS.txt.
$sumsPath = Join-Path $root 'release\SHA256SUMS.txt'
$sums = New-Object System.Collections.Generic.List[string]
$sums.Add((Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash + '  ' + (Split-Path -Leaf $setupPath))
if (Test-Path -LiteralPath $zipPath) {
    $sums.Add((Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash + '  ' + (Split-Path -Leaf $zipPath))
}
[System.IO.File]::WriteAllLines($sumsPath, $sums, (New-Object System.Text.UTF8Encoding($false)))

Write-Host ''
Write-Host 'Готово. Два варианта поставки:' -ForegroundColor Green
Write-Host "  1) Портативный: $outDir (ZIP: $zipPath, $zipSize МБ)"
Write-Host "  2) Установщик:  $setupPath ($setupSize МБ)"

# После сборки убираем артефакты прошлых версий: не копим мусор в release\.
& (Join-Path $PSScriptRoot 'clean.ps1') -Keep $Version