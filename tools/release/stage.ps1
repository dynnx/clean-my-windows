<#
.SYNOPSIS
  Publishes the app and the helper for one architecture into one install-ready folder (what the installer copies to
  C:\Program Files\Clean My Windows).

.DESCRIPTION
  * App: self-contained WinUI app (CleanMyWindows.exe, its .NET and Windows App SDK runtime, assets\, catalog\, Strings\).
  * Helper: self-contained single file (CleanMyWindows.Helper.exe), so its own dependencies can never clash with the app's
    in the shared folder. The runtime's native files are NOT extracted to a temp folder at start
    (IncludeNativeLibrariesForSelfExtract stays off): a LocalSystem service loading DLLs from a temp folder would be a
    planting risk; the few native files stay next to the exe in the admin-only folder.
  The helper's files are merged in; a file both publish and that differs in content is an error (never silently
  overwritten). Both get the version from -Version (the release tag).
#>
[CmdletBinding()]
param(
  [ValidateSet('x64', 'arm64')] [string] $Arch = 'x64',
  [Parameter(Mandatory)] [string] $Version,
  [Parameter(Mandatory)] [string] $OutDir,
  [string] $Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$rid = "win-$Arch"
$platform = if ($Arch -eq 'arm64') { 'ARM64' } else { 'x64' }
$helperOut = Join-Path ([IO.Path]::GetTempPath()) "spruce-helper-$Arch-$([guid]::NewGuid().ToString('N'))"
if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }

dotnet publish (Join-Path $root 'src/Spruce.App') -c $Configuration -r $rid -p:Platform=$platform -p:Version=$Version -o $OutDir
if ($LASTEXITCODE -ne 0) { throw 'app publish failed' }
dotnet publish (Join-Path $root 'src/Spruce.Helper') -c $Configuration -r $rid --self-contained true -p:PublishSingleFile=true `
  -p:Version=$Version -o $helperOut
if ($LASTEXITCODE -ne 0) { throw 'helper publish failed' }

$OutDir = (Resolve-Path $OutDir).Path
foreach ($f in Get-ChildItem $helperOut -Recurse -File) {
  if ($f.Extension -eq '.pdb' -or $f.Name -eq 'appsettings.Development.json') { continue }
  $rel = [IO.Path]::GetRelativePath($helperOut, $f.FullName)
  $dest = Join-Path $OutDir $rel
  if (Test-Path $dest) {
    if ((Get-FileHash $dest).Hash -ne (Get-FileHash $f.FullName).Hash) { throw "helper and app both publish $rel with different content" }
    continue
  }
  New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
  Copy-Item $f.FullName $dest
}
Remove-Item $helperOut -Recurse -Force
Get-ChildItem $OutDir -Recurse -Filter *.pdb | Remove-Item -Force

foreach ($need in 'CleanMyWindows.exe', 'CleanMyWindows.Helper.exe', 'Assets/Spruce.ico', 'catalog/tweaks', 'catalog/junk') {
  if (-not (Test-Path (Join-Path $OutDir $need))) { throw "stage is missing $need" }
}
$count = (Get-ChildItem $OutDir -Recurse -File).Count
$mb = [math]::Round(((Get-ChildItem $OutDir -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB, 1)
Write-Host "Staged $Arch $Version in ${OutDir}: $count files, $mb MB"
