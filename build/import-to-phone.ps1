#Requires -Version 5.1
<#
.SYNOPSIS
    Быстрый перенос рабочих серверов (и при желании источников) с ПК на Android-приложение VieNLink.

.DESCRIPTION
    Рабочие серверы берутся из %LOCALAPPDATA%\VieNLink\nodes-working.json вместе с результатами
    проверки (задержка, сервисы, домены) и отправляются JSON-массивом в формате seed через
    adb shell am start ... -e linksB64 <base64>. Приложение (1.3.74+) импортирует их сразу
    рабочими, с задержкой и сервисами (а не непроверенными).
    С -IncludeSources дополнительно отправляются источники (список URL через SelfTest sources)
    — по одной ссылке в строке; дубликаты приложение пропускает.

.EXAMPLE
    powershell -File build\import-to-phone.ps1
    powershell -File build\import-to-phone.ps1 -IncludeSources
#>
[CmdletBinding()]
param(
    [string]$Adb,
    [string]$Package = 'com.vienlink.app',
    [string]$Activity = 'crc64701940d33722e542.MainActivity',
    [string]$WorkingPath,
    [switch]$IncludeSources,
    [string]$SourcesFile,
    [int]$BatchSize = 10,
    [int]$WorkingBatchSize = 8,
    [int]$PauseMs = 1500
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not $Adb) {
    $Adb = Join-Path $env:LOCALAPPDATA 'android-sdk\platform-tools\adb.exe'
}
if (-not (Test-Path -LiteralPath $Adb)) {
    throw "Не найден adb: $Adb (укажи -Adb)."
}
if (-not $WorkingPath) {
    $WorkingPath = Join-Path $env:LOCALAPPDATA 'VieNLink\nodes-working.json'
}
if ($BatchSize -lt 1) { $BatchSize = 1 }
if ($WorkingBatchSize -lt 1) { $WorkingBatchSize = 1 }

$component = "$Package/$Activity"

function Send-Bulk {
    param([string]$Payload)
    # adb пишет Warning «intent has been delivered to top-most instance» в stderr при
    # работающем приложении — это норма, а не ошибка; не даём $ErrorActionPreference='Stop' упасть.
    $b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($Payload))
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & $Adb shell am start -n $component -e linksB64 $b64 2>$null | Out-Null
    $ErrorActionPreference = $previous
}

# ---------- Источники (список URL, по одному в строке) ----------
if ($IncludeSources) {
    if ($SourcesFile) {
        $text = Get-Content -LiteralPath $SourcesFile -Raw -Encoding UTF8
    }
    else {
        $dotnet = Join-Path $env:LOCALAPPDATA 'dotnet\dotnet.exe'
        if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
        $project = Join-Path $root 'VieNLink.SelfTest'
        Write-Host 'Читаю источники с ПК (SelfTest sources)...' -ForegroundColor Cyan
        $text = (& $dotnet run --project $project -- sources 2>&1 | Out-String)
    }
    $urls = @([regex]::Matches($text, 'https?://[^\s]+') |
        ForEach-Object { $_.Value.TrimEnd('.', ',', ';', '"', ')') } |
        Select-Object -Unique)
    Write-Host "Источников: $($urls.Count)" -ForegroundColor Cyan
    $sent = 0
    for ($i = 0; $i -lt $urls.Count; $i += $BatchSize) {
        $batch = @($urls[$i..([Math]::Min($i + $BatchSize - 1, $urls.Count - 1))])
        Send-Bulk -Payload ([string]::Join("`n", $batch))
        $sent += $batch.Count
        Write-Host "Источники: отправлено $sent / $($urls.Count)" -ForegroundColor DarkGray
        if ($i + $BatchSize -lt $urls.Count) { Start-Sleep -Milliseconds $PauseMs }
    }
}

# ---------- Рабочие серверы (JSON как seed: ссылка + результаты проверки) ----------
if (-not (Test-Path -LiteralPath $WorkingPath)) {
    Write-Host "Файл рабочих серверов не найден: $WorkingPath" -ForegroundColor Yellow
    return
}

$j = Get-Content -LiteralPath $WorkingPath -Raw -Encoding UTF8 | ConvertFrom-Json
$items = @($j.Items |
    Where-Object { $_.RawLink -and $_.RawLink.Contains('://') } |
    Group-Object RawLink | ForEach-Object { $_.Group[0] } |
    Sort-Object { if ($null -ne $_.DelayMs) { [int]$_.DelayMs } else { [int]::MaxValue } })
if ($items.Count -eq 0) {
    Write-Host 'Рабочих серверов с ПК нет (или у них нет ссылок).' -ForegroundColor Yellow
    return
}

Write-Host "Рабочих серверов с ПК: $($items.Count)" -ForegroundColor Cyan
$total = $items.Count
$sent = 0
for ($i = 0; $i -lt $total; $i += $WorkingBatchSize) {
    $slice = @($items[$i..([Math]::Min($i + $WorkingBatchSize - 1, $total - 1))])
    $seed = @($slice | ForEach-Object {
        [ordered]@{
            RawLink = [string]$_.RawLink
            Name = [string]$_.Name
            SourceName = [string]$_.SourceName
            DelayMs = $_.DelayMs
            UniversalOk = $_.UniversalOk
            YoutubeOk = $_.YoutubeOk
            TelegramOk = $_.TelegramOk
            DiscordOk = $_.DiscordOk
            YoutubeDelayMs = $_.YoutubeDelayMs
            TelegramDelayMs = $_.TelegramDelayMs
            DiscordDelayMs = $_.DiscordDelayMs
            GooglevideoOk = $_.GooglevideoOk
            GooglevideoDelayMs = $_.GooglevideoDelayMs
            OpenDomains = if ($null -ne $_.OpenDomains) { [int]$_.OpenDomains } else { 0 }
            SpeedMbps = $_.SpeedMbps
            AllowInsecure = [bool]$_.AllowInsecure
        }
    })
    $json = ConvertTo-Json -InputObject @($seed) -Compress -Depth 4
    Send-Bulk -Payload $json
    $sent += $slice.Count
    Write-Host "Серверы: отправлено $sent / $total" -ForegroundColor DarkGray
    if ($i + $WorkingBatchSize -lt $total) { Start-Sleep -Milliseconds $PauseMs }
}

Write-Host "Готово: рабочих серверов отправлено $total." -ForegroundColor Green
Write-Host 'Проверь журнал приложения: «Импорт: рабочих серверов N» и счётчики рабочих в шапке.' -ForegroundColor Green
