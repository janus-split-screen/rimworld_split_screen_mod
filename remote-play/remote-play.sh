#!/usr/bin/env bash
# RimWorld over Steam Remote Play Together, for Linux and macOS. See README.md.
# RimWorld doesn't have Remote Play Together, so it is started through the launch options of a game of yours that does.
#
#   remote-play.sh              set up if needed, and start
#   remote-play.sh --undo       put the other game's launch options back and remove what this made
#   remote-play.sh --list       only show which of your games can be used
#
# Works with the bash 3.2 of macOS.
set -eu

case "$(uname -s)" in
  Darwin) OS=mac;   HOME_DIR="$HOME/Library/Application Support/rimworld-remote-play" ;;
  *)      OS=linux; HOME_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/rimworld-remote-play" ;;
esac
SELF="$HOME_DIR/remote-play.sh"      # the copy that Steam's launch options call, so this download can be deleted
NEXT="$HOME_DIR/start-rimworld"      # while this exists, the next start of the other game is RimWorld
RIMWORLD=294100
RETRO=1306180   # Retrocycles
MARK=.rimworld-remote-play

die() { echo "Error: $*" >&2; exit 1; }

# For when there is no terminal to read: a window with the text.
popup() {
  if [ $OS = mac ]; then
    osascript -e 'on run a' -e 'display dialog (item 1 of a) with title "RimWorld Remote Play" buttons {"OK"}' -e 'end run' "$1"
  elif command -v kdialog >/dev/null 2>&1; then kdialog --title "RimWorld Remote Play" --msgbox "$1"
  elif command -v zenity >/dev/null 2>&1; then zenity --info --no-wrap --title "RimWorld Remote Play" --text "$1"
  elif command -v xmessage >/dev/null 2>&1; then xmessage "$1"
  elif command -v notify-send >/dev/null 2>&1; then notify-send "RimWorld Remote Play" "$1"
  fi >/dev/null 2>&1 || true
}

# Started from a file manager there is no terminal: nothing would be seen and nothing could be asked. Open one, which
# stays until Enter is pressed.
open_terminal() { # open_terminal ARGUMENTS
  local term tmp started run
  tmp=$(mktemp -d "${TMPDIR:-/tmp}/rimworld-remote-play.XXXXXX") || return 1
  started="$tmp/started"
  run=(bash -c ': 2>/dev/null > "$0"; RWRP_IN_TERMINAL=1 bash "$@"; echo; read -r -p "Press Enter to close this window." _; exit 0' "$started" "$SCRIPT" "$@")
  for term in "${TERMINAL:-}" xdg-terminal-exec konsole gnome-terminal ptyxis kgx xfce4-terminal mate-terminal lxterminal tilix kitty alacritty foot wezterm x-terminal-emulator xterm; do
    [ -n "$term" ] && command -v "$term" >/dev/null 2>&1 || continue
    case ${term##*/} in
      xdg-terminal-exec|kitty|foot) "$term" "${run[@]}" ;;
      gnome-terminal|ptyxis) "$term" -- "${run[@]}" ;;
      xfce4-terminal|mate-terminal) "$term" -x "${run[@]}" ;;
      wezterm) "$term" start -- "${run[@]}" ;;
      lxterminal) "$term" -e "$(printf '%q ' "${run[@]}")" ;;
      *) "$term" -e "${run[@]}" ;;
    esac && return 0
    # Whatever it says on closing: once the script has run in it, no other terminal is opened.
    [ ! -e "$started" ] || return 0
  done
  return 1
}

# ------------------------------------------------------------------ Steam's files

find_steam() {
  local d
  for d in "${RWRP_STEAM:-}" "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/Library/Application Support/Steam" \
           "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam"; do
    if [ -n "$d" ] && [ -d "$d/steamapps" ]; then STEAM=$d; return; fi
  done
  die "Steam wasn't found. Set RWRP_STEAM to its folder."
}

libraries() {
  { echo "$STEAM"
    sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$STEAM/steamapps/libraryfolders.vdf" 2>/dev/null
  } | while read -r l; do [ -d "$l/steamapps" ] && (cd "$l" && pwd -P); done | sort -u
}

acf() { sed -n "s/^[[:space:]]*\"$2\"[[:space:]]*\"\(.*\)\"[[:space:]]*\$/\1/p" "$1" | head -n 1; }

find_rimworld() {
  local l
  while read -r l; do
    if [ -f "$l/steamapps/appmanifest_$RIMWORLD.acf" ]; then
      LIB=$l; GAME="$l/steamapps/common/$(acf "$l/steamapps/appmanifest_$RIMWORLD.acf" installdir)"
      [ -d "$GAME" ] && return
    fi
  done <<EOF
$(libraries)
EOF
  die "RimWorld isn't installed through Steam."
}

# Installed games, one "appid<tab>name" a line.
installed() {
  libraries | while read -r l; do
    for f in "$l"/steamapps/appmanifest_*.acf; do
      [ -f "$f" ] && printf '%s\t%s\n' "$(acf "$f" appid)" "$(acf "$f" name)"
    done
  done | grep -v -E "	(Proton|Steam Linux Runtime|Steamworks Common)" | grep -v "^$RIMWORLD	" | sort -u
}

# Installed to the end, not only on its way.
is_installed() {
  local l
  while read -r l; do
    [ -f "$l/steamapps/appmanifest_$1.acf" ] && [ "$(acf "$l/steamapps/appmanifest_$1.acf" StateFlags)" = 4 ] && return 0
  done <<EOF
$(libraries)
EOF
  return 1
}

# Which of them have Remote Play Together (category 44), asked of the Steam store.
supported() {
  local id name json
  installed | while IFS='	' read -r id name; do
    json=$(curl -fsS --max-time 15 "https://store.steampowered.com/api/appdetails?appids=$id&filters=categories" 2>/dev/null) || {
      echo "  (the store didn't answer for $name)" >&2; continue; }
    case "$json" in *'"id":44,'*) printf '%s\t%s\n' "$id" "$name" ;; esac
  done
}

# The config of the account that was signed in last.
find_config() {
  local id64
  id64=$(awk -F'"' '/^[[:space:]]*"7656[0-9]+"[[:space:]]*$/ { id = $2 } tolower($2) == "mostrecent" && $4 == "1" { print id; exit }' \
    "$STEAM/config/loginusers.vdf" 2>/dev/null || true)
  if [ -n "$id64" ] && [ -f "$STEAM/userdata/$((id64 - 76561197960265728))/config/localconfig.vdf" ]; then
    CONFIG="$STEAM/userdata/$((id64 - 76561197960265728))/config/localconfig.vdf"
  else
    CONFIG=$(ls -t "$STEAM"/userdata/*/config/localconfig.vdf 2>/dev/null | head -n 1)
  fi
  [ -f "${CONFIG:-}" ] || die "Steam's localconfig.vdf wasn't found. Sign in to Steam once."
}

# vdf get|set FILE APPID [VALUE]: the launch options of a game. They are escaped as in the file.
vdf() {
  MODE=$1 APP=$3 VALUE=${4:-} awk '
    BEGIN { mode = ENVIRON["MODE"]; app = ENVIRON["APP"]; value = ENVIRON["VALUE"]; depth = 0
            apps = "/userlocalconfigstore/software/valve/steam/apps"; want = apps "/" app }
    function path(   i, p) { p = ""; for (i = 1; i <= depth; i++) p = p "/" name[i]; return p }
    function indent(n,   i, s) { s = ""; for (i = 0; i < n; i++) s = s "\t"; return s }
    function line(n) { return indent(n) "\"LaunchOptions\"\t\t\"" value "\"" }
    {
      cr = sub(/\r$/, "")
      text = $0; sub(/^[ \t]+/, "", text); sub(/[ \t]+$/, "", text)
      if (text == "{") { name[++depth] = tolower(key); if (path() == want) seen = 1 }
      else if (text == "}") {
        if (mode == "set" && !done && path() == want) { print line(depth); done = 1 }
        if (mode == "set" && !done && !seen && path() == apps) {
          print indent(depth) "\"" app "\""; print indent(depth) "{"; print line(depth + 1); print indent(depth) "}"; done = 1 }
        depth--
      } else if (text ~ /^"[^"]*"$/) key = substr(text, 2, length(text) - 2)
      else if (path() == want && tolower(text) ~ /^"launchoptions"[ \t]/) {
        v = text; sub(/^"[^"]*"[ \t]+"/, "", v); sub(/"$/, "", v)
        if (mode == "get") { print v; exit }
        if (mode == "set") { print line(depth); done = 1; next }
      }
      if (mode == "set") print
    }
    END { if (mode == "set" && !done) exit 3 }
  ' "$2"
}

escape() { local s=${1//\\/\\\\}; printf '%s' "${s//\"/\\\"}"; }
unescape() { local s=${1//\\\"/\"}; printf '%s' "${s//\\\\/\\}"; }

# A game's Steam Input setting (Properties > Controller): 0 is off, 2 is on, 1 or nothing is Steam's default.
steam_input() { # steam_input APPID
  APP=$1 awk -F'"' '
    BEGIN { want = "/userlocalconfigstore/apps/" ENVIRON["APP"]; depth = 0 }
    function path(   i, p) { p = ""; for (i = 1; i <= depth; i++) p = p "/" name[i]; return p }
    { sub(/\r$/, "") }
    /^[ \t]*\{[ \t]*$/ { name[++depth] = tolower(key); next }
    /^[ \t]*\}[ \t]*$/ { depth--; next }
    /^[ \t]*"[^"]*"[ \t]*$/ { key = $2; next }
    tolower($2) == "usesteamcontrollerconfig" && path() == want { print $4; exit }
  ' "$CONFIG"
}

# ------------------------------------------------------------------ Steam itself

steam_running() { if [ $OS = mac ]; then pgrep -x steam_osx >/dev/null; else pgrep -u "$(id -u)" -x steam >/dev/null; fi; }

flatpak_steam() { case "$STEAM" in *com.valvesoftware.Steam*) return 0 ;; *) return 1 ;; esac; }

steam_open() { # steam_open [url or option]
  if [ $OS = mac ]; then open -a Steam ${1:+"$1"}
  # In a session of its own, so that closing the terminal leaves Steam running.
  elif flatpak_steam; then ($(command -v setsid || true) nohup flatpak run com.valvesoftware.Steam ${1:+"$1"} >/dev/null 2>&1 &)
  else ($(command -v setsid || true) nohup steam ${1:+"$1"} >/dev/null 2>&1 &); fi
}

close_steam() {
  steam_running || return 0
  echo "Steam has to be closed to change its settings. It is opened again right after."
  printf 'Save any game you have running. Close Steam now? [y/N] '; read -r a
  case "$a" in y|Y|yes) ;; *) die "nothing was changed." ;; esac
  if [ $OS = mac ]; then osascript -e 'quit app "Steam"'; else steam_open -shutdown; fi
  local i=0
  echo "Waiting for Steam to close..."
  while steam_running; do
    sleep 1; i=$((i + 1))
    # On Linux a process of Steam's can stay after this, and start Steam again. It is asked to quit as well.
    if [ $OS = linux ] && [ $i -ge 20 ] && [ $((i % 10)) = 0 ]; then pkill -TERM -u "$(id -u)" -x steam || true; fi
    [ $i -lt 90 ] || die "Steam didn't close. Choose Steam > Exit in its menu, then run this again."
  done
  sleep 2
  REOPEN=1
}

write_options() { # write_options APPID ESCAPED_VALUE
  cp "$CONFIG" "$CONFIG.before-remote-play"
  vdf set "$CONFIG" "$1" "$2" > "$CONFIG.new" || { rm -f "$CONFIG.new"; die "couldn't change $CONFIG."; }
  cat "$CONFIG.new" > "$CONFIG"; rm -f "$CONFIG.new"
}

# ------------------------------------------------------------------ RimWorld's controller layout

# With Steam Input on, a controller does what its layout for the game says, and the one RimWorld comes with is for a
# keyboard and mouse. The mod needs a gamepad. So "Gamepad" is chosen for RimWorld, for each kind of controller that has
# nothing chosen yet. Steam reads these files when it starts, so they are only written while it is closed.
TYPES="xbox360 xboxone ps3 ps4 ps5 switch_pro generic"

layout_dir() { local account=${CONFIG%/config/localconfig.vdf}; echo "$STEAM/steamapps/common/Steam Controller Configs/${account##*/}/config"; }

has_choice() { [ -f "$1" ] && grep -q "^[[:space:]]*\"$RIMWORLD\"" "$1"; }

missing_layouts() {
  local t
  for t in $TYPES; do has_choice "$(layout_dir)/configset_controller_$t.vdf" || return 0; done
  return 1
}

add_layouts() {
  local t f dir
  dir=$(layout_dir); mkdir -p "$dir"
  for t in $TYPES; do
    f="$dir/configset_controller_$t.vdf"
    has_choice "$f" && continue
    [ -f "$f" ] || printf '"controller_config"\n{\n}\n' > "$f"
    # Before the brace that closes the file.
    BLOCK="$(printf '\t"%s"\n\t{\n\t\t"template"\t\t"controller_%s_gamepad_joystick.vdf"\n\t}' $RIMWORLD "$t")" awk '
      { line[NR] = $0; if ($0 ~ /^}/) last = NR }
      END { if (!last) exit 3; for (i = 1; i <= NR; i++) { if (i == last) print ENVIRON["BLOCK"]; print line[i] } }
    ' "$f" > "$f.new" && cat "$f.new" > "$f" && echo "$t" >> "$HOME_DIR/layouts"
    rm -f "$f.new"
  done
}

# Takes out what add_layouts put in, unless the player has chosen something else since.
remove_layouts() {
  local t f
  [ -f "$HOME_DIR/layouts" ] || return 0
  while read -r t; do
    f="$(layout_dir)/configset_controller_$t.vdf"
    [ -f "$f" ] || continue
    APP=$RIMWORLD OURS="controller_${t}_gamepad_joystick.vdf" awk '
      held == "" && $1 == "\"" ENVIRON["APP"] "\"" { held = $0; n = 1; next }
      held != "" {
        held = held "\n" $0; n++
        if ($1 == "}" || $1 == "}\r") {
          if (!(n == 4 && index(held, "\"template\"") && index(held, "\"" ENVIRON["OURS"] "\""))) print held
          held = "" }
        next }
      { print }
      END { if (held != "") print held }
    ' "$f" > "$f.new" && cat "$f.new" > "$f"
    rm -f "$f.new"
  done < "$HOME_DIR/layouts"
}

# ------------------------------------------------------------------ the controllers

# Steam takes the controller layout of the game it thinks is running. The other game's may turn a controller into a
# keyboard, as Retrocycles' does, and then no button reaches the mod. So while RimWorld runs, Steam is told to treat
# the controllers as it does for RimWorld itself.
steam_url() { # steam_url URL: to the Steam that is running
  if [ $OS = linux ] && command -v steam >/dev/null 2>&1; then env -u LD_PRELOAD steam "$1" >/dev/null 2>&1 &
  else steam_open "$1"; fi
}

FORCED=
use_rimworld_controls() {
  local other
  other=$(sed -n 1p "$HOME_DIR/chosen" 2>/dev/null || true)
  find_config
  # With Steam Input off for the other game, nothing is in the way.
  [ -n "$other" ] && [ "$(steam_input "$other")" != 0 ] || return 0
  # Steam also named the controllers to leave alone, going by the other game. Without Steam Input for RimWorld, none are.
  [ "$(steam_input $RIMWORLD)" != 0 ] || unset SDL_GAMECONTROLLER_IGNORE_DEVICES SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT
  FORCED=1
  steam_url "steam://forceinputappid/$RIMWORLD"
}

# Back to normal. Steam only lets go after it was first given the desktop's layout (413080).
release_controls() {
  [ -n "$FORCED" ] || return 0
  FORCED=
  steam_url steam://forceinputappid/413080
  sleep 1
  steam_url steam://forceinputappid/0
}

# ------------------------------------------------------------------ the copy of RimWorld with the mods

# Steam only hands Workshop mods to the game it started. So RimWorld is run from a copy that has them in its Mods folder.
# Files are hard links and take no space; folders of data and mods are links.
mirror() { # mirror FROM TO
  local f n
  mkdir -p "$2"
  for f in "$1"/* "$1"/.[!.]*; do
    [ -e "$f" ] || continue
    n=${f##*/}
    case "$n" in
      Mods) mkdir -p "$2/Mods" ;;
      Data) ln -s "$f" "$2/$n" ;;
      *) if [ -L "$f" ]; then cp -P "$f" "$2/$n"; elif [ -d "$f" ]; then mirror "$f" "$2/$n"; else ln "$f" "$2/$n" 2>/dev/null || cp -p "$f" "$2/$n"; fi ;;
    esac
  done
}

build_copy() {
  COPY="$LIB/steamapps/common/RimWorld-RemotePlay"
  if [ -e "$COPY" ]; then
    [ -f "$COPY/$MARK" ] || die "$COPY exists and wasn't made by this. Move it away."
    rm -rf -- "$COPY"   # removes the links, not what they point to
  fi
  mkdir -p "$COPY"; : > "$COPY/$MARK"
  mirror "$GAME" "$COPY"
  local mods m
  mods=$(find "$COPY" -maxdepth 4 -type d -name Mods | head -n 1)
  [ -n "$mods" ] || die "RimWorld's Mods folder wasn't found."
  for m in "$GAME${mods#"$COPY"}"/*/ "$LIB/steamapps/workshop/content/$RIMWORLD"/*/; do
    [ -d "$m" ] || continue
    m=${m%/}; [ -e "$mods/${m##*/}" ] || ln -s "$m" "$mods/${m##*/}"
  done
}

run_rimworld() {
  find_steam; find_rimworld; build_copy
  local exe config
  if [ $OS = mac ]; then
    exe=$(find "$COPY" -path '*.app/Contents/MacOS/*' -type f -perm -u+x | head -n 1)
    config="$HOME/Library/Application Support/RimWorld/Config"
  else
    exe="$COPY/RimWorld"
    config="${XDG_CONFIG_HOME:-$HOME/.config}/unity3d/Ludeon Studios/RimWorld by Ludeon Studios/Config"
  fi
  [ -x "$exe" ] || die "RimWorld's program wasn't found."
  # The game drops mods that it can't find from the list, so keep the list from before.
  [ -f "$config/ModsConfig.xml" ] && cp "$config/ModsConfig.xml" "$HOME_DIR/ModsConfig.backup.xml"
  # Steam can't record a Wayland window: it then shows guests nothing and takes no input from them.
  unset WAYLAND_DISPLAY
  cd "$(dirname "$exe")"
  use_rimworld_controls
  # Not exec: the controllers are given back afterwards. How the game ends is its own matter.
  "$exe" || echo "RimWorld ended with $?."
}

# ------------------------------------------------------------------ what was asked for

# Steam starts the other game through here: remote-play.sh --steam <the game's own command>
if [ "${1:-}" = --steam ]; then
  shift
  if [ -f "$NEXT" ] && [ -n "$(find "$NEXT" -mmin -10)" ]; then
    rm -f "$NEXT"
    exec >"$HOME_DIR/last-run.log" 2>&1
    # Only fails when RimWorld couldn't be started.
    trap 'code=$?; release_controls; [ $code = 0 ] || popup "RimWorld could not be started. Details are in $HOME_DIR/last-run.log"' EXIT
    run_rimworld
    exit 0
  fi
  rm -f "$NEXT"
  exec "$@"
fi

# Only past this point: what Steam starts above has no terminal and needs none.
if [ $OS = linux ] && [ -z "${RWRP_IN_TERMINAL:-}" ] && [ ! -t 0 ] && [ ! -t 1 ] && [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
  SCRIPT=$(cd "$(dirname "$0")" && pwd)/${0##*/}
  open_terminal "$@" && exit 0
  popup "No terminal program was found. Open a terminal in this folder and run:  bash remote-play.sh"
  exit 1
fi

# A window that Steam opened, such as a file manager from "Browse local files", hands this on to what is run from it. A
# Steam started with it starts no launcher service of its own, and then games with launch options close at once.
unset SRT_LAUNCHER_SERVICE_ALONGSIDE_STEAM

find_steam

if [ "${1:-}" = --list ]; then
  echo "Asking the Steam store which of your games have Remote Play Together..."
  supported; exit
fi

find_config
APP=; NAME=; ORIGINAL=
[ -f "$HOME_DIR/chosen" ] && { APP=$(sed -n 1p "$HOME_DIR/chosen"); NAME=$(sed -n 2p "$HOME_DIR/chosen"); ORIGINAL=$(sed -n 3p "$HOME_DIR/chosen"); }
current() { vdf get "$CONFIG" "$APP"; }
is_set() { [ -n "$APP" ] && case "$(current)" in *"$(escape "$SELF")"*) return 0 ;; *) return 1 ;; esac; }
REOPEN=

if [ "${1:-}" = --undo ]; then
  if is_set || [ -f "$HOME_DIR/layouts" ]; then close_steam; fi
  remove_layouts
  if is_set; then write_options "$APP" "$ORIGINAL"; echo "The launch options of $NAME are as before."; fi
  find_rimworld
  [ -f "$LIB/steamapps/common/RimWorld-RemotePlay/$MARK" ] && rm -rf -- "$LIB/steamapps/common/RimWorld-RemotePlay"
  rm -rf -- "$HOME_DIR"
  [ -z "$REOPEN" ] || steam_open
  echo "Removed."; exit
fi
[ -z "${1:-}" ] || die "unknown option $1. There are --undo and --list."

find_rimworld
mkdir -p "$HOME_DIR"
# A newer download replaces the installed copy.
[ "$0" -ef "$SELF" ] || cp "$0" "$SELF"
chmod +x "$SELF"

if ! is_set; then
  echo "RimWorld is started in place of another game, one with Remote Play Together."
  echo "Retrocycles is best for this: it is free and small (about 40 MB), and your own games stay as they are."
  printf 'Use Retrocycles? [Y/n] '; read -r a || die "nothing was changed."
  case "$a" in
    ""|y|Y|yes)
      APP=$RETRO; NAME=Retrocycles
      if ! is_installed "$RETRO"; then
        steam_open "steam://install/$RETRO"
        echo "Install Retrocycles in the window that Steam opens."
        while ! is_installed "$RETRO"; do
          printf 'Press Enter here once it has finished (q to give up). '
          read -r a || die "nothing was changed."
          [ "$a" != q ] || die "nothing was changed."
        done
      fi ;;
    *)
      echo "Asking the Steam store which of your games have Remote Play Together..."
      list=$(supported | grep -v "^$RETRO	" || true)
      [ -n "$list" ] || die "none of your other installed games has Remote Play Together. Run this again and take Retrocycles."
      echo "The game still works as usual when you press Play on it."
      echo "$list" | awk -F'\t' '{ printf "  %d) %s\n", NR, $2 }'
      printf 'Which? [1] '; read -r n; n=${n:-1}
      case "$n" in *[!0-9]*) die "that isn't a number." ;; esac
      pick=$(echo "$list" | sed -n "${n}p"); [ -n "$pick" ] || die "there is no number $n."
      APP=${pick%%	*}; NAME=${pick#*	} ;;
  esac
  close_steam
  ORIGINAL=$(current)
  before=$(unescape "$ORIGINAL")
  call="\"$SELF\" --steam %command%"
  case "$before" in
    *%command%*) options=${before/\%command\%/$call} ;;
    "") options=$call ;;
    *) options="$call $before" ;;
  esac
  printf '%s\n%s\n%s\n' "$APP" "$NAME" "$ORIGINAL" > "$HOME_DIR/chosen"
  write_options "$APP" "$(escape "$options")"
fi

if [ $OS = linux ] && missing_layouts; then
  echo "RimWorld is given Steam's Gamepad layout, for when Steam Input is on."
  close_steam
  add_layouts
fi

: > "$NEXT"
if ! steam_running; then steam_open; echo "Waiting for Steam..."; sleep 15; fi
steam_open "steam://rungameid/$APP"
cat <<EOF

RimWorld is starting in place of $NAME.
  1. Press Shift+Tab, pick a friend and choose Remote Play Together.
  2. Your friend presses Start on their controller to join.
EOF
