# Makes the zip players download: dist\PawnsModLoader-<version>-windows.zip.
# The program brings .NET along in its dotnet folder, so nothing has to be installed first. It publishes nothing.
# .NET stays as Microsoft's own signed files instead of being packed into one big unsigned .exe, which antivirus
# programs tend to distrust.
param([string]$DotNet = "dotnet")
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
$project = "$root\src\Pawns.Manager\Pawns.Manager.csproj"
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$stage = "$root\dist\stage"
$folder = "$stage\Pawns Mod Loader"
$zip = "$root\dist\PawnsModLoader-$version-windows.zip"

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
& $DotNet publish $project -c Release -r win-x64 --self-contained false -o $folder `
    -p:AppHostDotNetSearch=AppRelative -p:AppHostRelativeDotNet=./dotnet -p:SatelliteResourceLanguages=en
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

# The parts of .NET the program needs, from the .NET that built it.
$home9 = Split-Path (Get-Command $DotNet).Source
$runtime = (& $DotNet --list-runtimes) | Where-Object { $_ -match '^Microsoft\.WindowsDesktop\.App (9\.0\.\d+) ' } |
    ForEach-Object { [version]($_.Split(' ')[1]) } | Sort-Object | Select-Object -Last 1
if (-not $runtime) { throw "the .NET 9 Desktop Runtime is missing" }
foreach ($part in "host\fxr\$runtime", "shared\Microsoft.NETCore.App\$runtime", "shared\Microsoft.WindowsDesktop.App\$runtime") {
    New-Item -ItemType Directory -Force (Split-Path "$folder\dotnet\$part") | Out-Null
    Copy-Item "$home9\$part" "$folder\dotnet\$part" -Recurse
}
# The languages of .NET's own messages; the program is in English.
Get-ChildItem "$folder\dotnet\shared\Microsoft.WindowsDesktop.App\$runtime" -Directory | Remove-Item -Recurse -Force
Copy-Item "$home9\LICENSE.txt", "$home9\ThirdPartyNotices.txt" "$folder\dotnet"
foreach ($file in Get-ChildItem "$folder\dotnet" -Recurse -Include *.dll, *.exe) {
    if ((Get-AuthenticodeSignature $file.FullName).Status -ne 'Valid') { throw "$($file.Name) is not signed by Microsoft" }
}
Get-ChildItem $folder -Filter *.pdb -Recurse | Remove-Item -Force

@"
Pawns Mod Loader $version

1. Unzip this whole folder anywhere.
2. Open PawnsModLoader.exe (leave the other files next to it). It looks for Rocket Foundry by itself.
3. Choose "Install it into the game" on the Home page.
4. Drop .spacemod files on the window to add mods.

Windows may warn that it doesn't know the program, because it isn't signed. Choose "More info", then "Run anyway",
if you got it from https://github.com/bananabatch/Pawns-Mod-loader

To remove everything: Settings, then "Uninstall completely", then delete this folder.
"@ | Out-File "$folder\Read me first.txt" -Encoding utf8

foreach ($need in 'PawnsModLoader.exe', 'loader\Pawns.Loader.dll', 'loader\0Harmony.dll', 'dotnet\LICENSE.txt', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt') {
    if (-not (Test-Path "$folder\$need")) { throw "$need is missing from the release" }
}
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $folder -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force
Write-Host "$zip  $([math]::Round((Get-Item $zip).Length / 1MB)) MB  SHA256 $((Get-FileHash $zip).Hash)"
