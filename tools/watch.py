"""A window on the real desktop that shows what happens in the invisible session (run-headless.sh). It stays open while games come and go.
Only shows: nothing that is done in it gets to the game."""
import fcntl, os, sys, time
from PySide6.QtCore import QRect, Qt, QTimer
from PySide6.QtGui import QColor, QGuiApplication, QImage, QPainter
from PySide6.QtWidgets import QApplication, QWidget

DIR = sys.argv[1]
os.makedirs(DIR, mode=0o700, exist_ok=True)
lock = open(DIR + "/lock", "w")
try: fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
except OSError: sys.exit("the window is open already")


class View(QWidget):
    def __init__(self):
        super().__init__()
        self.setWindowTitle("RimWorld test (hidden screen)")
        self.setAttribute(Qt.WA_ShowWithoutActivating); self.setAttribute(Qt.WA_OpaquePaintEvent)
        self.resize(1120, 660)
        self.picture = None; self.data = None; self.seen = None; self.at = 0; self.beat = 0
        self.timer = QTimer(self); self.timer.timeout.connect(self.look); self.timer.start(40)

    def look(self):
        now = time.time()
        if now - self.beat > 1:
            self.beat = now
            with open(DIR + "/watching", "w"): pass
            os.utime(DIR + "/watching")
            self.update()
        try:
            st = os.stat(DIR + "/frame")
            if self.seen == (st.st_ino, st.st_mtime_ns): return
            with open(DIR + "/frame", "rb") as f: head = f.readline().split(); data = f.read()
            w, h, stride = map(int, head[:3])
            self.picture = QImage(data, w, h, stride, getattr(QImage.Format, "Format_" + head[3].decode())); self.data = data
            self.seen = (st.st_ino, st.st_mtime_ns); self.at = st.st_mtime
            self.update()
        except (OSError, ValueError, IndexError): pass

    def paintEvent(self, _):
        p = QPainter(self); p.setRenderHint(QPainter.SmoothPixmapTransform); p.fillRect(self.rect(), QColor(16, 18, 22))
        bar = 26; room = self.rect().adjusted(0, 0, 0, -bar); live = self.picture is not None and time.time() - self.at < 3
        if self.picture is not None:
            s = self.picture.size().scaled(room.size(), Qt.KeepAspectRatio)
            p.setOpacity(1 if live else 0.35)
            p.drawImage(QRect((room.width() - s.width()) // 2, (room.height() - s.height()) // 2, s.width(), s.height()), self.picture); p.setOpacity(1)
        if not live:
            p.setPen(QColor(230, 230, 230)); f = p.font(); f.setPointSize(15); p.setFont(f)
            p.drawText(room, Qt.AlignCenter, "No game is running right now.\nThe next test shows up here by itself."); f.setPointSize(10); p.setFont(f)
        try:
            with open(DIR + "/status") as f: what = f.read(300).strip().replace("\n", " ")
        except OSError: what = ""
        line = QRect(10, self.height() - bar, self.width() - 20, bar)
        p.setPen(QColor(110, 220, 120) if live else QColor(220, 170, 90)); p.drawText(line, Qt.AlignVCenter | Qt.AlignLeft, "live" if live else "waiting")
        p.setPen(QColor(200, 205, 210)); p.drawText(line.adjusted(65, 0, 0, 0), Qt.AlignVCenter | Qt.AlignLeft, what)

    def closeEvent(self, e):
        try: os.remove(DIR + "/watching")
        except OSError: pass
        e.accept()


QGuiApplication.setDesktopFileName("rwss-watch")
app = QApplication(sys.argv[:1]); view = View(); view.show()
sys.exit(app.exec())
