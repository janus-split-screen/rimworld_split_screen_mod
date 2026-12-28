"""Writes a ModsConfig.xml with the expansions, the given Workshop mods in their order, and this mod.
Usage: mods.py workshop game ModsConfig.xml "expansions to leave out" id...
$LOCAL: the ones of this project to play with."""
import os, re, sys

workshop, game, out, hide, ids = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4].split(), sys.argv[5:]


def package(folder):
    text = open(os.path.join(folder, "About", "About.xml"), encoding="utf-8-sig", errors="replace").read()
    # dependencies have packageIds too
    text = re.sub(r"<(modDependencies|modDependenciesByVersion|description)\b.*?</\1>", "", text, flags=re.S)
    return re.search(r"<packageId>\s*(.*?)\s*</packageId>", text, re.S | re.I)[1].lower()


expansions = [package(f"{game}/Data/{e}") for e in ("Royalty", "Ideology", "Biotech", "Odyssey") if e not in hide and os.path.isdir(f"{game}/Data/{e}")]
active = ["brrainz.harmony", "ludeon.rimworld", *expansions, *(package(f"{workshop}/{i}") for i in ids), *(package(f"{game}/Mods/{m}") for m in os.environ.get("LOCAL", "SplitScreen Harness").split())]
version = open(f"{game}/Version.txt").read().strip()
lines = "".join(f"    <li>{a}</li>\n" for a in active)
known = "".join(f"    <li>{e}</li>\n" for e in expansions)
with open(out, "w") as f:
    f.write(f'<?xml version="1.0" encoding="utf-8"?>\n<ModsConfigData>\n  <version>{version}</version>\n  <activeMods>\n{lines}  </activeMods>\n  <knownExpansions>\n{known}  </knownExpansions>\n</ModsConfigData>\n')
