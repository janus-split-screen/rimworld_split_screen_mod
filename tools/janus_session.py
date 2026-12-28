#!/usr/bin/env python3
"""A real Janus session (its launcher, handler, hook, gamescope, private /dev) without its windows; started by janus-session.sh inside the
invisible screen. The controllers are pipes that look like Janus's virtual pads. Lines in the file $COMMAND: "press PLAYER CODE SECONDS" (the
kernel's number of the button), "stick PLAYER X Y SECONDS" (-1 to 1), "stop" (Stop All)."""
import os, struct, sys, threading, time
root, command = os.environ["JANUS"], os.environ["COMMAND"]
for p in (root, root + "/src/host", root + "/src/gui", root + "/pylib"): sys.path.insert(0, p)
from PySide6.QtCore import QCoreApplication, QTimer
from src.gui.services import launcher_service
from src.gui.models import config as cfgmod
from src.gui.models.config import SessionConfig, InstanceConfig
import controller_input, focus_pads, profiles, scripting, steam_input, wayland_session as ws
APP = 294100
app = QCoreApplication(sys.argv[:1])
ids = [(profiles.steam_owner() if n == "OWNER" else profiles.find(n) or profiles.create(n)).id for n in os.environ["PLAYERS"].split(",")]
paths, pipes = os.environ["NODES"].split(), []      # /dev/input/eventN of each player, then of the spare ones
focus_pads.StartWatcher.set_pad = lambda *a: None   # Janus listens for Start itself, which would take the events out of a pipe
for p in paths: os.mkfifo(p); pipes.append(os.open(p, os.O_RDWR))
nodes = {i + 1: [p] for i, p in enumerate(paths)}
def send(i, kind, code, value):
    for k, c, v in ((kind, code, value), (0, 0, 0)): os.write(pipes[i], struct.pack("<qqHHi", int(time.time()), 0, k, c, v))
class Pads:
    def __init__(self, who, spares): self.nodes = dict(nodes); self._spares = list(spares)
    def status(self): return {}
    def stop(self): pass
    def spares(self): return self._spares
    def remove_player(self, n): pass
steam_input.check = lambda *a, **k: None       # "Disable Steam Input" is for the player to set, not for a test
controller_input.start_daemon = lambda game, who, verbose=False, spares=(), **k: Pads(who, spares)
out = ws.get_outputs()[0]; W, H, n = 1920, 1080, len(ids); stacked = bool(os.environ.get("STACKED"))
if n == 1: tiles = [(0, 0, W, H)]
elif n == 2: tiles = [(0, i * H // 2, W, H // 2) if stacked else (i * W // 2, 0, W // 2, H) for i in range(2)]
else: tiles = [(W // 2 * (i % 2), H // 2 * (i // 2), W // 2, H // 2) for i in range(n)]
c = SessionConfig(appid=APP, game_name="RimWorld", input_mode="janus", fps_limit=60, overrides=set())
c.script_options = dict(a.split("=", 1) for a in os.environ.get("OPTIONS", "").split(";") if a)
c.instances = [InstanceConfig(controller_index=i, instance_number=i + 1, gamescope_width=w, gamescope_height=h, pos_x=x, pos_y=y, monitor_name=out.name, profile_id=ids[i])
               for i, (x, y, w, h) in enumerate(tiles)]
script = scripting.load_handler(APP, c.script_options)
print("MESSAGE BEFORE:", scripting.launch_message(script), flush=True)
c = cfgmod.apply_script_defaults(c, script.sheet)
s = launcher_service.LauncherService()
s.instanceError.connect(lambda i, m: print("ERROR", i, m, flush=True))
def message(*a):
    print("MESSAGE", a[:-1] if callable(a[-1]) else a, flush=True)
    if a[0] == "launch-warning" and os.environ.get("ANSWER") == "back":   # Janus.confirm, as the interfaces do it
        s.stop_all(); a[-1](False); print("WENT BACK", flush=True); QTimer.singleShot(1500, app.quit); return
    if callable(a[-1]): a[-1]()
s.scriptMessage.connect(message)
s.allFinished.connect(lambda: (print("ALL FINISHED", flush=True), QTimer.singleShot(1500, app.quit)))
def act(w):
    i = int(w[1]) - 1
    if w[0] == "press": send(i, 1, int(w[2]), 1); time.sleep(float(w[3])); send(i, 1, int(w[2]), 0)
    if w[0] == "stick":
        for a, v in ((0, w[2]), (1, w[3])): send(i, 3, a, int(float(v) * 32767))
        time.sleep(float(w[4])); [send(i, 3, a, 0) for a in (0, 1)]
def look():
    if not os.path.exists(command): return
    with open(command) as f: lines = [l.split() for l in f if l.strip()]
    os.remove(command)
    for w in lines:
        if w[0] == "stop": s.stop_all(); print("STOPPED", flush=True); app.quit(); return
        threading.Thread(target=act, args=(w,), daemon=True).start()
t = QTimer(); t.timeout.connect(look); t.start(100)
QTimer.singleShot(0, lambda: s.launch_config(c, script=script))
app.exec()
