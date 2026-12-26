#!/bin/bash
# Goes through the manager on a Mac, with the game beside it, and takes a picture after each step.
# Usage: test-app.sh <Pawns Mod Loader.dmg> <Rocket Foundry.app> <folder for the pictures>
set -u
dmg=$1; game=$2; mkdir -p "$3"; out=$(cd "$3" && pwd); bad=0
here=$(cd "$(dirname "$0")" && pwd)
swiftc -O "$here/press.swift" -o "$RUNNER_TEMP/press" || exit 1
home="$HOME/Library/Application Support/PawnsModLoader"; data="$HOME/Library/Application Support/Godot/app_userdata/Rocket Foundry"
p() { "$RUNNER_TEMP/press" "Pawns Mod Loader" "$@" || bad=1; sleep 1.5; }
shot() { screencapture -x "$out/$1.png"; }
check() { if eval "$2"; then echo "ok    $1"; else echo "WRONG $1"; bad=1; fi; }
running() { pgrep -f "PawnsModLoader/game/.*/Contents/MacOS/Rocket Foundry" > /dev/null; }

# The pretend graphics card only works with OpenGL, so choose it as a player would in the game's settings.
mkdir -p "$data"
printf 'config_version=5\n\n[rendering]\n\nrenderer/rendering_method="gl_compatibility"\n' > "$data/renderer_override.cfg"
printf '[renderer]\n\nchoice="opengl"\n' > "$data/renderer_state.cfg"
mv "$game" "/Applications/Rocket Foundry.app"
hdiutil attach -nobrowse -quiet "$dmg" && cp -R /Volumes/Pawns*/"Pawns Mod Loader.app" /Applications/ && ls /Volumes/Pawns*/ && hdiutil detach -quiet /Volumes/Pawns*
# Both came from a browser and were approved, as on a player's Mac. macOS may pass the mark on to what the app writes.
mark="$(printf %x "$(date +%s)");Safari;$(uuidgen)"; for a in "Pawns Mod Loader" "Rocket Foundry"; do xattr -rw com.apple.quarantine "0181;$mark" "/Applications/$a.app"; xattr -w com.apple.quarantine "01c1;$mark" "/Applications/$a.app"; done
codesign -dv "/Applications/Pawns Mod Loader.app" 2>&1 | grep -E "Signature|flags"; du -sh "/Applications/Pawns Mod Loader.app"

open "/Applications/Pawns Mod Loader.app" --stdout "$out/app.txt" --stderr "$out/app.txt"; sleep 8
shot 01-first-start; "$RUNNER_TEMP/press" "Pawns Mod Loader" tree > "$out/tree.txt"; head -c 9000 "$out/tree.txt"
check "it is open" 'pgrep -x PawnsModLoader > /dev/null'
source "$here/steps.sh"
echo "== what the app printed"; tail -c 3000 "$out/app.txt"
ls ~/Library/Logs/DiagnosticReports/*.ips 2>/dev/null | head; exit $bad
