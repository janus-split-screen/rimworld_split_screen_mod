#!/usr/bin/env bash
# Runs the Janus handler in janus/ in a real Janus session on an invisible screen: no sound, real controllers or real saves.
# The Steam libraries are read-only in it, but for the Steam runtime, which locks its own files at every start.
# Usage: PLAYERS=Ann,Bo [OPTIONS="key=value;..."] [SPARES=1] [STACKED=1] [PLAIN=1] janus-session.sh     PLAIN=1 or after build.sh
# ANSWER=back turns back at the handler's question before the launch. JANUS=folder for another Janus.
# The mod built here replaces the downloaded one, and the harness is added and listens on port 29411. PLAIN=1 leaves both as
# they are handed out.
# Player OWNER is the Steam account's own profile, with "real" saves in the test home. Controllers are pipes with the kernel's events.
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
export JANUS=${JANUS:-$HOME/.local/opt/janus} PLAYERS=${PLAYERS:-Ann,Bo} PYTHONDONTWRITEBYTECODE=1
STEAM=$(readlink -f "$HOME/.local/share/Steam"); LIBRARY=${LIBRARY:-$STEAM}
export COMMAND=$DEV/janus-command PRESSURE_VESSEL_FILESYSTEMS_RW=$DEV; rm -f -- "$COMMAND"
RUN=$(mktemp -d /tmp/rwss-janus.XXXXXX); chmod 700 "$RUN"
trap '[ -n "${PID:-}" ] && kill "$PID" 2>/dev/null; rm -rf -- "$RUN"' EXIT; trap 'exit 143' TERM INT
H=$DEV/janus-home; mkdir -p "$H/.local/share" "$H/.config/janus/games"; ln -sfn "$STEAM" "$H/.local/share/Steam"
G=$H/.config/janus/games/rimworld; rm -rf -- "$G"; cp -r "$HERE/../janus/rimworld" "$G"
if [ -z "${PLAIN:-}" ]; then
  mkdir "$G/payload"; cp -r "$DEV/game/Mods/SplitScreen" "$DEV/game/Mods/Harness" "$G/payload/"
  cat >> "$G/handler.js" <<'EOF'
ours.push("amonkeyboss.splitscreen.harness");
const ready = Game.onMirrorReady, play = Game.play;
Game.onMirrorReady = ctx => { ready(ctx); for (const m of ["SplitScreen", "Harness"]) Janus.copy(Janus.payloadPath(m), ctx.gameDir + "/Mods/" + m); };
Game.play = ctx => { play(ctx); ctx.env.RWSS_PORT = "29411"; };
EOF
fi
# Controllers as the system describes Janus's virtual Xbox pads, with numbers that don't sort like words.
export NODES=""; i=0; numbers=(7 8 10 11)
for _ in ${PLAYERS//,/ } $(seq 1 "${SPARES:-0}"); do
  d=$RUN/sys/event${numbers[$i]}/device; mkdir -p "$d/id" "$d/capabilities"
  echo "Microsoft X-Box 360 pad" > "$d/name"; echo 045e > "$d/id/vendor"; echo 028e > "$d/id/product"; echo > "$d/uniq"; echo > "$d/phys"
  echo 3003f > "$d/capabilities/abs"; echo "7cdb000000000000 0 0 0 0" > "$d/capabilities/key"
  NODES+="/dev/input/event${numbers[$i]} "; i=$((i + 1))
done
export HOME=$H XDG_RUNTIME_DIR=$RUN XDG_CONFIG_HOME=$H/.config XDG_DATA_HOME=$H/.local/share XDG_CACHE_HOME=$H/.cache
unset DISPLAY WAYLAND_DISPLAY DBUS_SESSION_BUS_ADDRESS XAUTHORITY SESSION_MANAGER
export PULSE_SERVER=unix:/nonexistent PIPEWIRE_REMOTE=/nonexistent ALSA_CONFIG_PATH=$DEV/silent-asound.conf
hide=(--tmpfs /dev/input --tmpfs /run/udev --perms 1777 --tmpfs /tmp --perms 1777 --dir /tmp/.X11-unix --bind "$RUN" "$RUN" --bind "$RUN/sys" /sys/class/input)
for d in /dev/uinput /dev/hidraw*; do [ -e "$d" ] && hide+=(--dev-bind /dev/null "$d"); done
for d in "$STEAM" "$LIBRARY"; do hide+=(--ro-bind "$d" "$d"); for r in "$d"/steamapps/common/SteamLinuxRuntime*; do [ -d "$r" ] && hide+=(--bind "$r" "$r"); done; done
ulimit -c 0
bwrap --dev-bind / / --proc /proc --unshare-pid "${hide[@]}" --die-with-parent -- \
  dbus-run-session --config-file="$HERE/dbus-empty.conf" -- kwin_wayland --virtual --xwayland --no-lockscreen --no-global-shortcuts \
  --width 1920 --height 1080 --socket rwss-janus --exit-with-session "python3 $HERE/janus_session.py" &
PID=$!
wait "$PID"
