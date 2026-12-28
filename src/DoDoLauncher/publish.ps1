# Builds the copy to hand to other people: one exe with .NET inside, and none of your Data or Mods.
param([ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.0.0', [string]$ReleaseUrl = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $env:TEMP 'dodo-publish'
$zip = Join-Path $root 'DoDoLauncher-Portable-x64.zip'

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish "$PSScriptRoot\DoDoLauncher.csproj" -c Release -r win-x64 --self-contained -o "$out\DoDoLauncher" `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none "-p:Version=$Version" "-p:ReleaseUrl=$ReleaseUrl"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $LASTEXITCODE" }

# The Vietnamese app's own installer, so the recipient does not have to download it.
$version = (Invoke-RestMethod 'https://assets.silverpalacetools.com/vi-tools/manifest.json').app.version
$name = "SilverPalaceTools-VietHoa-Setup-$version.exe"
$setup = Join-Path $env:TEMP $name
if (Test-Path $setup) { Remove-Item $setup }
$done = $false
for ($try = 0; $try -lt 40 -and -not $done; $try++) {
    curl.exe -s -f -L -C - --max-time 300 -o $setup "https://assets.silverpalacetools.com/vi-tools/$name"
    $done = $LASTEXITCODE -eq 0
}
if (-not $done -or (Get-Item $setup).VersionInfo.ProductVersion.Trim() -ne $version) { throw "Vietnamese installer: download failed" }
New-Item -ItemType Directory "$out\DoDoLauncher\VietHoa" | Out-Null
Copy-Item $setup "$out\DoDoLauncher\VietHoa"

if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out\DoDoLauncher" -DestinationPath $zip
"Ready: $zip"
