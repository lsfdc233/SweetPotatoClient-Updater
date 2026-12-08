param(
    [string]$Subject = "CN=LiSFeDCo_",
    [int]$Years = 3,
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$SignDir = Join-Path $Root "signing"
$Pfx = Join-Path $SignDir "LiSFeDCo-code-signing.pfx"
$Cer = Join-Path $SignDir "LiSFeDCo-code-signing.cer"
$PasswordFile = Join-Path $SignDir "password.txt"
New-Item -ItemType Directory -Path $SignDir -Force | Out-Null

if ((Test-Path $Pfx) -and -not $Force) {
    Write-Host "PFX already exists: $Pfx"
    Write-Host "Certificate subject: $Subject"
    if (Test-Path $PasswordFile) {
        Write-Host "Password file: $PasswordFile"
    }
    exit 0
}

if ($Force) {
    Remove-Item $Pfx, $Cer, $PasswordFile -Force -ErrorAction SilentlyContinue
}

# 生成本地随机的 PFX 密码（不通过聊天传递）
$alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789!@#$%^&*"
$bytes = New-Object byte[] 32
[System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$password = -join ($bytes | ForEach-Object { $alphabet[$_ % $alphabet.Length] })
$secure = ConvertTo-SecureString $password -AsPlainText -Force

Write-Host "Creating self-signed code signing certificate..."
$cert = New-SelfSignedCertificate `
    -Type CodeSigningCert `
    -Subject $Subject `
    -KeyAlgorithm RSA `
    -KeyLength 3072 `
    -HashAlgorithm SHA256 `
    -KeyUsage DigitalSignature `
    -KeySpec Signature `
    -KeyExportPolicy Exportable `
    -CertStoreLocation "Cert:\CurrentUser\My" `
    -NotAfter (Get-Date).AddYears($Years)

Export-PfxCertificate -Cert $cert -FilePath $Pfx -Password $secure | Out-Null
Export-Certificate -Cert $cert -FilePath $Cer | Out-Null
Set-Content -LiteralPath $PasswordFile -Value $password -Encoding ascii -NoNewline

# 本机信任（不会让其他电脑信任自签名证书）
Import-Certificate -FilePath $Cer -CertStoreLocation "Cert:\CurrentUser\TrustedPublisher" | Out-Null
try {
    Import-Certificate -FilePath $Cer -CertStoreLocation "Cert:\CurrentUser\Root" | Out-Null
} catch {
    Write-Warning "导入 CurrentUser Root 失败（不影响签名）：$($_.Exception.Message)"
}

Write-Host "Certificate created:"
$cert | Select-Object Subject, Thumbprint, NotAfter, HasPrivateKey | Format-List
Write-Host "PFX: $Pfx"
Write-Host "CER: $Cer"
Write-Host "Password: $PasswordFile"
Write-Host "注意：自签名证书只在已导入该证书的电脑上受信任，其他电脑仍可能显示未知发布者。"
