# Builds the Microsoft Store package: dist\Padvane-<version>.msix (unsigned; the Store signs it).
#   -Register   also installs the package layout on this PC to try it (needs Developer Mode)
# Needs the .NET 10 SDK; Microsoft's packaging tools are downloaded into .tools on first use.
param([switch]$Register)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

[xml]$props = Get-Content 'Directory.Build.props'
$version = $props.Project.PropertyGroup.Version
# the Store wants four numbers with the last one 0: 1.2.3-beta -> 1.2.3.0
# (so a final release must not reuse a beta's numbers: 1.0.0-beta is followed by 1.0.1, not 1.0.0)
$numeric = ($version -split '-')[0] + '.0'
$id = Get-Content store/identity.json -Raw | ConvertFrom-Json
Write-Host "Padvane $version (package $numeric, $($id.name))"

# Microsoft's packaging tools (makeappx, makepri) from NuGet
$toolsVersion = '10.0.28000.3231'
$tools = Join-Path $root ".tools\buildtools-$toolsVersion"
if (-not (Test-Path $tools)) {
    New-Item -ItemType Directory -Force (Join-Path $root '.tools') | Out-Null
    $zip = Join-Path $root '.tools\buildtools.zip'
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/$toolsVersion/microsoft.windows.sdk.buildtools.$toolsVersion.nupkg" -OutFile $zip
    Expand-Archive $zip $tools
    Remove-Item $zip
}
$bin = Get-ChildItem "$tools\bin\*\x64" -Directory | Select-Object -First 1
$makeappx = Join-Path $bin.FullName 'makeappx.exe'
$makepri = Join-Path $bin.FullName 'makepri.exe'

$layout = Join-Path $root 'publish\store'
Remove-Item -Recurse -Force $layout -ErrorAction SilentlyContinue
dotnet publish src/Padvane.App -c Release -r win-x64 --self-contained true -p:Store=true -p:DebugType=none -o $layout
if ($LASTEXITCODE) { throw 'publish failed' }

Copy-Item store\Assets\* (Join-Path $layout 'Assets') -Force
Copy-Item LICENSE (Join-Path $layout 'LICENSE.txt')
$manifest = (Get-Content store\AppxManifest.xml -Raw).
    Replace('{Name}', $id.name).Replace('{Publisher}', [Security.SecurityElement]::Escape($id.publisher)).
    Replace('{PublisherDisplayName}', [Security.SecurityElement]::Escape($id.publisher_display_name)).Replace('{Version}', $numeric)
Set-Content (Join-Path $layout 'AppxManifest.xml') $manifest -Encoding utf8

# resources.pri lets Windows pick the right size of each logo
$priConfig = Join-Path $env:TEMP 'padvane-priconfig.xml'
& $makepri createconfig /cf $priConfig /dq en-US /pv 10.0.0 /o | Out-Null
& $makepri new /pr $layout /cf $priConfig /mn (Join-Path $layout 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') /o | Out-Null
if ($LASTEXITCODE) { throw 'makepri failed' }

New-Item -ItemType Directory -Force dist | Out-Null
$out = "dist\Padvane-$version.msix"
& $makeappx pack /d $layout /p $out /o | Out-Null
if ($LASTEXITCODE) { throw 'makeappx failed' }
"{0}  {1:N1} MB" -f $out, ((Get-Item $out).Length / 1MB)

if ($Register) {
    Add-AppxPackage -Register (Join-Path $layout 'AppxManifest.xml') -ForceUpdateFromAnyVersion
    "registered $($id.name) from $layout"
}
