#!/usr/bin/env bash
# Builds the mod and the test harness, and puts them into the dev copy of the game.
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
export RW_DEV=$DEV
cd "$HERE/.."
"$DOTNET_ROOT/dotnet" build Harness/Harness.csproj -c Release -v q -nologo -clp:NoSummary
for m in SplitScreen Harness; do
  to="$DEV/game/Mods/$m"; mkdir -p "$to/Assemblies"
  cp -r --remove-destination "$m/About" "$to/"
  for d in Defs Languages; do if [ -d "$m/$d" ]; then cp -r --remove-destination "$m/$d" "$to/"; fi; done
done
cp --remove-destination SplitScreen/bin/Release/SplitScreen.dll "$DEV/game/Mods/SplitScreen/Assemblies/"
cp --remove-destination Harness/bin/Release/SplitScreenHarness.dll "$DEV/game/Mods/Harness/Assemblies/"
# Harmony is a mod of its own. For tests without the Workshop one, the same library from NuGet.
h="$DEV/game/Mods/Harmony"
if [ ! -d "$h" ]; then
  mkdir -p "$h/About" "$h/Assemblies"
  lib=$(ls -d "$NUGET_PACKAGES"/lib.harmony/3.*/lib/net10.0 | sort -V | tail -1)
  cp --remove-destination "$lib/0Harmony.dll" "$h/Assemblies/"
  echo '<ModMetaData><name>Harmony</name><author>pardeike</author><packageId>brrainz.harmony</packageId><supportedVersions><li>1.7</li></supportedVersions><description>Development copy.</description></ModMetaData>' > "$h/About/About.xml"
fi
