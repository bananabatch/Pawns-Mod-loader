# What test-app.sh does with the open app. "p" presses something by its name, "shot" takes a picture.
check "it found the game by itself" '"$RUNNER_TEMP/press" "Pawns Mod Loader" has "Game not running"'
p press "Switch on"; shot 02-loader-on; sleep 7; shot 03-loader-on-done
check "the loader is on" '"$RUNNER_TEMP/press" "Pawns Mod Loader" has "Loader on"'
check "the player's game is untouched" 'codesign --verify --deep --strict "/Applications/Rocket Foundry.app"'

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

p press "Modding guide"; sleep 2; shot 16-guide
p press "Settings"; shot 17-settings
osascript -e 'tell application "System Events" to tell appearance preferences to set dark mode to true'; sleep 2; shot 18-dark-settings
p press "Mods"; shot 19-dark-mods; p press "Mod Marketplace"; sleep 2; shot 20-dark-market; p press "Home"; shot 21-dark-home
osascript -e 'tell application "System Events" to tell appearance preferences to set dark mode to false'; sleep 1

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
check "nothing of it is left" '[ ! -d "$home" ]'
check "the player's game is still untouched" 'codesign --verify --deep --strict "/Applications/Rocket Foundry.app"'
