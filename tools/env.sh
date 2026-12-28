# Shared by the other scripts.
# Your own paths go in tools/local.env, which git ignores: RW_DEV, RW_WORKSHOP, LIBRARY.
[ ! -f "$(dirname "${BASH_SOURCE[0]}")/local.env" ] || . "$(dirname "${BASH_SOURCE[0]}")/local.env"
DEV=${RW_DEV:-$HOME/rw_dev}
WORKSHOP=${RW_WORKSHOP:-$HOME/.local/share/Steam/steamapps/workshop/content/294100}
VIEW=${RW_VIEW:-/dev/shm/rwss-view-$(id -u)} # pictures for watch.sh, in memory
export NUGET_PACKAGES=${NUGET_PACKAGES:-$DEV/nuget}
export DOTNET_ROOT=${DOTNET_ROOT:-$DEV/dotnet} DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
# No Steam in the dev copy: it must not touch the real profile, achievements or cloud saves.
unset SteamAppId SteamGameId SteamAppUser SteamClientLaunch
