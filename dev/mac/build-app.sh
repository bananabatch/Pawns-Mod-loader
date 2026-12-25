#!/bin/bash
# Builds the manager on a Mac and packs it as dist/PawnsModLoader-<version>-mac.dmg. The loader has to be built first.
# Needs .NET 9 with its Mac parts (dotnet workload install macos) and Xcode.
set -eu
cd "$(dirname "$0")/../.."
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Pawns.Manager.Mac/Pawns.Manager.Mac.csproj | head -1)
rm -rf build/mac && mkdir -p build/mac dist
dotnet publish src/Pawns.Manager.Mac -c Release --nologo -v q
app=$(find src/Pawns.Manager.Mac/bin/Release -name "*.app" -maxdepth 4 | head -1)
target="build/mac/Pawns Mod Loader.app"
ditto "$app" "$target"
licenses="$target/Contents/Resources/Licenses"; mkdir -p "$licenses"
cp LICENSE THIRD-PARTY-NOTICES.txt "$licenses/"
runtime=$(ls -d ~/.nuget/packages/microsoft.netcore.app.runtime.osx-arm64/9.* | sort -V | tail -1)
cp "$runtime/LICENSE.TXT" "$licenses/dotnet LICENSE.txt"; cp "$runtime/THIRD-PARTY-NOTICES.TXT" "$licenses/dotnet THIRD-PARTY-NOTICES.txt"
# Without an Apple developer account the signature only says that nothing in the app was damaged on the way.
codesign --force --deep --sign - "$target"
codesign --verify --deep --strict "$target"
ln -s /Applications build/mac/Applications
hdiutil create -quiet -volname "Pawns Mod Loader" -srcfolder build/mac -ov -format UDZO "dist/PawnsModLoader-$version-mac.dmg"
ls -l dist/*.dmg; find "$target" -maxdepth 3 | head -30
