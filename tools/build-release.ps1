# Builds the installer: dist\Padvane-<version>-setup.exe
# Needs the .NET 10 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

[xml]$props = Get-Content 'Directory.Build.props'
$version = $props.Project.PropertyGroup.Version
Write-Host "Padvane $version"

dotnet test -c Release
if ($LASTEXITCODE) { throw 'tests failed' }

Remove-Item -Recurse -Force publish, dist -ErrorAction SilentlyContinue
dotnet publish src/Padvane.App -c Release -r win-x64 --self-contained true -p:DebugType=none -o publish/Padvane
if ($LASTEXITCODE) { throw 'publish failed' }

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found' }
& $iscc /Q "/DAppVersion=$version" installer\Padvane.iss
if ($LASTEXITCODE) { throw 'installer build failed' }

Get-ChildItem dist | ForEach-Object { "{0}  {1:N1} MB" -f $_.Name, ($_.Length / 1MB) }
