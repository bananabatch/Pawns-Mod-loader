#!/bin/bash
# Puts the loader into a Linux copy of the game, adds mods, starts the game without a screen and reports what loaded.
# Usage: try-loader.sh <game folder> <folder with .spacemod files> <folder for the results>
set -u
hide=()
game=$(realpath "$1"); mods=$(realpath "$2"); out=$(mkdir -p "$3" && realpath "$3")
here=$(cd "$(dirname "$0")/../.." && pwd)
data="$game/data_RocketFoundry_linuxbsd_x86_64/PawnsModLoader"
run="dotnet $here/src/Pawns.Installer/bin/Release/net9.0/PawnsInstaller.dll"

$run install "$game" "$here/src/Pawns.Loader/bin/Release/net9.0" || exit 1
# The starter project has to build on Linux too.
starter=$(mktemp -d) && cp -r "$here/templates/StarterMod/." "$starter"
dotnet build "$starter" -c Release -v q "-p:GameDir=$game" && cp "$starter"/bin/*.spacemod "$mods/" || exit 1

for mod in "$mods"/*.spacemod; do
  id=$(unzip -p "$mod" mod.json | python3 -c 'import json,sys; print(json.loads(sys.stdin.buffer.read().decode("utf-8-sig"))["id"])')
  name=$(unzip -p "$mod" mod.json | python3 -c 'import json,sys; print(json.loads(sys.stdin.buffer.read().decode("utf-8-sig"))["name"])')
  hide+=("$id" "$name")
  $run install-mod "$mod" > /dev/null && $run approve "$game" "$id" > /dev/null || exit 1
done

cd "$game"
# Without a graphics card the game starts itself again with OpenGL, so the screen has to outlive the first start.
Xvfb :77 -screen 0 1280x720x24 > /dev/null 2>&1 & screen=$!
sleep 1
DISPLAY=:77 timeout 240 ./RocketFoundry.x86_64 --resolution 1280x720 ${GAME_ARGS:-} > "$out/game.txt" 2>&1 &
for i in $(seq 1 100); do
  sleep 2
  grep -q '"gameReady": true' "$data/status.json" 2>/dev/null && break
done
sleep 12; echo menu > "$data/commands/screenshot.cmd"; sleep 8
echo > "$data/commands/open-mod-creator.cmd"; sleep 6
echo > "$data/commands/quit.cmd"; sleep 5
cp "$data/loader.log" "$data/status.json" "$out/" 2>/dev/null
cp "$data"/screenshots/*.png "$out/" 2>/dev/null
# The results are about the loader, not about whose mods were used.
python3 - "$out" "${hide[@]}" <<'P'
import pathlib, re, sys
for f in pathlib.Path(sys.argv[1]).glob("*"):
    if f.suffix in (".log", ".json", ".txt"):
        t = f.read_text(errors="replace")
        for n, word in enumerate(sys.argv[2:]): t = t.replace(word, f"mod{n // 2 + 1}")
        f.write_text(re.sub(r"(\[mod\d+\]) .*", r"\1 (its own message)", t))
P
cat "$out/loader.log"
pkill RocketFoundry 2>/dev/null; kill $screen
$run disable "$game"; $run status "$game"
grep -q '"gameReady": true' "$out/status.json" && ! grep -q '"state": "failed"' "$out/status.json"
