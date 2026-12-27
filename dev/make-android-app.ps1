# Makes the app players install on their phone: dist\PawnsPatcher-<version>.apk, with its sha256. It publishes nothing.
#
# It takes our files for the modded game (the loader, Harmony for Android and so on) out of the finished Windows patcher, so make
# that first: dev\make-android-release.ps1 checks them. That way both patchers always make the same game.
#
# Needs .NET for Android (dotnet workload install android), the Android SDK with platform 35, a JDK, and the key the app is
# signed with. The key is never in this repository. Phones only take an update that is signed with the same one.
param(
    [string]$DotNet = "dotnet",
    [Parameter(Mandatory)][string]$AndroidSdk,
    [Parameter(Mandatory)][string]$Jdk,
    [Parameter(Mandatory)][string]$KeyStore,       # a PKCS12 file with the key "pawns"
    [Parameter(Mandatory)][string]$PasswordFile,   # its password, twice, each on a line of its own
    [string]$BuildTools = "36.0.0",
    [string]$PackageSource                          # a folder with .nupkg files, for working without nuget.org
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
$project = "$root\src\Pawns.Android.App\Pawns.Android.App.csproj"
$version = ([xml](Get-Content $project)).Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ } | Select-Object -First 1
$apk = "$root\dist\PawnsPatcher-$version.apk"
foreach ($old in $apk, "$apk.sha256") { if (Test-Path $old) { Remove-Item $old -Force } }

$patcher = Get-ChildItem "$root\dist\PawnsAndroidPatcher-*-windows.zip" | Sort-Object LastWriteTime | Select-Object -Last 1
if (-not $patcher) { throw "make the Windows patcher first: dev\make-android-release.ps1" }
$payload = "$root\dist\app-payload"
if (Test-Path $payload) { Remove-Item $payload -Recurse -Force }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($patcher.FullName)
try {
    foreach ($entry in $zip.Entries | Where-Object { $_.FullName -match '^[^/]+/app/(.+)$' }) {
        $to = Join-Path $payload ($entry.FullName -replace '^[^/]+/app/', '')
        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $to)
    }
} finally { $zip.Dispose() }

# From nothing, because an unfinished build before this one can leave an app without a signature behind.
foreach ($folder in 'bin', 'obj') { if (Test-Path "$root\src\Pawns.Android.App\$folder") { Remove-Item "$root\src\Pawns.Android.App\$folder" -Recurse -Force } }
$options = @("-p:PayloadDir=$payload", "-p:AndroidSdkDirectory=$AndroidSdk", "-p:JavaSdkDirectory=$Jdk", "-p:AndroidSdkBuildToolsVersion=$BuildTools",
    '-p:AndroidKeyStore=true', "-p:AndroidSigningKeyStore=$KeyStore", '-p:AndroidSigningKeyAlias=pawns', "-p:AndroidSigningStorePass=file:$PasswordFile", "-p:AndroidSigningKeyPass=file:$PasswordFile")
if ($PackageSource) { $options += "-p:RestoreAdditionalProjectSources=$PackageSource" }
& $DotNet build $project -c Release -v q --nologo @options
if ($LASTEXITCODE -ne 0) { throw "the build failed" }
$built = @(Get-ChildItem "$root\src\Pawns.Android.App\bin\Release" -Recurse -Filter '*-Signed.apk')
if ($built.Count -ne 1) { throw "expected one signed app, found $($built.Count)" }

# ---- Is it what players should get? ---------------------------------------------------------------------

$tools = "$AndroidSdk\build-tools\$BuildTools"
$signed = & "$Jdk\bin\java.exe" -jar "$tools\lib\apksigner.jar" verify --print-certs $built[0].FullName
if ($LASTEXITCODE -ne 0) { throw "the signature is not right" }
if (-not ($signed -match 'CN=Pawns Mod Loader')) { throw "the app is signed with another key: $signed" }
& "$tools\zipalign.exe" -c -P 16 4 $built[0].FullName
if ($LASTEXITCODE -ne 0) { throw "the app is not aligned" }
$zip = [IO.Compression.ZipFile]::OpenRead($built[0].FullName)
try { $names = @($zip.Entries | ForEach-Object { $_.FullName }) } finally { $zip.Dispose() }
foreach ($file in Get-ChildItem $payload -Recurse -File) {
    $name = 'assets/payload/' + $file.FullName.Substring($payload.Length + 1).Replace('\', '/')
    if ($name -notin $names) { throw "$name is missing from the app" }
}
foreach ($name in $names) { if ($name -match '\.(apk|pck|pfx|keystore|jks|pem)$' -or $name -match 'RocketFoundry|GodotSharp') { throw "$name must not be in the app" } }

Copy-Item $built[0].FullName $apk
Remove-Item $payload -Recurse -Force
$hash = (Get-FileHash $apk).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$apk.sha256", "$hash *$(Split-Path $apk -Leaf)`n")
Write-Host "$apk  $([math]::Round((Get-Item $apk).Length / 1MB, 1)) MB  SHA256 $hash"
