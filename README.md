# Rimworld Split-Screen / Controller mod

Do you want to play Rimworld with a controller? On the Steam Deck? With a friend in multiplayer? With all your mods and DLCs? Without desyncs?
This is the mod for that.

[Click to watch the trailer:](https://www.youtube.com/watch?v=JpqvIvSXL3c)

<a href="https://www.youtube.com/watch?v=JpqvIvSXL3c">
  <img src="media/thumbnail.png" width="480" alt="Rimworld Thumbnail">
</a>

## What is it?

This mod adds fully functional controller support to Rimworld. This works with essentially any UI, vanilla or modded.
The controls have been carefully thought out, so it plays as if the game is controller native! Unlike the Steam controller-mouse emulation, this just works.

## Requirements

- Rimworld 1.7.
- [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077).

## Installation

It's easiest to install the mod through the Steam Workshop.

For Linux/SteamOS, see [Janus Split Screen](https://janus-split-screen.org) for an automated program that works for many games.

## Split screen multiplayer

Plug in controllers, and split the screen. Input is flawless, and you can play together! Everyone plays inside the single Rimworld process, so there are no multiplayer desyncs to worry about, and it's compatible with all mods.
You can even have one player using the keyboard/mouse, or everyone can use controllers.

Want to play online? Steam Remote Play lets you do that - your friends can join online and stream the game.

## How to join

1. Load or start a colony.
2. Press **Start** on a controller to join. 
(By default, the first controller controls the first player, who can also use keyboard/mouse. In mod options, you can set the first player to be keyboard/mouse only).

Tip: if something in a window can't be reached with the controller, press the right stick to get a cursor.

## Remote play online

The mod adds local split-screen, but you can use Steam Remote Play to play online multiplayer. This shares your screen with a friend, letting them control one of the splits.
Rimworld doesn't allow you to do Remote Play, so we have a workaround that re-routes Rimworld through a game that does.

1. Download [Retrocycles](https://store.steampowered.com/app/1306180/) on Steam - it's free and only a few MB to download.
2. Go to our GitHub releases and download `rimworld-split-screen-remote-play.zip`.
3. Unpack it, and run the right script for your system: `remote-play.cmd` (Windows), `remote-play.sh` (Linux) or `remote-play.command` (macOS, where guests can't join yet). Rimworld launches.
4. In Shift+Tab, click Remote Play to invite a friend.

More details are in the [Remote Play instructions](remote-play/README.md).

## Recommended mods

Most mods should work. For mods that change the UI, we have tested a few for controller accessibility, and recommend these ones:
- Character Editor
- YART for research tree
- Info card plus

## FAQs

### Can I add or remove the mod on an existing save?

Yes, on any save without issues.

### Controller input is buggy, or the game doesn't split screen

Try disabling Steam Input for Rimworld:

1. In your Steam library, right click **Rimworld** and choose **Properties**.
2. Open the **Controller** page.
3. Set **Override for Rimworld** to **Disable Steam Input**.

On a new computer with a PlayStation controller it worked with default settings, no changes.

### My controller needs Steam Input

If the above doesn't work and your controller needs Steam Input enabled (eg, PlayStation or Nintendo controllers):

1. On the same **Controller** page, click **Controller Configurator**.
2. Tick **Use Steam Input Translation**.
3. If **Using template** is not set to gamepad, click it and choose **Templates** → **Gamepad**.

### Can I type in text boxes?

Yes, press **A** in any vanilla or modded text box to open a small onscreen keyboard.

### AI disclaimer

We used Claude Code to build this mod. However, the mod has been thoroughly tested, and isn't slop. AI has opened new possibilities with modding. For split screen we used to rely on games with in-built multiplayer, but now these tools are making native mods possible for singleplayer games.

## Links

- [Janus Split Screen](https://janus-split-screen.org) (Split screen all games on Linux/SteamOS).
