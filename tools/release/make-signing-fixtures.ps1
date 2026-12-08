<#
.SYNOPSIS
  Makes throwaway self-signed code-signing certificates and the signed test files for the Release integration job
  (src/Spruce.Windows.IntegrationTests/SelfSignedSignerTests.cs, tools/release/smoke-helper.ps1).

.DESCRIPTION
  Writes to -OutDir:
    cert-a.pfx, cert-b.pfx       two self-signed code-signing certificates with the SAME subject name, different keys
    signed-a1.exe, signed-a2.exe -Exe signed with A (two runs)
    signed-b.exe                 -Exe signed with B
    tampered-a.exe               -Exe signed with A, then one byte of code flipped
    unsigned.exe                 -Exe as given
  The PFX password is put in $env:<PasswordVariable> (default FIXTURE_PFX_PASSWORD) for sign-files.ps1. The
  certificates exist only as these files (never in a certificate store, never trusted) and expire in two days.
  Run with PowerShell 7 (pwsh).
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)] [string] $Exe,
  [Parameter(Mandatory)] [string] $OutDir,
  [string] $PasswordVariable = 'FIXTURE_PFX_PASSWORD'
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(18))
[Environment]::SetEnvironmentVariable($PasswordVariable, $password, 'Process')
if ($env:GITHUB_ENV) { Write-Host "::add-mask::$password" }
# The same recipe as the release certificate (RSA 3072, digital signature, code-signing EKU, self-signed).
foreach ($n in 'a', 'b') {
  $rsa = [System.Security.Cryptography.RSA]::Create(3072)
  $req = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Clean My Windows, O=Clean My Windows', $rsa,
    [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
  $req.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new(
      [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature, $true))
  $oids = [System.Security.Cryptography.OidCollection]::new()
  [void]$oids.Add([System.Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3'))
  $req.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($oids, $false))
  $cert = $req.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddDays(2))
  [IO.File]::WriteAllBytes((Join-Path $OutDir "cert-$n.pfx"), $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $password))
  $cert.Dispose(); $rsa.Dispose()
}

Copy-Item $Exe (Join-Path $OutDir 'unsigned.exe')
foreach ($f in 'signed-a1', 'signed-a2', 'signed-b', 'tampered-a') { Copy-Item $Exe (Join-Path $OutDir "$f.exe") }
$sign = Join-Path $PSScriptRoot 'sign-files.ps1'
& $sign -Pfx (Join-Path $OutDir 'cert-a.pfx') -PasswordVariable $PasswordVariable -NoTimestamp `
  -Path (Join-Path $OutDir 'signed-a1.exe'), (Join-Path $OutDir 'tampered-a.exe')
& $sign -Pfx (Join-Path $OutDir 'cert-a.pfx') -PasswordVariable $PasswordVariable -NoTimestamp -Path (Join-Path $OutDir 'signed-a2.exe')
& $sign -Pfx (Join-Path $OutDir 'cert-b.pfx') -PasswordVariable $PasswordVariable -NoTimestamp -Path (Join-Path $OutDir 'signed-b.exe')

# One byte inside the first section's code: covered by the signed hash, so WinVerifyTrust must now fail.
$t = Join-Path $OutDir 'tampered-a.exe'
$bytes = [IO.File]::ReadAllBytes($t)
$pe = [BitConverter]::ToInt32($bytes, 0x3C)
$sections = $pe + 24 + [BitConverter]::ToUInt16($bytes, $pe + 20)
$rawPointer = [BitConverter]::ToInt32($bytes, $sections + 20)
$bytes[$rawPointer + 16] = $bytes[$rawPointer + 16] -bxor 0xFF
[IO.File]::WriteAllBytes($t, $bytes)
$st = (Get-AuthenticodeSignature $t).Status
if ($st -ne 'HashMismatch') { throw "tampered-a.exe should report HashMismatch, got $st" }

Get-ChildItem $OutDir -Filter *.exe | ForEach-Object {
  $s = Get-AuthenticodeSignature $_.FullName
  '{0,-16} {1,-14} {2}' -f $_.Name, $s.Status, $s.SignerCertificate.Thumbprint
}
