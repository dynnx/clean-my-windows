<#
.SYNOPSIS
  Checks an installed CleanMyWindowsHelper service the way docs/HELPER.md §6 says it must be set up, then proves the pipe's
  caller check with real clients: the release-signed smoke client inside the install folder is accepted (hello +
  listRuns); the same client outside the folder, an unsigned copy inside it, and a copy signed with another self-signed
  certificate inside it are all refused.

.DESCRIPTION
  Used by .github/workflows/release.yml (after the installer ran) and windows-integration.yml (Release job, service
  registered by hand). Needs an elevated administrator in a local (non-network) logon, as the GitHub runner is.
  Exits non-zero on the first failed check. The client copies it puts in the install folder are removed again.
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)] [string] $InstallDir,
  # Spruce.SmokeClient.exe signed with the release certificate (single-file).
  [Parameter(Mandatory)] [string] $SignedClient,
  # The same exe, unsigned.
  [string] $UnsignedClient,
  # The same exe, signed with a different self-signed certificate (same subject name).
  [string] $OtherSignedClient,
  [int] $StartTimeoutSeconds = 60
)
$ErrorActionPreference = 'Stop'
$failures = [System.Collections.Generic.List[string]]::new()
function Check([bool] $ok, [string] $what) {
  if ($ok) { Write-Host "  ok    $what" } else { Write-Host "  FAIL  $what"; $failures.Add($what) }
}

$InstallDir = (Resolve-Path $InstallDir).Path.TrimEnd('\')
$name = 'CleanMyWindowsHelper'
Write-Host "== Service $name"
$svc = Get-CimInstance Win32_Service -Filter "Name='$name'"
if (-not $svc) { throw "Service $name is not installed." }
$deadline = (Get-Date).AddSeconds($StartTimeoutSeconds)
while ((Get-Service $name).Status -ne 'Running' -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 1 }
$svc = Get-CimInstance Win32_Service -Filter "Name='$name'"
Check ($svc.State -eq 'Running') "running (state: $($svc.State))"
Check ($svc.StartName -eq 'LocalSystem') "runs as LocalSystem ($($svc.StartName))"
Check ($svc.StartMode -eq 'Auto') "starts automatically ($($svc.StartMode))"
$delayed = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$name" -Name DelayedAutostart -ErrorAction SilentlyContinue).DelayedAutostart
Check ($delayed -eq 1) 'delayed start'
$expectedPath = '"' + (Join-Path $InstallDir 'CleanMyWindows.Helper.exe') + '"'
Check ($svc.PathName -eq $expectedPath) "image path is quoted and in the install folder ($($svc.PathName))"
$failure = (& sc.exe qfailure $name) -join "`n"
Check ($failure -match 'RESTART -- Delay = 5000' -and $failure -match 'RESTART -- Delay = 60000') 'recovery: restart after 5 s, then 60 s'
$sidtype = (& sc.exe qsidtype $name) -join "`n"
Check ($sidtype -match 'UNRESTRICTED') 'service SID type unrestricted'

Write-Host '== Folders'
$userSids = 'S-1-1-0', 'S-1-5-11', 'S-1-5-32-545', 'S-1-5-4' # Everyone, Authenticated Users, Users, INTERACTIVE
$writeRights = [System.Security.AccessControl.FileSystemRights]'WriteData, AppendData, WriteExtendedAttributes, WriteAttributes, Delete, DeleteSubdirectoriesAndFiles, ChangePermissions, TakeOwnership'
function UserWritable([string] $dir) {
  $acl = Get-Acl -LiteralPath $dir
  foreach ($r in $acl.Access) {
    if ($r.AccessControlType -ne 'Allow') { continue }
    if ($r.PropagationFlags -band [System.Security.AccessControl.PropagationFlags]::InheritOnly) { continue }
    $sid = try { $r.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value } catch { '' }
    if ($sid -in $userSids -and ($r.FileSystemRights -band $writeRights)) { return $true }
  }
  return $false
}
Check (-not (UserWritable $InstallDir)) "install folder not writable by users ($InstallDir)"
$data = Join-Path $env:ProgramData 'Clean My Windows'
Check (Test-Path $data) "${data} exists (the helper creates it at start)"
if (Test-Path $data) {
  $acl = Get-Acl -LiteralPath $data
  Check ($acl.AreAccessRulesProtected) "${data} does not inherit ProgramData's permissions"
  $others = @($acl.Access | Where-Object {
      $sid = try { $_.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value } catch { '' }
      $sid -notin 'S-1-5-18', 'S-1-5-32-544' })
  Check ($others.Count -eq 0) "${data}: only SYSTEM and Administrators have access"
}

Write-Host '== Pipe handshake'
function Run-Client([string] $exe, [string[]] $extra) {
  Write-Host "  > $exe $extra"
  & $exe @extra 2>&1 | ForEach-Object { Write-Host "    $_" }
  return $LASTEXITCODE
}
$copies = @()
try {
  $inside = Join-Path $InstallDir 'Spruce.SmokeClient.exe'
  Copy-Item $SignedClient $inside -Force; $copies += $inside
  Check ((Run-Client $inside @()) -eq 0) 'release-signed client inside the install folder is accepted (hello + listRuns)'

  $outsideDir = Join-Path ([IO.Path]::GetTempPath()) ('spruce-smoke-' + [guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory $outsideDir | Out-Null
  $outside = Join-Path $outsideDir 'Spruce.SmokeClient.exe'
  Copy-Item $SignedClient $outside
  Check ((Run-Client $outside @('--expect-refused')) -eq 0) 'the same signed client outside the install folder is refused'
  Remove-Item $outsideDir -Recurse -Force -ErrorAction SilentlyContinue

  if ($UnsignedClient) {
    $u = Join-Path $InstallDir 'Spruce.SmokeClient.Unsigned.exe'
    Copy-Item $UnsignedClient $u -Force; $copies += $u
    Check ((Run-Client $u @('--expect-refused')) -eq 0) 'an unsigned client inside the install folder is refused'
  }
  if ($OtherSignedClient) {
    $o = Join-Path $InstallDir 'Spruce.SmokeClient.OtherKey.exe'
    Copy-Item $OtherSignedClient $o -Force; $copies += $o
    Check ((Run-Client $o @('--expect-refused')) -eq 0) 'a client signed with another self-signed key (same name) is refused'
  }
}
finally {
  foreach ($c in $copies) { Remove-Item $c -Force -ErrorAction SilentlyContinue }
}

$audit = Join-Path $data 'helper\audit.log'
if (Test-Path $audit) { Write-Host '== Last audit lines'; Get-Content $audit -Tail 12 | ForEach-Object { Write-Host "  $_" } }

if ($failures.Count -gt 0) {
  Write-Host '== Recent helper events'
  Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'CleanMyWindows.Helper' } -MaxEvents 20 -ErrorAction SilentlyContinue |
    ForEach-Object { Write-Host "  $($_.TimeCreated) $($_.LevelDisplayName): $($_.Message)" }
  Write-Error "$($failures.Count) check(s) failed: $($failures -join '; ')"
  exit 1
}
Write-Host 'All helper checks passed.'
