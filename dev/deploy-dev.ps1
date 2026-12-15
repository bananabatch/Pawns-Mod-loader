# Developer helper: put the freshly built loader into the game and install + approve the example mod.
# Run from the repo root after `dotnet build -c Release`. Close the game first.
param(
    [string]$GameDir = (Resolve-Path "$PSScriptRoot\..\.."),
    [string]$Mod = "$PSScriptRoot\..\examples\HelloPawns\bin\HelloPawns.spacemod",
    [string]$ModId = "pawn.hellopawns"
)
$ErrorActionPreference = 'Stop'
$installer = "$PSScriptRoot\..\src\Pawns.Installer\bin\Release\net9.0\PawnsInstaller.exe"
$loader = "$PSScriptRoot\..\src\Pawns.Loader\bin\Release\net9.0"

& $installer install $GameDir $loader
if ($LASTEXITCODE -ne 0) { throw "install failed" }
& $installer uninstall-mod $ModId
& $installer install-mod $Mod
if ($LASTEXITCODE -ne 0) { throw "install-mod failed" }
& $installer approve $GameDir $ModId
if ($LASTEXITCODE -ne 0) { throw "approve failed" }
& $installer status $GameDir
