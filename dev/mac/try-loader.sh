#!/bin/bash
# Makes the modded copy of the Mac game, adds mods, starts it and reports what loaded, then takes the loader out again.
# Usage: try-loader.sh <Rocket Foundry.app> <folder with .spacemod files> <folder for the results>
set -u
hide=(); bad=0
app=$1; mods=$2; mkdir -p "$3"; out=$(cd "$3" && pwd)
here=$(cd "$(dirname "$0")/../.." && pwd)
home="$HOME/Library/Application Support/PawnsModLoader"; state="$home/loader"
run() { dotnet "$here/src/Pawns.Installer/bin/Release/net9.0/PawnsInstaller.dll" "$@"; }
check() { if eval "$2"; then echo "ok    $1"; else echo "WRONG $1"; bad=1; fi; }
whole() { codesign --verify --deep --strict "$app" 2>/dev/null; }

echo "== things it must not do"
fake="$RUNNER_TEMP/fake/Rocket Foundry.app"; mkdir -p "$RUNNER_TEMP/fake"; cp -c -R "$app" "$fake"; codesign --force --deep --sign - "$fake" 2>/dev/null
check "a game somebody else signed is refused" '! run install "$fake" "$here/src/Pawns.Loader/bin/Release/net9.0" 2> "$out/refused.txt"'
cat "$out/refused.txt"; check "and leaves nothing behind" '[ -z "$(ls -A "$home/game")" ]'; rm -rf "$RUNNER_TEMP/fake" "$home"
mkdir -p "$RUNNER_TEMP/link" && ln -s "$app" "$RUNNER_TEMP/link/Rocket Foundry.app"
run install "$RUNNER_TEMP/link" "$here/src/Pawns.Loader/bin/Release/net9.0" > /dev/null
check "through a link it makes a real copy" '[ -d "$home/game/Rocket Foundry.app" ] && [ ! -L "$home/game/Rocket Foundry.app" ]'
check "and leaves the game alone" whole
run uninstall "$RUNNER_TEMP/link" > /dev/null

echo "== making the copy"
# As if both came from a browser.
xattr -rw com.apple.quarantine "0081;$(printf %x "$(date +%s)");Safari;" "$app" "$here/src/Pawns.Loader/bin/Release/net9.0"
time run install "$app" "$here/src/Pawns.Loader/bin/Release/net9.0" || exit 1
copy="$home/game/Rocket Foundry.app"; resources="$copy/Contents/Resources"
check "the player's own game is untouched" whole
check "nothing in the copy counts as a download" '! xattr -r "$copy" | grep -q quarantine'
sealed() { codesign --verify --deep --strict "$copy" && codesign -dv "$copy" 2>&1 | grep -q "Signature=adhoc"; }
check "the copy has a signature of its own that fits" sealed
check "the copy is there and has the loader" '[ -f "$resources/data_RocketFoundry_macos_arm64/PawnsModLoader/Pawns.Loader.dll" ]'
run status "$app"

echo "== adding mods"
starter=$(mktemp -d) && cp -r "$here/templates/StarterMod/." "$starter"
dotnet build "$starter" -c Release -v q --nologo "-p:GameDir=$resources" && cp "$starter"/bin/*.spacemod "$mods/" || exit 1
for mod in "$mods"/*.spacemod; do
  read -r id < <(unzip -p "$mod" mod.json | python3 -c 'import json,sys; print(json.loads(sys.stdin.buffer.read().decode("utf-8-sig"))["id"])')
  name=$(unzip -p "$mod" mod.json | python3 -c 'import json,sys; print(json.loads(sys.stdin.buffer.read().decode("utf-8-sig"))["name"])')
  hide+=("$id" "$name")
  run install-mod "$mod" > /dev/null && run approve "$app" "$id" > /dev/null || exit 1
done

begin() { # GitHub's Macs have a pretend graphics card, which only works with OpenGL
  rm -f "$state/status.json"
  open -n "$copy" --args --rendering-driver opengl3 --resolution 1024x700
  for i in $(seq 1 90); do sleep 2; grep -q '"gameReady": true' "$state/status.json" 2>/dev/null && break; done
  echo "ready after about $((i * 2)) s"
}
game() { pgrep -f "PawnsModLoader/game/.*/Contents/MacOS/Rocket Foundry" | head -1; }

echo "== starting it"
begin; sleep 14
check "the game runs from the copy" '[ -n "$(game)" ]'
echo "-- what macOS noted about it:"
log show --last 2m --style compact --info --predicate 'process == "syspolicyd"' 2>/dev/null | grep -iE "rocket|modif|block|evaluat|reject|sealed|notariz" | sed -E 's/\([A-Z0-9]{10}\)|[A-Z0-9]{10}\.com/(id)/g; s/team[^,}]*/team (left out)/Ig' | cut -c1-260 | tail -25
echo menu > "$state/commands/screenshot.cmd"; sleep 6; screencapture -x "$out/desktop.png"
echo > "$state/commands/open-mod-creator.cmd"; sleep 8; screencapture -x "$out/mod-creator.png"
echo > "$state/commands/quit.cmd"; sleep 6
check "the game quits when asked" '[ -z "$(game)" ]'
check "a normal quit isn't taken for a crash" '[ ! -f "$state/starting.json" ]'
check "its signature still fits after it ran" sealed
cp "$state/loader.log" "$state/status.json" "$out/" 2>/dev/null; cp "$state"/screenshots/*.png "$out/" 2>/dev/null

echo "== killing it while it starts, then starting again: safe mode"
open -n "$copy" --args --rendering-driver opengl3; for i in $(seq 1 60); do sleep 0.5; [ -f "$state/starting.json" ] && break; done
pkill -9 -f "PawnsModLoader/game"; sleep 2
begin; check "safe mode after a crash" 'grep -q "\"safeMode\": true" "$state/status.json"'
sleep 10; screencapture -x "$out/safe-mode.png"; cp "$state/loader.log" "$out/safe-mode.log"
echo > "$state/commands/quit.cmd"; sleep 6

echo "== a game update"
run status "$app" | grep Hook
touch "$app/Contents/Resources/Rocket Foundry.pck"
check "an updated game needs a new copy" 'run status "$app" | grep -q "Hook on: *False"'
run install "$app" "$here/src/Pawns.Loader/bin/Release/net9.0" > /dev/null
check "and gets one" 'run status "$app" | grep -q "Hook on: *True"'
check "with one copy, not two" '[ "$(ls "$home/game" | grep -c "\.app$")" = 1 ]'

echo "== taking it out"
run disable "$app"; check "switched off, no copy left" '[ -z "$(ls "$home/game" | grep "\.app$")" ]'
run uninstall "$app"; check "nothing of the loader left" '[ ! -d "$home/game" ] && [ ! -d "$state" ]'
check "the player's own game is still untouched" whole
check "mods are still installed" '[ "$(ls ~/Library/Application\ Support/Godot/app_userdata/*/mods | wc -l)" -ge 1 ]'

# The results are about the loader, not about whose mods were used.
python3 - "$out" "${hide[@]}" <<'P'
import pathlib, re, sys
for f in pathlib.Path(sys.argv[1]).glob("*"):
    if f.suffix in (".log", ".json", ".txt"):
        t = f.read_text(errors="replace")
        for n, word in enumerate(sys.argv[2:]): t = t.replace(word, f"mod{n // 2 + 1}")
        f.write_text(re.sub(r"(\[mod\d+\]) .*", r"\1 (its own message)", t))
P
echo "== loader.log"; cat "$out/loader.log"
echo "== safe-mode.log"; grep -iE "safe|crash|ready" "$out/safe-mode.log"
check "every patch of the loader works" '! grep -qE "Could not patch|not found; this game|failed to start" "$out/loader.log"'
check "statistics and crash reports are held back" '[ "$(grep -c "Privacy: holding back" "$out/loader.log")" = 3 ]'
check "mods were looked for in the right folder" '! grep -q "code mods were looked for in" "$out/loader.log"'
check "every mod loaded" 'grep -q "\"state\": \"loaded\"" "$out/status.json" && ! grep -q "\"state\": \"failed\"" "$out/status.json"'
exit $bad
