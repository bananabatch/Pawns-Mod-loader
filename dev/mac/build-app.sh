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

# The .dmg's window shows where to drag the app and what to do about macOS's first warning. The Finder writes that down in
# the disk itself, so it is made as one that can be changed, arranged, and packed after that.
mkdir build/mac/.background
swift dev/mac/dmg-picture.swift build/mac/.background/picture.tiff
hdiutil create -quiet -volname "Pawns Mod Loader" -srcfolder build/mac -ov -format UDRW build/open.dmg
hdiutil attach -quiet -readwrite -noverify -noautoopen build/open.dmg
for i in $(seq 1 30); do   # the Finder needs a moment to notice the new disk
  [ "$(osascript -e 'tell application "Finder" to exists disk "Pawns Mod Loader"' 2>/dev/null)" = true ] && break; sleep 1
done
arrange() { osascript <<'END'
with timeout of 120 seconds
  tell application "Finder" to tell disk "Pawns Mod Loader"
    open
    set theWindow to container window
    set current view of theWindow to icon view
    set toolbar visible of theWindow to false
    set statusbar visible of theWindow to false
    set bounds of theWindow to {200, 120, 860, 600}
    set how to icon view options of theWindow
    set arrangement of how to not arranged
    set icon size of how to 112
    set text size of how to 13
    set background picture of how to file ".background:picture.tiff"
    set position of item "Pawns Mod Loader.app" to {170, 150}
    set position of item "Applications" to {490, 150}
    update without registering applications
    delay 3
    close
  end tell
end timeout
END
}
arrange || { sleep 5; arrange; }
sync; sleep 3
rm -rf "/Volumes/Pawns Mod Loader/.fseventsd"
hdiutil detach -quiet "/Volumes/Pawns Mod Loader" || { sleep 5; hdiutil detach -force "/Volumes/Pawns Mod Loader"; }
hdiutil convert -quiet build/open.dmg -format UDZO -imagekey zlib-level=9 -ov -o "dist/PawnsModLoader-$version-mac.dmg"

# What people get, looked at once more: the app is still whole, and the window knows its picture and where the icons go.
hdiutil attach -quiet -readonly -nobrowse "dist/PawnsModLoader-$version-mac.dmg"
codesign --verify --deep --strict "/Volumes/Pawns Mod Loader/Pawns Mod Loader.app"
for what in Iloc 'pBBk|backgroundImageAlias'; do
  LC_ALL=C grep -aqE "$what" "/Volumes/Pawns Mod Loader/.DS_Store" || { echo "the Finder didn't write down how the window looks ($what)"; exit 1; }
done
hdiutil detach -quiet "/Volumes/Pawns Mod Loader" || { sleep 5; hdiutil detach -force "/Volumes/Pawns Mod Loader"; }
ls -l dist/*.dmg; find "$target" -maxdepth 3 | head -30
