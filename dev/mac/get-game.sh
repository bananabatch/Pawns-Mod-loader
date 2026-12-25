#!/bin/bash
# Downloads the official Mac game into a folder.
set -eu
mkdir -p "$1"
curl -sSfL -o "$1/game.zip" https://api.rocketfoundry.net/download/macos
ditto -x -k "$1/game.zip" "$1"
rm "$1/game.zip"
