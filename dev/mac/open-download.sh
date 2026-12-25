#!/bin/bash
# Opens the .dmg the way somebody does who just downloaded it. macOS stops the app the first time, because Apple hasn't
# checked it, and this looks at every step from there. The game isn't installed, so it is also the very first start without it.
# Two things can't be done on GitHub's Macs: typing the password after "Open Anyway" (nobody has it), so the approval is
# written by hand the way macOS writes it; and SIP, which is off there.
# Usage: open-download.sh <Pawns Mod Loader.dmg> <folder for the pictures>
set -u
mkdir -p "$2"; out=$(cd "$2" && pwd); bad=0
here=$(cd "$(dirname "$0")" && pwd); name="Pawns Mod Loader"; app="/Applications/$name.app"; mine="$HOME/Library/Application Support/PawnsModLoader"; log="$HOME/Library/Logs/PawnsModLoader.log"
swiftc -O "$here/press.swift" -o "$RUNNER_TEMP/press" || exit 1
n=0; shot() { n=$((n+1)); screencapture -x "$out/$(printf %02d $n)-$1.png"; }
step() { echo; echo "== $*"; }
check() { if eval "$2"; then echo "ok    $1"; else echo "WRONG $1"; bad=1; fi; }
# A process proves nothing: macOS creates it before the question is answered. Only a window does.
isopen() { "$RUNNER_TEMP/press" "$name" tree 2>/dev/null | grep -q '^ *AXWindow'; }
readies() { local n; n=$(grep -c 'ready$' "$log" 2>/dev/null); echo "${n:-0}"; }
start() { was=$(readies); ( open "$1" > "$RUNNER_TEMP/open.txt" 2>&1; echo "open ended with $?" >> "$RUNNER_TEMP/open.txt" ) & }   # open waits as long as macOS asks
# A window alone could be a message that something went wrong, so the start also has to be in the app's log.
wait_open() {
  for i in $(seq 1 "$1"); do isopen && [ "$(readies)" -gt "${was:-0}" ] && { echo "a window after about $i s"; return 0; }; sleep 1; done
  echo "no window after $1 s"; cat "$RUNNER_TEMP/open.txt"; says "$name"; return 1
}
says() { "$RUNNER_TEMP/press" "$1" tree 2>&1 | grep -E "AXWindow|AXSheet|AXStaticText|AXButton|not running" | head -${2:-14}; }
close() { pkill -x PawnsModLoader; pkill -x open; pkill -x CoreServicesUIAgent; sleep 2; }
decided() { sudo log show --last "$1" --style compact --info --predicate 'process == "syspolicyd" OR process == "amfid" OR eventMessage CONTAINS[c] "translocat"' 2>/dev/null | grep -E 'GK |Prompt shown|rejecti|overrides|PolicyScanError|disallowed' | cut -c1-230 | tail -12; }
where() { ps -axo etime,command | grep '[M]acOS/PawnsModLoader' | cut -c1-190; }

step "this Mac"; sw_vers; csrutil status; spctl --status; spctl --status 2>&1 | grep -q enabled || sudo spctl --global-enable

step "a downloaded file"
dmg="$HOME/Downloads/PawnsModLoader.dmg"; mkdir -p ~/Downloads; cp "$1" "$dmg"; shasum -a 256 "$dmg"
mark="$(printf %x "$(date +%s)");Safari;$(uuidgen)"; xattr -w com.apple.quarantine "0083;$mark" "$dmg"
open "$dmg" & sleep 7; shot dmg
check "the .dmg opens" '[ -d "/Volumes/$name/$name.app" ]'; ls -1 "/Volumes/$name"
dark() { osascript -e "tell application \"System Events\" to tell appearance preferences to set dark mode to $1"; sleep 2; }
dark true; shot dmg-dark; dark false   # are the names under the icons still readable?

step "dragged onto Applications, opened for the first time"
osascript -e "with timeout of 60 seconds" -e "tell application \"Finder\" to duplicate (POSIX file \"/Volumes/$name/$name.app\" as alias) to (POSIX file \"/Applications\" as alias)" -e "end timeout" > /dev/null || cp -R "/Volumes/$name/$name.app" /Applications/
xattr -rw com.apple.quarantine "0181;$mark" "$app"   # what a drag with the mouse leaves
check "the signature is whole" 'codesign --verify --deep --strict "$app"'; spctl -a -vv -t exec "$app" 2>&1 | head -2
start "$app"; sleep 9; shot first-start; says CoreServicesUIAgent
check "macOS stops it" '! isopen'; check "before any of its code runs" '[ ! -e "$log" ]'; decided 20s
"$RUNNER_TEMP/press" CoreServicesUIAgent press Done; sleep 3; cat "$RUNNER_TEMP/open.txt"

step "Open Anyway"
open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Security" & sleep 12; shot settings
"$RUNNER_TEMP/press" "System Settings" tree > "$out/settings.txt" 2>&1; grep -E "Open Anyway|blocked|Pawns" "$out/settings.txt"
check "System Settings offers Open Anyway" 'grep -q "Open Anyway" "$out/settings.txt"'
"$RUNNER_TEMP/press" "System Settings" press "Open Anyway"; sleep 6; shot second-question; says CoreServicesUIAgent
"$RUNNER_TEMP/press" CoreServicesUIAgent press "Open Anyway"; sleep 6; shot password; for a in coreautha SecurityAgent LocalAuthenticationRemoteService; do echo "-- $a"; says "$a"; done
pkill -x "System Settings"; pkill -x coreautha; pkill -x SecurityAgent; close

step "approved"
rm -rf "$app" "$mine"; ditto "/Volumes/$name/$name.app" "$app"; xattr -rw com.apple.quarantine "0181;$mark" "$app"; xattr -w com.apple.quarantine "01c1;$mark" "$app"
start "$app"; check "it opens once it is approved" 'wait_open 40'; sleep 4; shot approved; where; says "$name" 30; decided 60s
nogame() { for i in $(seq 1 30); do "$RUNNER_TEMP/press" "$name" has "Game not found" > /dev/null && return 0; sleep 1; done; return 1; }   # it looks for up to 20 s
check "it says that there is no game" nogame
close; start "$app"; check "and a second time" 'wait_open 40'; sleep 2; shot approved-again; close

step "approved, but opened from Downloads"
low="$HOME/Downloads/$name.app"; ditto "/Volumes/$name/$name.app" "$low"; xattr -rw com.apple.quarantine "00c1;$mark" "$low"
start "$low"; check "it opens from the read-only place macOS moves it to" 'wait_open 40'; shot moved; where
check "and it really ran there" 'where | grep -q /AppTranslocation/'; close
xattr -rw com.apple.quarantine "01c1;$mark" "$low"; start "$low"; check "it opens from Downloads itself" 'wait_open 40'; shot downloads; where; says UserNotificationCenter
check "and it really ran there" 'where | grep -q "/Downloads/$name.app/"'; close; rm -rf "$low"

step "never downloaded"
xattr -dr com.apple.quarantine "$app"; start "$app"; check "it opens" 'wait_open 40'; shot unmarked; close

step "what it left"; ls -la "$mine" 2>&1 | tail -n +2; cat "$log"
ls ~/Library/Logs/DiagnosticReports/ 2>/dev/null | grep -i pawns && { cp ~/Library/Logs/DiagnosticReports/Pawns* "$out/"; bad=1; }
exit $bad
