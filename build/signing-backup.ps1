# Общий доступ к приватному репозиторию с ключами подписи VieNLink.
# Подключается через dot-source из build\publish-android.ps1 и build\windows-signing.ps1.
# Репозиторий: https://github.com/VieNchikkk/VieNLink-signing-backup (приватный).

$script:VieNLinkSigningRepo = 'VieNchikkk/VieNLink-signing-backup'

# Скачивает из приватного репозитория перечисленные файлы в Destination.
# Сначала пробует gh (если установлен и выполнен вход), затем git с сохранённым
# входом без интерактивного запроса пароля. Возвращает $true при успехе.
function Get-VieNLinkSigningBackup {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Destination,
        [string[]]$Files = @(
            'vienlink-android.jks', 'android-signing.pass',
            'vienlink-windows.pfx', 'windows-signing.pass'
        )
    )
    $temp = Join-Path $env:TEMP ('vienlink-signing-' + [guid]::NewGuid().ToString('N'))
    $cloneDir = Join-Path $temp 'repo'
    try {
        New-Item -ItemType Directory -Path $temp -Force | Out-Null
        $ok = $false
        $gh = Get-Command gh -ErrorAction SilentlyContinue
        if ($gh) {
            & $gh.Source auth status *> $null
            if ($LASTEXITCODE -eq 0) {
                & $gh.Source repo clone $script:VieNLinkSigningRepo $cloneDir -- --depth 1 --quiet *> $null
                if ($LASTEXITCODE -eq 0) { $ok = $true }
            }
        }
        if (-not $ok) {
            $git = Get-Command git -ErrorAction SilentlyContinue
            if ($git) {
                $oldPrompt = $env:GIT_TERMINAL_PROMPT
                $oldGcm = $env:GCM_INTERACTIVE
                try {
                    $env:GIT_TERMINAL_PROMPT = '0'
                    $env:GCM_INTERACTIVE = 'never'
                    & $git.Source clone --depth 1 --quiet ("https://github.com/$($script:VieNLinkSigningRepo).git") $cloneDir *> $null
                    if ($LASTEXITCODE -eq 0) { $ok = $true }
                }
                finally {
                    $env:GIT_TERMINAL_PROMPT = $oldPrompt
                    $env:GCM_INTERACTIVE = $oldGcm
                }
            }
        }
        if (-not $ok) { return $false }
        foreach ($file in $Files) {
            if (-not (Test-Path -LiteralPath (Join-Path $cloneDir $file))) { return $false }
        }
        New-Item -ItemType Directory -Path $Destination -Force | Out-Null
        foreach ($file in $Files) {
            Copy-Item -LiteralPath (Join-Path $cloneDir $file) -Destination (Join-Path $Destination $file) -Force
        }
        return $true
    }
    finally {
        Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
    }
}
