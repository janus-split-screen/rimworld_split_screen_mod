#!/usr/bin/env bash
# The two files of a GitHub release: the mod, and Remote Play, which is not part of the mod or its Workshop item.
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"; cd "$HERE/.."
"$HERE/build.sh"
tmp=$(mktemp -d); trap 'rm -rf -- "$tmp"' EXIT
mkdir -p dist "$tmp/remote-play"
cp -r "$DEV/game/Mods/SplitScreen" "$tmp/SplitScreen"
cp remote-play/README.md remote-play/remote-play.sh remote-play/remote-play.ps1 remote-play/remote-play.cmd remote-play/remote-play.command "$tmp/remote-play/"
mod=$PWD/dist/rimworld-split-screen.zip; remote=$PWD/dist/rimworld-split-screen-remote-play.zip
rm -f "$mod" "$remote"
(cd "$tmp" && zip -qrX "$mod" SplitScreen && zip -qrX "$remote" remote-play)
sha256sum "$mod" "$remote"
