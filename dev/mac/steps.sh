# What test-app.sh does with the open app. "p" presses something by its name, "shot" takes a picture.
check "it found the game by itself" '"$RUNNER_TEMP/press" "Pawns Mod Loader" has "Game not running"'
p press "Switch on"; shot 02-loader-on; sleep 7; shot 03-loader-on-done
check "the loader is on" '"$RUNNER_TEMP/press" "Pawns Mod Loader" has "Loader on"'
check "the player's game is untouched" 'codesign --verify --deep --strict "/Applications/Rocket Foundry.app"'
copy="$home/game/Rocket Foundry.app"; sealed() { codesign --verify --deep --strict "$copy" && codesign -dv "$copy" 2>&1 | grep -q "Signature=adhoc"; }
check "nothing in the copy counts as a download" '! xattr -r -s "$copy" | grep -q quarantine'
check "the copy has a signature of its own that fits" sealed; codesign -dvv "$copy" 2>&1 | grep -E "CodeDirectory|Signature|Sealed"

p press "Mod Marketplace"; sleep 5; shot 04-market
first=$(curl -sSf https://raw.githubusercontent.com/bananabatch/pawns-marketplace/main/mods.json | python3 -c 'import json,sys; print([m["name"] for m in json.load(sys.stdin)["mods"] if m["kind"]=="code"][-1])')
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "Install $first" > /dev/null & sleep 9; shot 05-may-its-code-run
p press "Allow code" > /dev/null; sleep 2; shot 06-installed

p press "Mods"; shot 07-mods
p press "Run code from $first" > /dev/null; shot 08-mod-off; p press "Run code from $first" > /dev/null
p press "Game mods (0)"; shot 09-only-game-mods; p press "All (1)"
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "More options for $first" > /dev/null & sleep 3; shot 10-mod-menu
osascript -e 'tell application "System Events" to key code 53'; sleep 1

p press "Launch game"; sleep 25; shot 11-game
check "the game runs from the copy" running
check "the code mod runs in it" 'grep -q "1 code mod(s) loaded" "$home/loader/loader.log"'
open -a "Pawns Mod Loader"; sleep 3; shot 12-game-running
check "the app sees the game" '"$RUNNER_TEMP/press" "Pawns Mod Loader" has "Game running"'
p press "Mod creator"; sleep 6; shot 13-mod-creator; open -a "Pawns Mod Loader"; sleep 2
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "Kill game" > /dev/null & sleep 2; shot 14-kill-question
p press "Kill game"; sleep 6; check "the game is closed" '! running'; shot 15-after-kill
check "the signature still fits after playing" sealed

# A normal Mac looks at this copy even without the mark of a download. GitHub's Macs only do with it, so this is a stand-in.
judge() { # app: what macOS says about it when it was downloaded
  xattr -rw com.apple.quarantine "0181;$(printf %x "$(date +%s)");Safari;" "$1"; open -n "$1" > /dev/null 2>&1 &
  for i in $(seq 1 90); do   # first it only shows that it is looking
    sleep 1; text=$("$RUNNER_TEMP/press" CoreServicesUIAgent tree | grep -E 'AXStaticText "'); [ -n "$text" ] && ! echo "$text" | grep -q Verifying && { echo "$text"; break; }
  done; screencapture -x "$out/$2.png"
  for b in Done Cancel OK; do "$RUNNER_TEMP/press" CoreServicesUIAgent press "$b" | grep -q pressed && break; done > /dev/null; sleep 2; pkill -f "$1/Contents/MacOS"; pkill -x CoreServicesUIAgent; sleep 2
}
mkdir -p "$RUNNER_TEMP/judge"; new="$RUNNER_TEMP/judge/Rocket Foundry.app"; broken="$RUNNER_TEMP/judge/Broken.app"
cp -c -R "$copy" "$new"; cp -c -R "$copy" "$broken"; echo " " >> "$broken/Contents/Resources/data_RocketFoundry_macos_arm64/RocketFoundry.deps.json"
said=$(judge "$broken" 15a-broken); echo "$said"; check "macOS calls a copy damaged when its signature doesn't fit" 'echo "$said" | grep -q "damaged"'
said=$(judge "$new" 15b-signed); echo "$said"; check "but not the copy as the app makes it" 'echo "$said" | grep -q "Rocket Foundry" && ! echo "$said" | grep -q "damaged"'
rm -rf "$RUNNER_TEMP/judge"

p press "Modding guide"; sleep 2; shot 16-guide
p press "Settings"; shot 17-settings
osascript -e 'tell application "System Events" to tell appearance preferences to set dark mode to true'; sleep 2; shot 18-dark-settings
p press "Mods"; shot 19-dark-mods; p press "Mod Marketplace"; sleep 2; shot 20-dark-market; p press "Home"; shot 21-dark-home
osascript -e 'tell application "System Events" to tell appearance preferences to set dark mode to false'; sleep 1

# a copy from the first test version, which macOS calls damaged
cp "$home/game/copy.json" copy.json; python3 -c 'import json,sys; p=sys.argv[1]; j=json.load(open(p)); del j["signed"]; json.dump(j,open(p,"w"))' "$home/game/copy.json"; sleep 5
check "a copy without its own signature has to be made again" '"$RUNNER_TEMP/press" "Pawns Mod Loader" has "Loader needs a new copy"'; cp copy.json "$home/game/copy.json"; sleep 4

# the game's updater takes the app away for a moment, and then it is a new one
mv "/Applications/Rocket Foundry.app" /Applications/away; sleep 6; mv /Applications/away "/Applications/Rocket Foundry.app"; sleep 4
check "calm while the game is being replaced" '! "$RUNNER_TEMP/press" "Pawns Mod Loader" has "Something went wrong"'
touch "/Applications/Rocket Foundry.app/Contents/Resources/Rocket Foundry.pck"; sleep 5
check "it notices the update" '"$RUNNER_TEMP/press" "Pawns Mod Loader" has "Loader needs a new copy"'
p press "Settings"; shot 21a-game-updated; check "switching off is still possible" '"$RUNNER_TEMP/press" "Pawns Mod Loader" has "Switch off"'
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "Launch game" > /dev/null & sleep 2; shot 21b-making-the-copy; sleep 30
check "launching makes the copy again and starts it" 'running && "$RUNNER_TEMP/press" "Pawns Mod Loader" has "Loader on"'
pkill -9 -f "PawnsModLoader/game"; sleep 4; open -a "Pawns Mod Loader"; sleep 1

# files it saves, its menus and its colours
key() { osascript -e "tell application \"System Events\" to key code $1"; sleep 2; }
p press "Modding guide"
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "Save guide" > /dev/null & sleep 3; shot 21c-save-guide; key 36
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "Save starter project" > /dev/null & sleep 3; key 36
check "the guide was saved" 'find ~/Documents ~/Desktop ~/Downloads ~ -maxdepth 1 -name "*modding guide*.md" | grep -q .'
starter=$(find ~/Documents ~/Desktop ~/Downloads ~ -maxdepth 1 -name "MyMod starter*.zip" | head -1)
check "the starter project was saved" '[ -n "$starter" ]'
check "and points at the copy" 'unzip -p "$starter" "*/GameDir.props" | grep -q "PawnsModLoader/game/Rocket Foundry.app/Contents/Resources"'
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "Add a mod…" > /dev/null & sleep 3; shot 21d-add-a-mod; key 53
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "About Pawns Mod Loader" > /dev/null; sleep 2; shot 21e-about; osascript -e 'tell application "System Events" to keystroke "w" using command down'; sleep 1
p press "Settings"; "$RUNNER_TEMP/press" "Pawns Mod Loader" press "Colours" > /dev/null & sleep 2; p press "Dark"; shot 21f-chose-dark
check "the colours are kept" 'grep -q "\"theme\": \"dark\"" "$home/manager.json"'
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "Colours" > /dev/null & sleep 2; p press "Same as macOS"

# opening a mod file, as a double click does
mkdir -p opened && printf '{"id":"test.opened","name":"The opened mod","author":"Test","version":"1.0.0"}' > opened/mod.json && (cd opened && zip -q ../opened.spacemod mod.json)
open -a "Pawns Mod Loader" opened.spacemod; sleep 4; p press "Mods"; shot 22-opened-a-file
check "a .spacemod file can be opened with it" '[ -d "$data/mods/test.opened" ]'

p press "Settings"; p press "Switch off"; sleep 3; shot 23-loader-off
check "switched off: no copy left" '[ -z "$(ls "$home/game" | grep "\.app$")" ]'
p press "Launch game"; sleep 20; check "Launch game starts the player's own game now" 'pgrep -f "^/Applications/Rocket Foundry.app" > /dev/null'
pkill -9 -f "^/Applications/Rocket Foundry.app"; sleep 4; open -a "Pawns Mod Loader"
osascript -e 'tell application "System Events" to tell process "PawnsModLoader" to set size of window 1 to {760, 480}'; sleep 2
for page in Home Mods "Mod Marketplace" "Modding guide" Settings; do p press "$page"; shot "24-small-$(echo $page | tr -d ' ')"; done
"$RUNNER_TEMP/press" "Pawns Mod Loader" press "Uninstall completely" > /dev/null & sleep 2; shot 25-uninstall-question
p press "Uninstall"; sleep 2; shot 26-uninstalled
p press "OK"; sleep 3
check "it closed itself after uninstalling" '! pgrep -x PawnsModLoader > /dev/null'
check "nothing of it is left" '[ ! -d "$home" ] && [ ! -e ~/Library/Logs/PawnsModLoader.log ]'
check "the player's game is still untouched" 'codesign --verify --deep --strict "/Applications/Rocket Foundry.app"'

# started by opening a mod: the app has to find the game before it asks about the mod
sed 's/test\.opened/test.cold/' opened/mod.json > opened/cold.json && mkdir -p cold && mv opened/cold.json cold/mod.json && (cd cold && zip -q ../cold.spacemod mod.json)
open -a "Pawns Mod Loader" cold.spacemod; sleep 14; shot 27-started-with-a-mod
check "a mod can start the app and is added" '[ -d "$data/mods/test.cold" ] && grep -q "/Applications/Rocket Foundry.app" "$home/manager.json"'

# the game is moved while the app is open, to a place that only the Mac's own search knows
mkdir -p ~/Stuff && mv "/Applications/Rocket Foundry.app" ~/Stuff/ && mdimport ~/Stuff/*.app; sleep 8
if mdfind "kMDItemFSName == 'Rocket Foundry*.app'" | grep -q /Stuff/; then
  for i in $(seq 1 30); do grep -q "/Stuff/" "$home/manager.json" && break; sleep 5; done; sleep 2; shot 28-game-moved
  check "a game that was moved is found again" 'grep -q "/Stuff/Rocket Foundry.app" "$home/manager.json"'
  check "without an error message" '! "$RUNNER_TEMP/press" "Pawns Mod Loader" has "Something went wrong"'
  pkill -x PawnsModLoader; sleep 2; rm -rf "$home"; open -a "Pawns Mod Loader"; sleep 12; shot 29-game-elsewhere
  check "it finds the game with the Mac's search" 'grep -q "/Stuff/Rocket Foundry.app" "$home/manager.json"'
else echo "      (this Mac's search is off, so finding the game with it wasn't tried)"; fi
pkill -x PawnsModLoader
