# Builds the installer to hand to people.
#   .\build.ps1 -Version 1.0.0           one setup exe that carries the launcher inside (no server needed)
#   .\build.ps1 -Version 1.0.0 -BaseUrl https://.../x/   a small setup exe that downloads it; upload release.json and the zip to BaseUrl
param([string]$BaseUrl = '', [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'DoDoLauncher-Setup'
$releaseUrl = ''
if ($BaseUrl) {
    if (-not $BaseUrl.StartsWith('https://')) { throw 'BaseUrl must be https://' }
    $BaseUrl = $BaseUrl.TrimEnd('/') + '/'
    $releaseUrl = "$($BaseUrl)release.json"
}

& "$root\DoDoLauncher\publish.ps1" -Version $Version -ReleaseUrl $releaseUrl
$zip = Join-Path $root 'DoDoLauncher-Portable-x64.zip'

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $out | Out-Null

$options = @("-p:Version=$Version")
if ($BaseUrl) {
    $options += "-p:ReleaseUrl=$releaseUrl"
} else {
    $options += "-p:Payload=$zip"
}

$work = Join-Path $env:TEMP 'dodo-setup-build'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
dotnet build "$PSScriptRoot\DoDoSetup.csproj" -c Release -o $work @options
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed: $LASTEXITCODE" }
Copy-Item "$work\DoDoLauncher-Setup.exe" "$out\DoDoLauncher-Setup-x64.exe"
if ($BaseUrl) {
    Copy-Item $zip $out
    $setup = Join-Path $out 'DoDoLauncher-Setup-x64.exe'
    # GitHub serves "latest/download" from whichever release is newest; the package link names its own release.
    $packageBase = $BaseUrl -replace '/releases/latest/download/$', "/releases/download/v$Version/"
    $release = [ordered]@{
        # Launchers from before 1.0.0 compare this as a date-stamped number (2026.12.28.1859), so it stays fixed
        # above every such date. The real version is semver, which is all that newer launchers read.
        version     = '9999.0.0.0'
        semver      = $Version
        file        = "$($packageBase)DoDoLauncher-Portable-x64.zip"
        sha256      = (Get-FileHash $zip).Hash.ToLower()
        size        = (Get-Item $zip).Length
        setup       = "$($packageBase)DoDoLauncher-Setup-x64.exe"
        setupSha256 = (Get-FileHash $setup).Hash.ToLower()
    }
    # ASCII: a byte order mark would break the JSON reader.
    $release | ConvertTo-Json | Set-Content (Join-Path $out 'release.json') -Encoding ascii
}
foreach ($x in 'bin', 'obj') { if (Test-Path "$PSScriptRoot\$x") { Remove-Item "$PSScriptRoot\$x" -Recurse -Force } }
"Ready: $out"
