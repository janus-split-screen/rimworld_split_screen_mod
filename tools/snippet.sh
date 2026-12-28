#!/usr/bin/env bash
# Compiles a C# snippet (a file with a static Run()) against the game and the mod, and runs it in the running test game.
# Usage: snippet.sh file.cs [timeout in seconds]
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
mkdir -p "$DEV/snip"; OUT=$(mktemp -d "$DEV/snip/XXXXXX"); trap 'rm -rf -- "$OUT"' EXIT
REF=$(ls -d "$DOTNET_ROOT"/packs/Microsoft.NETCore.App.Ref/*/ref/net10.0 | tail -1)
args=(-nologo -target:library -unsafe -langversion:latest -nostdlib -noconfig -nowarn:CS0436,CS1701,CS1702,CS0162,CS0168,CS0219 "-out:$OUT/s$RANDOM$RANDOM.dll")
for f in "$REF"/*.dll "$DEV"/game/Waylith.*.dll "$DEV"/game/Brutal*.dll "$DEV"/game/Mods/{SplitScreen,Harness,Harmony,Harmony/1.7}/Assemblies/*.dll; do if [ -e "$f" ]; then args+=("-r:$f"); fi; done
for f in $(find "$HERE/../Harness/obj" -path '*ublicize*' -name '*.dll'); do args+=("-r:$f"); done
"$DOTNET_ROOT/dotnet" "$(ls -d "$DOTNET_ROOT"/sdk/*/Roslyn/bincore/csc.dll | tail -1)" "${args[@]}" "$1"
python3 -I "$HERE/send.py" "$(ls "$OUT"/*.dll)" "${2:-60}" "${RWSS_PORT:-29410}"
