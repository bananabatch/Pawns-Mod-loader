#!/bin/bash
# Clicks through the installed Flatpak on a pretend screen and takes a picture after each step.
# Run it as: dbus-run-session xvfb-run -a -s "-screen 0 1280x800x24" dev/linux/test-app.sh <steps file> <folder for the pictures>
# Steps, one on each line: "click X Y", "key KEY", "type TEXT", "wait SECONDS", "shot NAME", "host COMMAND".
set -u
steps=$1; out=$2; mkdir -p "$out"
openbox & sleep 1
flatpak run --env=GSK_RENDERER=cairo io.github.bananabatch.PawnsModLoader ${APP_ARGS:-} > "$out/app.txt" 2>&1 &
sleep 8
xdotool search --name "Pawns Mod Loader" windowsize --sync 1280 800 windowmove 0 0 windowactivate 2>> "$out/app.txt"
sleep 2
while read -r what rest; do
  case $what in
    click) xdotool mousemove $rest click 1; sleep 1.5 ;;
    key) xdotool key $rest; sleep 1 ;;
    type) xdotool type "$rest" ;;
    wait) sleep "$rest" ;;
    shot) import -window root "$out/$rest.png" ;;
    host) echo "\$ $rest"; bash -c "$rest" ;;
  esac
done < "$steps"
pgrep -f lib/pawns-mod-loader > /dev/null && echo "The app is still open, as it should be." || echo "The app is gone!"
flatpak kill io.github.bananabatch.PawnsModLoader
cat "$out/app.txt"
