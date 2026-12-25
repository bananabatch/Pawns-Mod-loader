#!/bin/bash
# Clicks through the installed Flatpak on a pretend screen and takes a picture after each step.
# Run it as: xvfb-run -a -s "-screen 0 1280x800x24" dbus-run-session dev/linux/test-app.sh <steps file> <folder for the pictures>
# Steps, one on each line: "click X Y", "wheel X Y TIMES" (down), "drag X Y X Y", "key KEY", "type TEXT",
#   "front" (the app's window), "size W H", "wait SECONDS", "shot NAME", "host COMMAND".
set -u
steps=$1; out=$2; mkdir -p "$out"
openbox & sleep 1
flatpak run --env=GSK_RENDERER=gl ${FLATPAK_ARGS:-} io.github.bananabatch.PawnsModLoader ${APP_ARGS:-} > "$out/app.txt" 2>&1 &
sleep 8
size() { xdotool search --name "Pawns Mod Loader" windowsize "$1" "$2" windowmove 0 0 windowactivate 2>> "$out/app.txt"; sleep 2; }
size 1280 800
while read -r what rest; do
  case $what in
    click) xdotool mousemove $rest click 1; sleep 1.5 ;;
    drag)
      set -- $rest; xdotool mousemove "$1" "$2" mousedown 1; sleep 0.3
      for i in 1 2 3 4 5 6 7 8 9 10; do xdotool mousemove $(( $1 + ($3 - $1) * i / 10 )) $(( $2 + ($4 - $2) * i / 10 )); sleep 0.1; done
      sleep 0.5; xdotool mouseup 1; sleep 1.5 ;;
    wheel) set -- $rest; xdotool mousemove "$1" "$2" click --repeat "$3" 5; sleep 1.5 ;;
    front) xdotool search --name "Pawns Mod Loader" windowactivate; sleep 1 ;;
    size) size $rest ;;
    key) xdotool key $rest; sleep 1 ;;
    type) xdotool type "$rest" ;;
    wait) sleep "$rest" ;;
    shot) import -window root "$out/$rest.png" ;;
    host) echo "\$ $rest"; bash -c "$rest" ;;
  esac
done < "$steps"
flatpak ps | grep -q PawnsModLoader && echo "The app is open at the end." || echo "The app is closed at the end."
flatpak kill io.github.bananabatch.PawnsModLoader
cat "$out/app.txt"
