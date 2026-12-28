# Split screen over Steam Remote Play Together

Friends who aren't in the room can play on your screen. This is separate from the mod, which you need too.

RimWorld doesn't have Remote Play Together, so this starts it in place of a game of yours that does.

## You need

- The mod and Harmony, switched on in RimWorld.
- RimWorld from Steam.
- [Retrocycles](https://store.steampowered.com/app/1306180/), which is free and about 40 MB. The script offers to install it.
  Another installed game with *Remote Play Together* on its store page works too.
- On Windows or Linux. On macOS the script runs, but **the mod can't read controllers there**, so guests can't join.

## Use

Unpack this somewhere, then:

- **Windows:** double-click `remote-play.cmd`.
- **Linux:** run `remote-play.sh` from your file manager (it opens a terminal), or `bash remote-play.sh`.
- **macOS:** double-click `remote-play.command`. If macOS blocks it, right-click it and choose *Open*.

The first time, press Enter to use Retrocycles, or pick one of your games. Steam is closed and opened again to set that game's launch options. RimWorld then starts.
Press **Shift+Tab**, pick a friend and choose **Remote Play Together**. Your friend presses **Start** on their controller to join.

Next time, run it again. Pressing Play on the other game in Steam starts that game as usual.

`--list` shows which games can be used. `--undo` puts the launch options and layouts back and removes what was made. Run it before you choose another game.

## What it does

- Sets the other game's launch options so that they call a small copy of this script. What was there before is kept, and
  `localconfig.vdf.before-remote-play` is a copy of Steam's file.
- Makes `steamapps/common/RimWorld-RemotePlay`, a copy of RimWorld that takes almost no space, with your Workshop mods in its
  `Mods` folder. Without this they are missing, because Steam thinks another game is running.
- While RimWorld runs, has Steam treat the controllers as it does for RimWorld itself (RimWorld's *Properties > Controller*),
  not as for the other game. Retrocycles' layout would turn them into a keyboard. Steam Input can stay on for either game.
- On Windows and Linux, chooses Steam's *Gamepad* layout for RimWorld, for each kind of controller where you haven't chosen
  one. The layout RimWorld comes with is for a keyboard and mouse, which the mod can't use. This also counts when you start
  RimWorld normally. The Steam Deck's own controls are left as they are.
- Plays with your real saves and settings. Your mod list is backed up first, next to the installed script.
- Asks the Steam store which of your installed games have Remote Play Together.

## If something doesn't work

- **A controller does nothing, or types:** in RimWorld's *Properties > Controller*, pick the *Gamepad* layout for it.
- **No mods:** close the game, and put `ModsConfig.backup.xml` back as `Config/ModsConfig.xml`. It is in
  `~/.local/share/rimworld-remote-play` or `%LOCALAPPDATA%\rimworld-remote-play`.
- **Guests read "input is temporarily disabled":** Steam can't record the game. On Linux with Wayland, the script already
  avoids this; if it happens anyway, start Steam with `steam -pipewire`.
- **RimWorld doesn't start:** see `last-run.log` in the folder above.

Steam doesn't offer this for RimWorld itself, and an update of Steam could stop it from working. While you play this way,
Steam counts the time for the other game. Start RimWorld normally now and then so that Steam Cloud sees your saves.
