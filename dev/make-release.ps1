# Makes the zip players download: dist\PawnsModLoader-<version>-windows.zip.
# The program brings .NET along, so nothing has to be installed first. It publishes nothing.
param([string]$DotNet = "dotnet")
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
$project = "$root\src\Pawns.Manager\Pawns.Manager.csproj"
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$stage = "$root\dist\stage"
$folder = "$stage\Pawns Mod Loader"
$zip = "$root\dist\PawnsModLoader-$version-windows.zip"

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
& $DotNet publish $project -c Release -r win-x64 --self-contained true -o $folder `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:SatelliteResourceLanguages=en
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

# The licenses of the .NET files inside the program.
$packs = (& $DotNet nuget locals global-packages --list) -replace '^[^:]+:\s*', ''
New-Item -ItemType Directory -Force "$folder\dotnet licenses" | Out-Null
foreach ($pack in 'microsoft.netcore.app.runtime.win-x64', 'microsoft.windowsdesktop.app.runtime.win-x64') {
    $newest = Get-ChildItem (Join-Path $packs $pack) | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    foreach ($file in Get-ChildItem $newest.FullName -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)' }) {
        Copy-Item $file.FullName "$folder\dotnet licenses\$($pack.Split('.')[1])-$($file.BaseName).txt"
    }
}
Get-ChildItem $folder -Filter *.pdb -Recurse | Remove-Item -Force

@"
Pawns Mod Loader $version

1. Unzip this whole folder anywhere.
2. Open PawnsModLoader.exe. It looks for Rocket Foundry by itself.
3. Choose "Install it into the game" on the Home page.
4. Drop .spacemod files on the window to add mods.

Windows may warn that it doesn't know the program, because it isn't signed. Choose "More info", then "Run anyway",
if you got it from https://github.com/bananabatch/Pawns-Mod-loader

To remove everything: Settings, then "Uninstall completely", then delete this folder.
"@ | Out-File "$folder\Read me first.txt" -Encoding utf8

foreach ($need in 'PawnsModLoader.exe', 'loader\Pawns.Loader.dll', 'loader\0Harmony.dll', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt') {
    if (-not (Test-Path "$folder\$need")) { throw "$need is missing from the release" }
}
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $folder -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force
Write-Host "$zip  $([math]::Round((Get-Item $zip).Length / 1MB)) MB  SHA256 $((Get-FileHash $zip).Hash)"
