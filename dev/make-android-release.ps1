# Makes the zip players download for their phone: dist\PawnsAndroidPatcher-<version>-windows.zip and its SHA-256 beside it.
# It publishes nothing. In the zip are the patcher, .NET as Microsoft's own signed files (see make-release.ps1 for why), and
# in its app folder our own files for the modded game. The game itself is never in it: the patcher gets that from the
# official site on the player's own PC.
#
#     dev\make-android-release.ps1 -DotNet C:\dotnet\dotnet.exe -GameDir "C:\Games\Rocket Foundry"
param(
    [string]$DotNet = "dotnet",
    [string]$GameDir,    # the PC game, only to compile against; without it, the folder above this repository
    [string]$Project     # another patcher project, for trying this script
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
if (-not $Project) { $Project = "$root\src\Pawns.Android.Patcher\Pawns.Android.Patcher.csproj" }

# The finished 0Harmony.dll as it was tried on a real phone. A changed tool, or another Harmony, gives another file: try that
# one on a phone first, then put its SHA-256 here.
$triedHarmony = '59ec11f0cfd87302db63b89aaf787ae1e9c02f0310f9a4e131b3d6efec58ec81'
$payload = 'Pawns.Loader.dll', 'Pawns.Android.dll', '0Harmony.dll', 'Mono.Cecil.dll'
$icons = @{ 'icon.png' = 192; 'icon_background.png' = 432; 'icon_foreground.png' = 432; 'icon_monochrome.png' = 432 }
# Libraries by others that may be in the zip. A new one needs its license in THIRD-PARTY-NOTICES.txt before it goes here.
$libraries = '0Harmony', 'Mono.Cecil', 'Mono.Cecil.Mdb', 'Mono.Cecil.Pdb', 'Mono.Cecil.Rocks'

$version = ([xml](Get-Content $Project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "there is no Version in $Project" }
$stage = "$root\dist\android-stage"
$folder = "$stage\Pawns Android Patcher"
$parts = "$stage\parts"
$zip = "$root\dist\PawnsAndroidPatcher-$version-windows.zip"
# Gone first, so that an older zip is never taken for the new one when something below stops.
foreach ($old in $stage, $zip, "$zip.sha256") { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }

function Publish-Project([string]$path, [string]$to, [string[]]$more) {
    # The slash at the end and not a backslash: that one would swallow the quote behind it.
    if ($GameDir) { $more += "-p:GameDir=$($GameDir.TrimEnd('\', '/'))/" }
    & $DotNet publish $path -c Release -o $to --nologo -v q @more
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $path -Leaf) could not be built" }
}

# ---- Our files for the modded game ----------------------------------------------------------------------

Publish-Project "$root\src\Pawns.Loader.Android\Pawns.Loader.Android.csproj" "$parts\loader"
# The loader writes one of these into its log, and the patcher reads the other to see whether a phone has an older one.
$says = [regex]::Match((Get-Content "$root\src\Pawns.Loader\Entry.cs" -Raw), 'const string Version = "([\d.]+)"').Groups[1].Value
$has = [Reflection.AssemblyName]::GetAssemblyName("$parts\loader\Pawns.Loader.dll").Version.ToString(3)
if ($says -ne $has) { throw "the loader calls itself $says in Entry.cs, but Pawns.Loader.Android.csproj makes it $has" }
Publish-Project "$root\src\Pawns.Harmony.Android\Pawns.Harmony.Android.csproj" "$parts\harmony"
# What lies beside the loader is the Harmony for PCs.
& $DotNet "$parts\harmony\Pawns.Harmony.Android.dll" "$parts\loader\0Harmony.dll" "$parts\0Harmony.dll"
if ($LASTEXITCODE -ne 0) { throw "0Harmony.dll for phones could not be made" }

# ---- The patcher and its .NET ---------------------------------------------------------------------------

Publish-Project $Project $folder @('-r', 'win-x64', '--self-contained', 'false', '-p:AppHostDotNetSearch=AppRelative',
    '-p:AppHostRelativeDotNet=./dotnet', '-p:SatelliteResourceLanguages=en')
$configs = @(Get-ChildItem $folder -Filter *.runtimeconfig.json)
if ($configs.Count -ne 1) { throw "the patcher should have one .runtimeconfig.json, but there are $($configs.Count)" }
$program = $configs[0].Name.Replace('.runtimeconfig.json', '')

# The parts of .NET it asks for, from the .NET that built it.
$home9 = Split-Path (Get-Command $DotNet).Source
$options = (Get-Content $configs[0].FullName -Raw | ConvertFrom-Json).runtimeOptions
$installed = & $DotNet --list-runtimes
$frameworks = @(@($options.framework) + @($options.frameworks) | Where-Object { $_ } | ForEach-Object { $_.name })
foreach ($framework in $frameworks) {
    $newest = $installed | Where-Object { $_ -match "^$([regex]::Escape($framework)) (9\.0\.\d+) " } |
        ForEach-Object { [version]($_.Split(' ')[1]) } | Sort-Object | Select-Object -Last 1
    if (-not $newest) { throw "$framework 9 is missing on this PC" }
    New-Item -ItemType Directory -Force "$folder\dotnet\shared\$framework" | Out-Null
    Copy-Item "$home9\shared\$framework\$newest" "$folder\dotnet\shared\$framework\$newest" -Recurse
    if ($framework -eq 'Microsoft.NETCore.App') {
        New-Item -ItemType Directory -Force "$folder\dotnet\host\fxr" | Out-Null
        Copy-Item "$home9\host\fxr\$newest" "$folder\dotnet\host\fxr\$newest" -Recurse
    }
    # The languages of .NET's own messages; the program is in English.
    Get-ChildItem "$folder\dotnet\shared\$framework\$newest" -Directory | Remove-Item -Recurse -Force
}
Copy-Item "$home9\LICENSE.txt", "$home9\ThirdPartyNotices.txt" "$folder\dotnet"

# ---- The rest -------------------------------------------------------------------------------------------

if (Test-Path "$folder\app") { Remove-Item "$folder\app" -Recurse -Force }
New-Item -ItemType Directory "$folder\app\icon" | Out-Null
# Pawns.Android.dll from where the Harmony tool used it, so the two fit together.
Copy-Item "$parts\loader\Pawns.Loader.dll", "$parts\loader\Mono.Cecil.dll", "$parts\harmony\Pawns.Android.dll", "$parts\0Harmony.dll" "$folder\app"
foreach ($name in $icons.Keys) { Copy-Item "$root\packaging\android\icon\$name" "$folder\app\icon" }
Copy-Item "$root\LICENSE" "$folder\LICENSE.txt"
Copy-Item "$root\THIRD-PARTY-NOTICES.txt" $folder
# The guide opens in Notepad, so without the marks for GitHub, its links within the page and the part for mod makers.
$guide = (Get-Content "$root\docs\ANDROID.md" -Raw -Encoding utf8) -replace "`r`n", "`n" -replace '(?s)\n## For mod makers\n.*', "`n" -replace '(?m)^- \[[^\]]*\]\(#[^)]*\)\n', '' -replace '\n{3,}', "`n`n"
# Names of buttons that start with a small letter would get lost in the sentence, so those get quotes.
$guide = $guide -creplace '\*\*([a-z][^*]*)\*\*', '"$1"' -replace '(?m)^### (.*)$', '---- $1 ----'
$guide = $guide -replace '\[([^\]]*)\]\(#[^)]*\)', '"$1"' -replace '\[([^\]]*)\]\((https:[^)]*)\)', '$1 ($2)' -replace '(?m)^#+ (.*)$', '==== $1 ====' -replace '\*\*|`', ''
if ($guide -match '\]\(|\*\*') { throw "Guide.txt still has marks for GitHub in it" }
[IO.File]::WriteAllText("$folder\Guide.txt", $guide.Trim().Replace("`n", "`r`n") + "`r`n", (New-Object Text.UTF8Encoding $true))
Get-ChildItem $folder -Filter *.pdb -Recurse | Remove-Item -Force
(Get-Content "$root\packaging\android\Read me first.txt" -Raw).Replace('{version}', $version).Replace('{program}', "$program.exe") |
    Out-File "$folder\Read me first.txt" -Encoding utf8

# ---- Is it all there, and nothing else? -----------------------------------------------------------------

foreach ($need in @("$program.exe", "$program.dll", 'Read me first.txt', 'Guide.txt', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'dotnet\LICENSE.txt',
    'dotnet\ThirdPartyNotices.txt', 'dotnet\host\fxr', 'dotnet\shared\Microsoft.NETCore.App') + ($payload | ForEach-Object { "app\$_" }) + ($icons.Keys | ForEach-Object { "app\icon\$_" })) {
    if (-not (Test-Path "$folder\$need")) { throw "$need is missing from the release" }
}
$inApp = @(Get-ChildItem "$folder\app" -Recurse -File)
if ($inApp.Count -ne $payload.Count + $icons.Count) { throw "the app folder has files that don't belong there: $($inApp.Name -join ', ')" }

foreach ($file in Get-ChildItem "$folder\dotnet" -Recurse -Include *.dll, *.exe) {
    if ((Get-AuthenticodeSignature $file.FullName).Status -ne 'Valid') { throw "$($file.Name) is not signed by Microsoft" }
}

# One letter per byte, to look for text in any file.
$latin = [Text.Encoding]::GetEncoding(28591)
$private = $env:USERPROFILE, $root | Where-Object { $_ }
$size = 0
foreach ($file in Get-ChildItem $folder -Recurse -File -Force | Where-Object { -not $_.FullName.StartsWith("$folder\dotnet\") }) {
    $name = $file.FullName.Substring($folder.Length + 1)
    $size += $file.Length
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $text = $latin.GetString($bytes)

    # By what is in a file and not only by its name, so a renamed one is found too.
    if ($text.StartsWith("PK$([char]3)$([char]4)")) { throw "$name is an archive or an APK. The game must not be in the release." }
    if ($text.StartsWith('GDPC')) { throw "$name is a file of the game" }
    if ($text -cmatch '-----BEGIN [A-Z ]*(PRIVATE KEY|CERTIFICATE)-----' -or $text -cmatch '^\x30[\x80-\x84]') { throw "$name is a key or a certificate. Never give one away." }
    if ($text.StartsWith('MZ')) {
        $assembly = try { [Reflection.AssemblyName]::GetAssemblyName($file.FullName).Name } catch [BadImageFormatException] { $null }
        if (-not $assembly) { if ($name -ne "$program.exe") { throw "$name is a program nobody expected here" } }
        elseif ($assembly -ne $program -and $assembly -notlike 'Pawns.*' -and $assembly -notin $libraries) {
            throw "$name ($assembly) doesn't belong in the release. If it is a new library, see `$libraries in this script. If it is the game's, find out how it got in."
        }
    }
    elseif ($file.Extension -notin '.json', '.txt', '.png') { throw "$name is a kind of file nobody expected here" }

    foreach ($secret in $private) {
        if ($text.IndexOf($secret, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $text.IndexOf(($secret.ToCharArray() -join "`0"), [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "$name has a folder name of this PC in it"
        }
    }
}
if ($size -gt 25MB) { throw "without .NET it is $([math]::Round($size / 1MB)) MB. Something big got in." }

foreach ($dll in $payload) {
    $path = "$folder\app\$dll"
    $assembly = [Reflection.AssemblyName]::GetAssemblyName($path).Name
    if ("$assembly.dll" -ne $dll) { throw "app\$dll is really $assembly" }
    # The mark is an assembly attribute, and those are stored as UTF-8. The loader's own code asks for the mark by name too, but
    # text in code is stored as UTF-16, so that isn't found here.
    if ($latin.GetString([IO.File]::ReadAllBytes($path)).Contains('PawnsTestBuild')) { throw "app\$dll is marked as a test build. Those run code from the phone's shared storage and are never for players." }
}
$harmony = (Get-FileHash "$folder\app\0Harmony.dll").Hash.ToLowerInvariant()
if ($harmony -ne $triedHarmony) { throw "app\0Harmony.dll is not the one that was tried on a phone. See `$triedHarmony in this script. This one is $harmony" }
foreach ($name in $icons.Keys) {
    $b = [IO.File]::ReadAllBytes("$folder\app\icon\$name")
    $across = 0; $down = 0
    if ($latin.GetString($b, 1, 3) -eq 'PNG') { $across = $b[18] * 256 + $b[19]; $down = $b[22] * 256 + $b[23] }
    if ($across -ne $icons[$name] -or $down -ne $icons[$name]) { throw "app\icon\$name should be a PNG of $($icons[$name]) by $($icons[$name]), not $across by $down" }
}

# ---- The zip --------------------------------------------------------------------------------------------

# Not Compress-Archive: Windows PowerShell writes folder names with \ into the zip, and other systems then unpack it wrongly.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($file in Get-ChildItem $folder -Recurse -File) {
        $name = $file.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name, 'Optimal')
    }
} finally { $archive.Dispose() }
$hash = (Get-FileHash $zip).Hash.ToLowerInvariant()
# With a plain line end, or "sha256sum -c" looks for a file with a name that isn't there.
[IO.File]::WriteAllText("$zip.sha256", "$hash *$(Split-Path $zip -Leaf)`n")
Remove-Item $stage -Recurse -Force
Write-Host "$zip  $([math]::Round((Get-Item $zip).Length / 1MB)) MB  SHA256 $hash"
