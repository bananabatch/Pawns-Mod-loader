#!/bin/bash
# Looks at the untouched Mac game: how it is signed, what it may do, and whether it opens on this Mac.
# Who signed it is nobody's business in a public log, so names and team ids are left out.
# Usage: facts.sh <Rocket Foundry.app> <folder for the results>
set -u
app=$1; out=$2; mkdir -p "$out"
hide() { sed -E 's/^(Authority=Developer ID Application).*/\1 (name left out)/; s/^TeamIdentifier=not set$/TeamIdentifier: none/; s/^TeamIdentifier=.*/TeamIdentifier: there is one/; s/\([A-Z0-9]{10}\)/(id left out)/g; /^origin=/d'; }
step() { echo; echo "== $*"; }

step system; sw_vers; uname -m; sysctl -n machdep.cpu.brand_string; spctl --status; csrutil status
system_profiler SPDisplaysDataType | grep -E "Chipset|Metal|Resolution"
xcode-select -p; ls -l /usr/bin/codesign /usr/bin/codesign_allocate 2>&1
step signature; codesign -dv --verbose=4 "$app" 2>&1 | grep -vE "^(Executable|Hash|CandidateCDHash|CDHash|CMSDigest|Page size|  +)" | hide
step entitlements; codesign -d --entitlements - --xml "$app" 2>/dev/null | plutil -convert xml1 -o - - | grep -E "<key>|<true|<false"
step check; codesign --verify --deep --strict "$app" 2>&1 && echo "signature is whole"; spctl -a -vv -t exec "$app" 2>&1 | hide
step libraries; for f in "$app"/Contents/Frameworks/*.dylib "$app"/Contents/Resources/data_*/lib{coreclr,clrjit,datachannel}.dylib; do echo "$(basename "$f"): $(codesign -dv "$f" 2>&1 | hide | grep -E "flags|TeamId|not signed" | tr '\n' ' ')"; done
step "extended attributes"; xattr -l "$app" | cut -c1-120

try() { # name, arguments for the game
  name=$1; shift
  step "start: $name"
  "$app/Contents/MacOS/Rocket Foundry" "$@" > "$out/$name.txt" 2>&1 & pid=$!
  for i in 1 2 3 4 5 6; do sleep 6; kill -0 $pid 2>/dev/null || break; done
  screencapture -x "$out/$name.png" || echo "no picture"
  if kill -0 $pid 2>/dev/null; then echo "still open after 36 s"; ps -o %cpu,rss,comm -p $pid | cut -c1-120; kill -9 $pid; else wait $pid; echo "closed by itself, code $?"; fi
  head -c 2500 "$out/$name.txt"
}
try normal
try opengl --rendering-driver opengl3
step "folders"; ls ~/Library/Application\ Support/Godot/app_userdata/ 2>/dev/null; ls ~/Library/Application\ Support/Godot/app_userdata/*/ 2>/dev/null | head -20; ls -d ~/Library/Containers/*ocket* 2>/dev/null || echo "not sandboxed"
step "a changed copy, not signed again"
copy="$RUNNER_TEMP/changed"; time cp -c -R "$app" "$copy"; echo " " >> "$copy/Contents/Resources/data_RocketFoundry_macos_arm64/RocketFoundry.deps.json"; mv "$copy" "$copy.app"
codesign --verify --deep --strict "$copy.app" 2>&1 | head -3; codesign -dv --verbose=2 "$copy.app" 2>&1 | hide | grep Team
open -n "$copy.app"; sleep 20; pgrep -fl "changed.app" | cut -c1-120 || echo "did not open"; screencapture -x "$out/changed.png"; pkill -9 -f "changed.app"
exit 0
