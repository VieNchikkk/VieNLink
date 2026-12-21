# Подпись Windows-сборок VieNLink (Authenticode, сертификат CN=VieN).
# Сертификат с закрытым ключом хранится в приватном репозитории ключей
# (vienlink-windows.pfx + windows-signing.pass, см. build\signing-backup.ps1).
# Если в Cert:\CurrentUser\My сертификата нет, он берётся из
# %LOCALAPPDATA%\VieNLink\signing\, соседнего клона VieNLink-signing-backup или
# скачивается из GitHub (gh/git), импортируется в CurrentUser\My, а отпечаток
# сохраняется в build\signing.thumbprint. Новый сертификат молча не создаётся.

. (Join-Path $PSScriptRoot 'signing-backup.ps1')

# SHA-1 отпечаток рабочего сертификата CN=VieN (сборки 1.3.77 и далее).
$script:VieNLinkWindowsThumbprint = 'BCA07B1E83B0B6D18F9EB59F19FE41453045425A'
$script:VieNLinkWindowsPfxName = 'vienlink-windows.pfx'
$script:VieNLinkWindowsPassName = 'windows-signing.pass'

function Find-VieNLinkWindowsCertificate {
    param([string]$Thumbprint)
    if (-not $Thumbprint) { return $null }
    return Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue |
        Where-Object { $_.Thumbprint -eq ($Thumbprint -replace '\s', '') -and $_.HasPrivateKey } |
        Select-Object -First 1
}

function Import-VieNLinkWindowsPfx {
    param(
        [Parameter(Mandatory = $true)][string]$PfxPath,
        [Parameter(Mandatory = $true)][string]$Password
    )
    $flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::UserKeySet -bor
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::PersistKeySet -bor
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
    $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($PfxPath, $Password, $flags)
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new(
        'My', [System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser)
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $store.Add($cert)
    }
    finally {
        $store.Close()
    }
    return $cert
}

# Возвращает сертификат с закрытым ключом для Set-AuthenticodeSignature
# или $null (тогда сборка идёт без подписи, с предупреждением).
function Get-VieNLinkWindowsSigningCertificate {
    [CmdletBinding()]
    param([string]$Root = (Split-Path -Parent $PSScriptRoot))

    $thumbprintFile = Join-Path $Root 'build\signing.thumbprint'
    $candidates = @()
    if (Test-Path -LiteralPath $thumbprintFile) {
        $saved = (Get-Content -LiteralPath $thumbprintFile -Raw).Trim()
        if ($saved) { $candidates += $saved }
    }
    if ($script:VieNLinkWindowsThumbprint) { $candidates += $script:VieNLinkWindowsThumbprint }
    foreach ($candidate in $candidates) {
        $existing = Find-VieNLinkWindowsCertificate -Thumbprint $candidate
        if ($existing) {
            Write-Host "Подпись Windows: сертификат $($existing.Subject) ($($existing.Thumbprint))" -ForegroundColor Cyan
            return $existing
        }
    }

    $signingDir = Join-Path $env:LOCALAPPDATA 'VieNLink\signing'
    $backupDir = Join-Path (Split-Path -Parent $Root) 'VieNLink-signing-backup'
    $pfxPath = $null
    $passPath = $null
    foreach ($dir in @($signingDir, $backupDir)) {
        $tryPfx = Join-Path $dir $script:VieNLinkWindowsPfxName
        $tryPass = Join-Path $dir $script:VieNLinkWindowsPassName
        if ((Test-Path -LiteralPath $tryPfx) -and (Test-Path -LiteralPath $tryPass)) {
            $pfxPath = $tryPfx
            $passPath = $tryPass
            break
        }
    }
    if (-not $pfxPath) {
        $files = @($script:VieNLinkWindowsPfxName, $script:VieNLinkWindowsPassName)
        if (Get-VieNLinkSigningBackup -Destination $signingDir -Files $files) {
            $pfxPath = Join-Path $signingDir $script:VieNLinkWindowsPfxName
            $passPath = Join-Path $signingDir $script:VieNLinkWindowsPassName
            Write-Host 'Сертификат подписи Windows скачан из GitHub.' -ForegroundColor Cyan
        }
    }
    if (-not $pfxPath) {
        Write-Warning ("Сертификат подписи Windows не найден. Один раз выполните 'gh auth login' " +
            "(или положите $($script:VieNLinkWindowsPfxName) и $($script:VieNLinkWindowsPassName) в " +
            "$signingDir). Сборка продолжится без подписи.")
        return $null
    }
    $localPfx = Join-Path $signingDir $script:VieNLinkWindowsPfxName
    $localPass = Join-Path $signingDir $script:VieNLinkWindowsPassName
    if ($pfxPath -ne $localPfx) {
        # Копируем к себе, чтобы дальше не зависеть от соседней папки.
        New-Item -ItemType Directory -Path $signingDir -Force | Out-Null
        Copy-Item -LiteralPath $pfxPath -Destination $localPfx -Force
        Copy-Item -LiteralPath $passPath -Destination $localPass -Force
        $pfxPath = $localPfx
        $passPath = $localPass
    }

    $password = (Get-Content -LiteralPath $passPath -Raw).Trim()
    try {
        $cert = Import-VieNLinkWindowsPfx -PfxPath $pfxPath -Password $password
    }
    catch {
        Write-Warning "Не удалось импортировать сертификат подписи Windows ($pfxPath): $_"
        return $null
    }
    $cert = Find-VieNLinkWindowsCertificate -Thumbprint $cert.Thumbprint
    if (-not $cert) {
        Write-Warning 'Сертификат подписи Windows импортирован, но не найден в CurrentUser\My с закрытым ключом.'
        return $null
    }
    Set-Content -LiteralPath $thumbprintFile -Value $cert.Thumbprint -Encoding ASCII -NoNewline
    Write-Host "Подпись Windows: сертификат $($cert.Subject) ($($cert.Thumbprint))" -ForegroundColor Cyan
    return $cert
}
