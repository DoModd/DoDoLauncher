# Builds the current source and publishes it as a new GitHub release. Installed launchers pick it up on start.
#   .\release.ps1 -Version 1.0.1 -Notes "what changed"
# Versions are SemVer: 1.0.1 for fixes, 1.1.0 for features, 2.0.0 for big changes. The tag is v<Version>.
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$Repo = 'DoModd/DoDoLauncher', [string]$Notes = '',
    [string]$Gh = $(if (Test-Path "$PSScriptRoot\gh.exe") { "$PSScriptRoot\gh.exe" } else { 'gh' }))
$ErrorActionPreference = 'Stop'

# The number has to go up, or installed launchers would never see this release.
$known = @(& $Gh api "repos/$Repo/tags" --paginate --jq '.[].name') | Where-Object { $_ -match '^v\d+\.\d+\.\d+$' } | ForEach-Object { [Version]$_.Substring(1) }
if ($known -contains [Version]$Version) { throw "v$Version already exists." }
$newest = $known | Sort-Object -Descending | Select-Object -First 1
if ($newest -and [Version]$Version -le $newest) { throw "v$Version is not above the newest release v$newest." }

& "$PSScriptRoot\build.ps1" -BaseUrl "https://github.com/$Repo/releases/latest/download/" -Version $Version
$out = Join-Path (Split-Path $PSScriptRoot) 'DoDoLauncher-Setup'
if (-not $Notes) { $Notes = "DoDo Launcher v$Version" }
& $Gh release create "v$Version" "$out\DoDoLauncher-Setup-x64.exe" "$out\DoDoLauncher-Portable-x64.zip" "$out\release.json" `
    --repo $Repo --title "DoDo Launcher v$Version" --notes $Notes --latest
if ($LASTEXITCODE -ne 0) { throw "gh release create failed: $LASTEXITCODE" }
"Published v$Version"