// RimWorld 1.7, native Linux build. The game has no multiplayer; co-op comes from the Split Screen mod, which is
// downloaded from its repository (newest release): up to four players in one colony in ONE game (Game.localMultiplayer), which
// gets every player's controller and splits the screen itself.
//
// - The mod goes into the per-session mirror's Mods folder, never into the Steam install. An installed copy of
//   it stays out of these sessions; the other mods in that folder are linked. Workshop mods come from Steam.
// - It needs Harmony (Andreas Pardeike, MIT licence). If that isn't in the Mods folder, its newest release is
//   downloaded too. Both are looked up at every launch and kept in ~/.local/share/janus/mods/; offline, the ones
//   from last time are used.
// - The game finds its folders beside the real path of the executable, so the mirror has a real copy of it.
// - Only the Steam account's own profile sees the whole system. For the others the container hides everything but the
//   game's folder, so the Workshop's folder is shared with them by name (STEAM_COMPAT_MOUNTS).
// - Which mods are active is in Config/ModsConfig.xml of the save folder. Harmony and Split Screen are added
//   there. In the real folder of the Steam account's owner that is undone at the end of the session.
// - Other profiles start with the owner's active mods and their settings, and follow that list until somebody changes
//   the mods in that profile's game. What was taken over is noted in <saveRoot>/mods-from-account.json.
// - The mod reads /dev/input/event* itself, in the order of their numbers: Janus input shows it only the
//   session's virtual pads, made in player order. Steam Input mode has no such order, so it is off.
// - Saves: player 1's. The Steam account's owner plays on the real ones, other profiles have their own.
Game.appid = 294100;
Game.minimumJanusVersion = "1.0.4";
Game.name = "RimWorld";
Game.exeName = "RimWorld";
Game.maxPlayers = 4;
Game.localMultiplayer = true;
Game.localJoin = true;             // Start on another controller joins the running game
Game.lateJoin = false;             // older Janus: a late joiner would get a game of their own
Game.isolation = "secondary";
Game.borderless = false;
Game.steamInput = false;
Game.goldberg = false;
Game.mirror = true;
Game.mirrorCopyInstead = ["RimWorld"];
Game.mirrorExclude = ["Mods"];
Game.hostPlayer = 1;
Game.hostNote = "The colony and the mods are this profile's";

Janus.addOption("start", {
  label: "Start with",
  description: "Last save: straight into player 1's last colony, or a new one if there is none. " +
               "New colony: choose a scenario. Main menu: choose there.",
  type: "choice", choices: ["Last save", "New colony", "Main menu"], default: "Last save"});
Janus.addOption("mods", {
  label: "Other mods",
  description: "Mine: the mods of player 1's game. That is the list of the Steam account (the one you have without Janus), " +
               "unless player 1 uses another profile and has changed the mods in it. " +
               "None: only the expansions and Controllers / Split Screen. A colony made with other mods may not load without them.",
  type: "choice", choices: ["Mine", "None"], default: "Mine"});

Game.launchMessage =
  "One colony, one view for each player. In the menus before it, one player at a time has the cursor.\n\n" +
  "Start: menu wheel, with the options and \"Swap sides\". Y: what to do with the selection. " +
  "Select: go to somebody. D-pad down: pause.\n\n" +
  "The colony is player 1's. Save it from the menu before you stop. For your usual saves and mods, player 1 has to use the Steam account's profile.";

const MOD = "amonkeyboss.splitscreen", HARMONY = "brrainz.harmony";
const ours = [MOD];
const base = p => p.split("/").pop();

// A mod from the newest release of its repository: {repo, asset, the folder in that zip}. Returns the folder, unpacked.
const DOWNLOADS = {
  SplitScreen: {repo: "janus-split-screen/rimworld_split_screen_mod", asset: "rimworld-split-screen.zip", folder: "SplitScreen"},
  Harmony: {repo: "pardeike/HarmonyRimWorld", asset: "HarmonyMod.zip", folder: "HarmonyMod"},
};
function fetchMod(ctx, name) {
  const {repo, asset, folder} = DOWNLOADS[name];
  const dir = ctx.profilesDir.replace(/\/profiles\/?$/, "") + `/mods/${ctx.appid}/${name}`, current = `${dir}/current.txt`;
  const at = tag => `${dir}/${tag}/${folder}`, there = tag => Janus.exists(`${at(tag)}/About/About.xml`);
  let have = Janus.exists(current) ? Janus.readFile(current).trim() : "";
  if (!there(have)) have = "";
  try {
    const release = Janus.fetchJson(`https://api.github.com/repos/${repo}/releases/latest`, {timeout: 10});
    const tag = release.tag_name;
    if (tag === have) return at(have);
    const file = release.assets.find(a => a.name === asset);
    const opts = {label: `${name} ${tag}`}, sha = (file.digest || "").replace(/^sha256:/, "");
    if (sha) opts.sha256 = sha;
    const zip = `${dir}/${asset}`;
    Janus.mkdir(dir);
    Janus.download(file.browser_download_url, zip, opts);
    Janus.remove(`${dir}/${tag}`, {force: true});
    Janus.extract(zip, `${dir}/${tag}`);
    Janus.remove(zip);
    if (!there(tag)) throw new Error(`${asset} has no ${folder} mod in it.`);
    Janus.writeFile(current, tag + "\n");
    Janus.log(`${name} ${tag} downloaded`);
    return at(tag);
  } catch (e) {
    if (!have)
      throw new Error(`${name} couldn't be downloaded from github.com/${repo}: ${e.message} Check the internet connection.`);
    Janus.warn(`Couldn't get a newer ${name}; using ${have}.`);
    return at(have);
  }
}
const DATA = ".config/unity3d/Ludeon Studios/RimWorld by Ludeon Studios";
const dataDir = ctx => `${ctx.home}/${DATA}`;
const ownerDir = `~/${DATA}`;           // the handler runs outside of the container, so this is always the real one
const noted = ctx => `${ctx.saveRoot}/mods-from-account.json`;

const items = (xml, tag) => {
  const part = new RegExp(`<${tag}>([\\s\\S]*?)</${tag}>`).exec(xml);
  return part ? [...part[1].matchAll(/<li>\s*([^<]*?)\s*<\/li>/g)].map(m => m[1]) : [];
};
const plain = id => id.toLowerCase().replace(/_steam$/, "");
const extra = id => !plain(id).startsWith("ludeon.") && plain(id) !== HARMONY && !ours.includes(plain(id));
const modList = dir => Janus.exists(`${dir}/Config/ModsConfig.xml`) ? Janus.readFile(`${dir}/Config/ModsConfig.xml`) : "";

// Whether a profile that isn't the owner's plays with the Steam account's mods: it has none of its own, or still those taken over.
function follows(ctx, dir) {
  const mine = items(modList(dir), "activeMods").filter(extra).map(plain);
  if (!mine.length) return true;       // to play without any there is an option, and the game empties the list by itself after an error
  if (!Janus.exists(noted(ctx))) return false;
  const taken = Janus.readJson(noted(ctx)).mods || [];
  return mine.join() === taken.join();
}

// In this menu ctx.home is the real one for every profile.
Game.profileInfo = function (ctx) {
  const owner = ctx.profile.owner, dir = owner ? ownerDir : `${ctx.saveRoot}/home/${DATA}`;
  const n = Janus.glob(`${dir}/Saves/*.rws`).length;
  const saves = n ? `${n} saved ${n === 1 ? "game" : "games"}` : "No saves yet";
  if (ctx.options.mods === "None") return `${saves} · no other mods`;
  const account = !owner && follows(ctx, dir);
  const m = items(modList(account ? ownerDir : dir), "activeMods").filter(extra).length;
  return `${saves} · ${m || "no"} other ${m === 1 ? "mod" : "mods"}${account && m ? " (the Steam account's)" : ""}`;
};

Game.onMirrorReady = function (ctx) {
  const mods = `${ctx.gameDir}/Mods`;
  Janus.mkdir(mods);
  let harmony = false;
  for (const dir of Janus.glob(`${ctx.installDir}/Mods/*`)) {
    const about = `${dir}/About/About.xml`;
    if (!Janus.exists(about)) continue;
    // The mod's own id, not one from its lists of dependencies.
    const xml = Janus.readFile(about).replace(/<(modDependencies\w*|load\w+|forceLoad\w+|incompatibleWith\w*)>[\s\S]*?<\/\1>/gi, "");
    const id = ((/<packageId>\s*([^<\s]+)/i.exec(xml) || [])[1] || "").toLowerCase();
    if (id === MOD || base(dir) === "SplitScreen") continue;
    if (id === HARMONY) harmony = true;
    Janus.symlink(dir, `${mods}/${base(dir)}`);
  }
  Janus.copy(fetchMod(ctx, "SplitScreen"), `${mods}/SplitScreen`);
  if (!harmony) Janus.copy(fetchMod(ctx, "Harmony"), `${mods}/Harmony`);
};

// The Workshop's folder, in the library that the game is in. Nothing else sets this variable.
function showWorkshop(ctx) {
  const dir = ctx.installDir.replace(/\/common\/[^/]+\/*$/, `/workshop/content/${Game.appid}`);
  if (dir === ctx.installDir || !Janus.exists(dir)) return false;
  ctx.env.STEAM_COMPAT_MOUNTS = dir;
  return true;
}

// Player 1 isn't on the Steam account's profile: says before the game starts what that means for the mods. Which profile was chosen isn't
// known any earlier. From there they can still go back.
function tell(ctx, workshop) {
  if (ctx.profile.owner) return;
  const who = `Player 1 uses the profile "${ctx.profile.name}", not the Steam account's.`;
  const saves = "Saves are this profile's own.";
  const change = "For your usual saves and mods, go back and choose the Steam account's profile for player 1.";
  const ask = Janus.confirm || Janus.warn; // the first builds of 1.0.4 can only tell
  const not = why => ask(`${who}\n\nYour Steam mods will NOT be loaded: ${why}\n\n${saves} ${change}`);
  const account = items(modList(ownerDir), "activeMods").filter(extra).length;
  const own = items(modList(dataDir(ctx)), "activeMods").filter(extra).length;
  if (ctx.options.mods === "None") not('the option "Other mods" is set to None.');
  else if (!workshop) not("the Workshop folder of RimWorld wasn't found in the Steam library that the game is in.");
  else if (!own) not(account ? "the list of active mods could not be taken over." : "no active mods were found in the Steam account's game.");
  else if (!follows(ctx, dataDir(ctx))) ask(`${who}\n\nYour Steam account's mod list will NOT be loaded: this profile has a list of its own, with ${own} ${own === 1 ? "mod" : "mods"}. ` +
    `To use the account's list again, switch off all other mods in this profile's game.\n\n${saves} ${change}`);
  else ask(`${who}\n\nThe Steam account's ${own} ${own === 1 ? "mod is" : "mods are"} loaded, but its saves aren't: ${saves[0].toLowerCase()}${saves.slice(1)} ` +
    "For your usual saves, go back and choose the Steam account's profile for player 1.");
}

// The Steam account's mods for another profile, with their settings where the profile has none yet. Its other settings stay its own.
function takeOver(ctx) {
  if (ctx.profile.owner || ctx.options.mods === "None" || !follows(ctx, dataDir(ctx))) return;
  const xml = modList(ownerDir), mods = items(xml, "activeMods").filter(extra).map(plain);
  if (!mods.length) return;
  Janus.writeFile(`${dataDir(ctx)}/Config/ModsConfig.xml`, xml);
  for (const file of Janus.glob(`${ownerDir}/Config/Mod_*.xml`)) {
    const to = `${dataDir(ctx)}/Config/${base(file)}`;
    if (!/^Mod_SplitScreen_/.test(base(file)) && !Janus.exists(to)) Janus.copy(file, to);
  }
  Janus.writeJson(noted(ctx), {mods});
  Janus.log(`${ctx.profile.name} plays with the Steam account's ${mods.length} mods`);
}

// Harmony first, Split Screen last. Nothing is written if they are active already.
function activate(ctx) {
  const file = `${dataDir(ctx)}/Config/ModsConfig.xml`, there = Janus.exists(file);
  const old = there ? Janus.readFile(file) : "";
  const dlc = Janus.glob(`${ctx.installDir}/Data/*`).map(d => base(d).toLowerCase())
    .filter(d => ["royalty", "ideology", "biotech", "anomaly", "odyssey"].includes(d)).map(d => "ludeon.rimworld." + d);
  let active = items(old, "activeMods");
  const none = ctx.options.mods === "None" || !active.length;
  if (none) active = ["ludeon.rimworld", ...["royalty", "ideology", "biotech", "anomaly", "odyssey"].map(d => "ludeon.rimworld." + d).filter(d => dlc.includes(d))];
  const has = id => active.some(a => plain(a) === id);
  const missing = ours.filter(id => !has(id));
  if (!none && !missing.length && has(HARMONY)) return;
  if (!has(HARMONY)) active.unshift(HARMONY);
  active.push(...missing);
  const known = [...new Set([...items(old, "knownExpansions"), ...(none ? dlc : [])])];
  // With the number of another version the game would go back to no mods at all.
  const version = (/<version>([^<]*)</.exec(old) || [])[1] || Janus.readFile(`${ctx.installDir}/Version.txt`).trim();
  if (there && (ctx.profile.owner || ctx.options.mods === "None")) Janus.backup(file);
  const list = (tag, l) => `  <${tag}>\n${l.map(x => `    <li>${x}</li>\n`).join("")}  </${tag}>\n`;
  Janus.writeFile(file, `<?xml version="1.0" encoding="utf-8"?>\n<ModsConfigData>\n  <version>${version}</version>\n${list("activeMods", active)}${list("knownExpansions", known)}</ModsConfigData>\n`);
}

// The game has to fill the area that Janus gives it, not stand in it as a window.
function fill(ctx) {
  const file = `${dataDir(ctx)}/Config/Prefs.xml`;
  if (!Janus.exists(file)) return;       // a new profile starts on the whole screen
  const old = Janus.readFile(file), now = old.replace(/<fullscreen>\s*False\s*</i, "<fullscreen>True<");
  if (now === old) return;
  if (ctx.profile.owner) Janus.backup(file);
  Janus.writeFile(file, now);
}

Game.play = function (ctx) {
  const workshop = showWorkshop(ctx);
  takeOver(ctx);
  tell(ctx, workshop);
  activate(ctx);
  fill(ctx);
  // Steam's "don't look at this controller" lists (Janus started from Steam) name the same Xbox pad that
  // Janus's virtual ones pretend to be.
  ctx.env.SDL_GAMECONTROLLER_IGNORE_DEVICES = "";
  ctx.env.SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT = "";

  const players = ctx.players || [], n = ctx.numPlayers || players.length || 1;
  ctx.gameArgs.push("--ss-players", String(n), "--ss-pads", [...Array(n).keys()].join(","),
                    "--ss-load", {"New colony": "new", "Main menu": "menu"}[ctx.options.start] || "last");
  const names = players.map((p, i) => p.profile.name.replace(/[,\s]+/g, " ").replace(/^[\s-]+/, "").trim() || `Player ${i + 1}`);
  if (names.length) ctx.gameArgs.push("--ss-names", names.join(","));
  // Who sits where, the way their screens were arranged in Janus: two by columns, more by rows.
  if (n > 1 && players.length === n && players.every(p => p.posX != null && p.posY != null)) {
    const order = players.map((p, i) => ({i, x: p.posX, y: p.posY}))
      .sort((a, b) => n > 2 ? a.y - b.y || a.x - b.x : a.x - b.x || a.y - b.y);
    ctx.gameArgs.push("--ss-places", order.map(o => o.i + 1).join(","));
  }
};
