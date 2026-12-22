<#
  Builds dist\Layover-Setup-<version>.exe from a clean publish.

    .\installer\build.ps1              # tests, publish, installer
    .\installer\build.ps1 -SkipTests

  The version comes from <Version> in Directory.Build.props, so bump it there and the exe, the About section
  and the installer all agree.
#>
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

$version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'No <Version> found in Directory.Build.props' }
Write-Host "Layover $version" -ForegroundColor Cyan

if (-not $SkipTests) {
    dotnet test --nologo --verbosity quiet
    if ($LASTEXITCODE) { throw 'Tests failed' }
}

# Self contained (the laptop needs no .NET install) and ReadyToRun (faster startup). Not single file: LibVLC loads
# its plugins from the libvlc folder next to the exe.
Remove-Item "$root\publish" -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish src/Layover.App -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o publish --nologo
if ($LASTEXITCODE) { throw 'Publish failed' }

$iscc = @(
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup (ISCC.exe) not found. Install it from https://jrsoftware.org/isinfo.php' }

& $iscc /Q "/DAppVersion=$version" installer\Layover.iss
if ($LASTEXITCODE) { throw 'Inno Setup failed' }

$setup = Get-Item "$root\dist\Layover-Setup-$version.exe"
$publishMb = (Get-ChildItem "$root\publish" -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Installed size {0:N0} MB, installer {1:N0} MB: {2}" -f $publishMb, ($setup.Length / 1MB), $setup.FullName) -ForegroundColor Green
