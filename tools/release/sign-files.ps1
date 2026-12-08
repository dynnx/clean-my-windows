<#
.SYNOPSIS
  Authenticode-signs every PE file (exe, dll) under the given paths that isn't signed yet, with a PFX, SHA-256 and an
  RFC 3161 timestamp, then checks each one carries that certificate. Files already signed by someone else (the .NET
  runtime, the Windows App SDK, Win2D: Microsoft's own signatures) are left as they are.

.DESCRIPTION
  Used by .github/workflows/release.yml and windows-integration.yml (docs/RELEASE.md). The password comes from the
  environment variable named by -PasswordVariable so it never appears on a command line; GitHub masks it in logs anyway.

.EXAMPLE
  $env:CODESIGN_PFX_PASSWORD = '...'
  ./tools/release/sign-files.ps1 -Pfx $env:RUNNER_TEMP/codesign.pfx -Path stage/x64
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)] [string] $Pfx,
  [Parameter(Mandatory)] [string[]] $Path,
  [string] $PasswordVariable = 'CODESIGN_PFX_PASSWORD',
  # Sign this file even if it is already signed (e.g. the installer's own setup exe after ISCC).
  [switch] $Force,
  # Afterwards, require EVERY file under -Path to carry this certificate (for the finished installers).
  [switch] $RequireOurs,
  [switch] $NoTimestamp
)
$ErrorActionPreference = 'Stop'

function Find-SignTool {
  $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
  if ($cmd) { return $cmd.Source }
  $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
  $found = Get-ChildItem $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.Directory.Name -eq 'x64' } | Sort-Object { [version]($_.Directory.Parent.Name -replace '[^0-9.]', '') } -Descending |
    Select-Object -First 1
  if (-not $found) { throw 'signtool.exe not found (install the Windows SDK).' }
  return $found.FullName
}

$password = [Environment]::GetEnvironmentVariable($PasswordVariable)
if ([string]::IsNullOrEmpty($password)) { throw "Environment variable $PasswordVariable is empty." }
$cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new((Resolve-Path $Pfx).Path, $password)
$thumb = $cert.Thumbprint
Write-Host "Signing certificate: $($cert.Subject)  SHA-1 $thumb  until $($cert.NotAfter.ToString('u'))"

$files = foreach ($p in $Path) {
  if (Test-Path $p -PathType Leaf) { Get-Item $p } else { Get-ChildItem $p -Recurse -File -Include *.exe, *.dll }
}
$todo = @(foreach ($f in $files) {
  if ($Force) { $f; continue }
  $sig = Get-AuthenticodeSignature -LiteralPath $f.FullName
  if ($sig.Status -eq 'NotSigned') { $f }
  elseif ($sig.SignerCertificate.Thumbprint -ne $thumb) { Write-Verbose "kept: $($f.Name) ($($sig.SignerCertificate.Subject))" }
})
Write-Host "Signing $($todo.Count) of $(@($files).Count) PE file(s)."

$signtool = Find-SignTool
# Free RFC 3161 timestamp servers, tried in turn: a timestamped signature stays valid after the certificate expires.
$tsas = @('http://timestamp.digicert.com', 'http://timestamp.sectigo.com', 'http://timestamp.globalsign.com/tsa/r6advanced1')
$batchSize = 50
for ($i = 0; $i -lt $todo.Count -and $todo.Count -gt 0; $i += $batchSize) {
  $batch = @($todo[$i..([Math]::Min($i + $batchSize, $todo.Count) - 1)] | ForEach-Object FullName)
  $ok = $false
  foreach ($attempt in 0..5) {
    $signArgs = @('sign', '/fd', 'SHA256', '/f', (Resolve-Path $Pfx).Path, '/p', $password, '/d', 'Clean My Windows')
    if (-not $NoTimestamp) { $signArgs += @('/tr', $tsas[$attempt % $tsas.Count], '/td', 'SHA256') }
    & $signtool @signArgs @batch | Out-Host
    if ($LASTEXITCODE -eq 0) { $ok = $true; break }
    Write-Warning "signtool failed (attempt $($attempt + 1)); retrying with another timestamp server."
    Start-Sleep -Seconds (2 * ($attempt + 1))
  }
  if (-not $ok) { throw 'signtool failed.' }
}

# Every file now carries our certificate. Status is UnknownError/NotTrusted for a self-signed certificate (its root
# isn't trusted on the runner); what counts is that the signature is there, intact, and ours (HashMismatch would fail).
$check = if ($RequireOurs) { @($files) } else { $todo }
$bad = @(foreach ($f in $check) {
  $sig = Get-AuthenticodeSignature -LiteralPath $f.FullName
  if ($sig.Status -eq 'HashMismatch' -or $sig.Status -eq 'NotSigned' -or $sig.SignerCertificate.Thumbprint -ne $thumb) { "$($f.FullName): $($sig.Status) $($sig.StatusMessage)" }
})
if ($bad.Count -gt 0) { $bad | ForEach-Object { Write-Error $_ -ErrorAction Continue }; throw 'Some files are not signed with the release certificate.' }
Write-Host "Signed $($todo.Count) and checked $(@($check).Count) file(s)."
