#!/usr/bin/env bash
# Builds the mod, puts it with Harmony into janus/rimworld/payload, and packs the Janus handler as dist/rimworld-janus.zip,
# to be unpacked into ~/.config/janus/games/. "payload" as an argument: without building and packing.
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"; cd "$HERE/.."
[ "${1:-}" = payload ] || "$HERE/build.sh"
to=janus/rimworld/payload; rm -rf -- "$to"; mkdir -p "$to/Harmony/About"
cp -r "$DEV/game/Mods/SplitScreen" "$to/SplitScreen"
# Harmony as its maker hands it out, only what this version of the game loads.
h="$DEV/game/Mods/Harmony"; [ -f "$h/LICENSE" ] && [ -d "$h/1.7" ] || { echo "$h must be a copy of the Workshop mod 2009463077"; exit 1; }
cp -rL "$h/1.7" "$h/LICENSE" "$to/Harmony/"; cp -L "$h/About/About.xml" "$h/About/"*.png "$to/Harmony/About/"
[ ! -f "$h/LoadFolders.xml" ] || cp -L "$h/LoadFolders.xml" "$to/Harmony/"
[ "${1:-}" = payload ] && exit
mkdir -p dist; rm -f dist/rimworld-janus.zip
(cd janus && zip -qrX ../dist/rimworld-janus.zip rimworld); sha256sum dist/rimworld-janus.zip
