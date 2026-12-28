#!/usr/bin/env bash
# Runs the dev copy in a virtual, invisible KWin session with its own runtime directory, home, D-Bus and saves, no sound,
# and no input devices: neither real controllers nor virtual ones that belong to other projects.
# Usage: run-headless.sh [arguments for the game]      W and H set the size, HIDE the expansions to leave out.
# watch.sh shows it in a window. LOCAL="Perf" plays with other mods of this project than SplitScreen and Harness, see perf.sh.
# MODS="1874644848 1508850027" plays with those from the Workshop, in this order, with saves of their own. They are only read.
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
SAVE=${SAVE:-$DEV/save${MODS:+-mods}}
export RWSS_PORT=${RWSS_PORT:-29410}
RUN=$(mktemp -d /tmp/rwss-run.XXXXXX); chmod 700 "$RUN"
trap '[ -n "${PID:-}" ] && kill "$PID" 2>/dev/null; rm -rf -- "$RUN"' EXIT; trap 'exit 143' TERM INT
export HOME=$DEV/home XDG_RUNTIME_DIR=$RUN XDG_CONFIG_HOME=$DEV/home/.config XDG_DATA_HOME=$DEV/home/.local/share XDG_CACHE_HOME=$DEV/home/.cache
export KWIN_SCREENSHOT_NO_PERMISSION_CHECKS=1 # for view_feed.py, in the invisible KWin only
mkdir -p -m 700 "$VIEW"
mkdir -p "$XDG_CONFIG_HOME" "$XDG_DATA_HOME" "$XDG_CACHE_HOME" "$SAVE/Config"
unset DISPLAY WAYLAND_DISPLAY DBUS_SESSION_BUS_ADDRESS XAUTHORITY SESSION_MANAGER
export PULSE_SERVER=unix:/nonexistent PIPEWIRE_REMOTE=/nonexistent ALSA_CONFIG_PATH=$DEV/silent-asound.conf
printf 'pcm.!default { type null }\nctl.!default { type null }\n' > "$ALSA_CONFIG_PATH"
cat > "$RUN/game.sh" <<EOF
#!/usr/bin/env bash
/usr/bin/python3 -I "$HERE/view_feed.py" "$VIEW" &
cd "$DEV/game" || exit 1
./RimWorld "-savedatafolder=$SAVE" $(printf '%q ' "$@"); echo "game ended with \$?"
EOF
chmod +x "$RUN/game.sh"
# A /tmp of its own, so X display numbers and lock files can't collide with the desktop's.
hide=(--tmpfs /dev/input --tmpfs /run/udev --perms 1777 --tmpfs /tmp --perms 1777 --dir /tmp/.X11-unix --bind "$RUN" "$RUN")
# Links in the menu don't start a browser that nobody sees.
printf '#!/bin/sh\necho "link: $*" >&2\n' > "$RUN/no-browser"; chmod +x "$RUN/no-browser"
for d in /usr/bin/xdg-open; do [ -e "$d" ] && hide+=(--ro-bind "$RUN/no-browser" "$(readlink -f "$d")"); done
for d in /dev/uinput /dev/hidraw*; do [ -e "$d" ] && hide+=(--dev-bind /dev/null "$d"); done
# HIDE="Royalty Biotech" plays without those expansions.
for d in ${HIDE:-}; do [ -d "$DEV/game/Data/$d" ] && hide+=(--tmpfs "$DEV/game/Data/$d"); done
# The Mods folder is put together anew, so nothing is left in the real one.
if [ -n "${MODS:-}${LOCAL:-}" ]; then
  hide+=(--tmpfs "$DEV/game/Mods")
  for d in "$DEV"/game/Mods/*/; do hide+=(--bind "$d" "$d"); done
  python3 -I "$HERE/mods.py" "$WORKSHOP" "$DEV/game" "$SAVE/Config/ModsConfig.xml" "${HIDE:-}" ${MODS:-}
  for m in ${MODS:-}; do hide+=(--ro-bind "$WORKSHOP/$m" "$DEV/game/Mods/$m"); done
fi
ulimit -c 0
# Its own PID namespace, so that stopping bwrap stops everything that was started in it, and nothing else.
bwrap --dev-bind / / --proc /proc --unshare-pid "${hide[@]}" --die-with-parent -- \
  dbus-run-session --config-file="$HERE/dbus-empty.conf" -- kwin_wayland --virtual --xwayland --no-lockscreen --no-global-shortcuts \
  --width "${W:-1920}" --height "${H:-1080}" --socket rwss-test --exit-with-session "$RUN/game.sh" &
PID=$!
wait "$PID"
