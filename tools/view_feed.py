"""Runs inside the invisible session. Puts pictures of its screen where watch.py finds them, only while somebody watches.
Taken by the session's own KWin, so loading screens and a game that hangs are seen too."""
import os, sys, time, threading
from gi.repository import Gio, GLib

DIR = sys.argv[1]
FORMATS = {4: "RGB32", 5: "ARGB32", 6: "ARGB32_Premultiplied", 16: "RGBX8888", 17: "RGBA8888", 18: "RGBA8888_Premultiplied"}


def watched():
    try: return time.time() - os.stat(DIR + "/watching").st_mtime < 3
    except OSError: return False


def every():
    try:
        with open(DIR + "/every") as f: return float(f.read())
    except (OSError, ValueError): return 1 / 12


def picture(bus):
    r, w = os.pipe(); parts = []
    def read():
        with os.fdopen(r, "rb") as f: parts.append(f.read())
    t = threading.Thread(target=read, daemon=True); t.start()
    try:
        fds = Gio.UnixFDList.new(); at = fds.append(w)
        answer, _ = bus.call_with_unix_fd_list_sync("org.kde.KWin", "/org/kde/KWin/ScreenShot2", "org.kde.KWin.ScreenShot2", "CaptureWorkspace",
            GLib.Variant("(a{sv}h)", ({}, at)), GLib.VariantType("(a{sv})"), Gio.DBusCallFlags.NONE, 5000, fds, None)
    finally: os.close(w); fds = None
    t.join(5)
    return answer.unpack()[0], parts[0] if parts else b""


bus = Gio.bus_get_sync(Gio.BusType.SESSION); told = False
while True:
    start = time.monotonic()
    if not watched(): time.sleep(0.5); continue
    try:
        about, data = picture(bus)
        if len(data) >= about["stride"] * about["height"] > 0:
            tmp = DIR + "/frame.new"
            with open(tmp, "wb") as f:
                f.write(f"{about['width']} {about['height']} {about['stride']} {FORMATS.get(about['format'], 'ARGB32_Premultiplied')}\n".encode()); f.write(data)
            os.replace(tmp, DIR + "/frame")
    except Exception as e:
        if not told: print("view_feed:", e, file=sys.stderr, flush=True); told = True
        time.sleep(1)
    time.sleep(max(0.01, every() - (time.monotonic() - start)))
