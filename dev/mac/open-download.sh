#!/bin/bash
# Opens the .dmg the way somebody does who just downloaded it: macOS checks it, says no, and gets told "Open Anyway".
# The game isn't installed here, so this is also the very first start on a Mac without it.
# Usage: open-download.sh <Pawns Mod Loader.dmg> <folder for the pictures>
set -u
mkdir -p "$2"; out=$(cd "$2" && pwd); bad=0
here=$(cd "$(dirname "$0")" && pwd); name="Pawns Mod Loader"; app="/Applications/$name.app"
swiftc -O "$here/press.swift" -o "$RUNNER_TEMP/press" || exit 1
n=0; shot() { n=$((n+1)); screencapture -x "$out/$(printf %02d $n)-$1.png"; }
step() { echo; echo "== $*"; }
check() { if eval "$2"; then echo "ok    $1"; else echo "WRONG $1"; bad=1; fi; }
isopen() { pgrep -x PawnsModLoader > /dev/null; }
says() { for a in CoreServicesUIAgent SecurityAgent UserNotificationCenter "$name"; do echo "-- $a"; "$RUNNER_TEMP/press" "$a" tree 2>&1 | grep -vE "AXMenu|AXImage" | head -${1:-25}; done; }
verdict() { log show --last "$1" --style compact --predicate 'process == "syspolicyd" OR process == "CoreServicesUIAgent" OR (process == "kernel" AND eventMessage CONTAINS "AMFI")' 2>/dev/null | grep -iE "PawnsMod|Pawns Mod|bananabatch|GK |prompt|deny|malware|notariz|AMFI" | cut -c1-260 | tail -40; }

step "this Mac"; sw_vers; spctl --status; csrutil status
sudo spctl --global-enable 2>&1; spctl --status

step "a downloaded file"
dmg="$HOME/Downloads/PawnsModLoader.dmg"; mkdir -p ~/Downloads; cp "$1" "$dmg"; shasum -a 256 "$dmg"
xattr -w com.apple.quarantine "0083;$(printf %x "$(date +%s)");Safari;$(uuidgen)" "$dmg"; xattr -l "$dmg"
open "$dmg"; sleep 6; shot dmg; says 12
check "the .dmg opens" '[ -d "/Volumes/$name" ]'
[ -d "/Volumes/$name" ] || hdiutil attach -quiet "$dmg"

step "drag it onto Applications"
osascript -e "with timeout of 40 seconds" -e "tell application \"Finder\" to duplicate (POSIX file \"/Volumes/$name/$name.app\" as alias) to (POSIX file \"/Applications\" as alias)" -e "end timeout" || { echo "Finder didn't, so cp does"; cp -R "/Volumes/$name/$name.app" /Applications/; }
xattr -l "$app"; echo "files with the mark: $(find "$app" -xattrname com.apple.quarantine | wc -l) of $(find "$app" | wc -l)"
codesign --verify --deep --strict -vv "$app" 2>&1 | tail -2; spctl -a -vv -t exec "$app" 2>&1

step "open it for the first time"
open "$app" 2>&1; sleep 7; shot first-try; says; isopen && echo "it is open" || echo "it is not open"; verdict 30s
for b in Done OK Cancel; do "$RUNNER_TEMP/press" CoreServicesUIAgent press "$b" 2>/dev/null | grep pressed && break; done; sleep 2

step "System Settings, Privacy & Security, Open Anyway"
pass="t$(uuidgen | cut -c1-8)"; sudo dscl . -passwd /Users/"$USER" "$pass" && echo "this throwaway Mac has a new password"
open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Security"; sleep 8; shot settings
"$RUNNER_TEMP/press" "System Settings" tree > "$out/settings.txt" 2>&1; grep -nE "Open Anyway|blocked|Pawns" "$out/settings.txt"
"$RUNNER_TEMP/press" "System Settings" press "Open Anyway"; sleep 4; shot after-open-anyway; says
"$RUNNER_TEMP/press" CoreServicesUIAgent press "Open Anyway"; sleep 4; shot question; says 15
osascript -e "tell application \"System Events\" to keystroke \"$pass\"" -e 'delay 0.5' -e 'tell application "System Events" to key code 36'; sleep 10; shot allowed; says 15
xattr -l "$app"; verdict 60s
isopen && echo "opened after Open Anyway" || echo "NOT open after Open Anyway"

step "a person's yes, written by hand"
if ! isopen; then
  pkill -x CoreServicesUIAgent; pkill -x "System Settings"
  mark=$(xattr -p com.apple.quarantine "$app"); xattr -w com.apple.quarantine "01e3;${mark#*;}" "$app"; xattr -l "$app"
  open "$app" 2>&1; sleep 10; shot by-hand; says; verdict 20s
fi
check "it is open" isopen
pid=$(pgrep -x PawnsModLoader | head -1); ps -o etime,command -p "${pid:-1}" | cut -c1-200
"$RUNNER_TEMP/press" "$name" tree | grep -v AXMenu | head -40
check "its window is there" '"$RUNNER_TEMP/press" "$name" has "Pawns Mod Loader"'

step "a second start"
pkill -x PawnsModLoader; sleep 2; open "$app" 2>&1; sleep 6; shot second-start; check "it opens again" isopen

step "straight from the .dmg"
pkill -x PawnsModLoader; sleep 2; open "/Volumes/$name/$name.app" 2>&1; sleep 7; shot from-dmg; says 15; pgrep -lf PawnsModLoader | cut -c1-200
ls ~/Library/Logs/DiagnosticReports/*.ips /Library/Logs/DiagnosticReports/*.ips 2>/dev/null | grep -i pawns && cp ~/Library/Logs/DiagnosticReports/Pawns*.ips "$out/" 
exit $bad
