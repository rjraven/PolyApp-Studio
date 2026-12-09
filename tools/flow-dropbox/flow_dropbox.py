#!/usr/bin/env python3
"""PolyApp <-> Google Flow drop-box (same method as Recomic Animator's ingest.py, own port so both can run).

Listens on 127.0.0.1:5179 only and answers ONLY the Google Flow page (Origin https://labs.google / https://flow.google.com):

  GET  /ping                     -> {"ok": true}   (any origin: "is it running?")
  GET  /outbox                   -> {"files": [...]} images directly in <project>/FLOW OUTBOX
  GET  /outbox/<file>            -> that image's bytes (so Claude can put it into Flow without the Windows file picker)
  POST /ingest?folder=<sub>&prefix=<name>&upscale=1   body = the image bytes
                                 -> saved as <project>/FLOW INBOX/<sub>/<name>_001.png (2x when smaller than 2000 px wide)

Nothing else can be read or written. PolyApp starts this by itself when the app runs (FlowDropbox.cs); it can also be
started by hand with "Start Flow Dropbox.bat". Standard library only; Pillow (already installed by "Make Roblox
Characters.bat") is used for the PNG conversion / 2x upscale when present.
"""
import io, json, os, re, sys, threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, parse_qs, unquote

PORT = 5179
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))                       # tools/flow-dropbox -> project
OUTBOX = os.path.join(ROOT, "FLOW OUTBOX")
INBOX = os.path.join(ROOT, "FLOW INBOX")
ALLOWED = {"https://flow.google.com", "https://labs.google"}
TYPES = {".png": "image/png", ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".webp": "image/webp"}
LOCK = threading.Lock()
try:
    from PIL import Image
except Exception:
    Image = None


def slug(s, default):
    s = re.sub(r"[^A-Za-z0-9_\- ]+", "", s or "").strip().replace(" ", "_")
    return s[:80] or default


class H(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def cors(self):
        o = self.headers.get("Origin", "")
        if o in ALLOWED:
            self.send_header("Access-Control-Allow-Origin", o)
        self.send_header("Access-Control-Allow-Methods", "GET, POST, OPTIONS")
        self.send_header("Access-Control-Allow-Headers", "Content-Type")
        self.send_header("Access-Control-Allow-Private-Network", "true")
        self.send_header("Vary", "Origin")

    def js(self, code, obj):
        b = json.dumps(obj).encode()
        self.send_response(code); self.cors()
        self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b)))
        self.end_headers(); self.wfile.write(b)

    def do_OPTIONS(self):
        self.send_response(204); self.cors(); self.end_headers()

    def do_GET(self):
        try:
            path = unquote(urlparse(self.path).path)
            if path.rstrip("/") == "/ping":
                return self.js(200, {"ok": True, "app": "polyapp-flow-dropbox", "outbox": OUTBOX, "inbox": INBOX})
            if self.headers.get("Origin", "") not in ALLOWED:
                return self.js(403, {"error": "only the Google Flow page may read the outbox"})
            os.makedirs(OUTBOX, exist_ok=True)
            if path.rstrip("/") == "/outbox":
                names = sorted(f for f in os.listdir(OUTBOX) if os.path.isfile(os.path.join(OUTBOX, f)) and os.path.splitext(f)[1].lower() in TYPES)
                return self.js(200, {"files": names})
            if not path.startswith("/outbox/"):
                return self.js(404, {"error": "unknown path"})
            name = path[len("/outbox/"):]
            f = os.path.join(OUTBOX, name)
            ext = os.path.splitext(name)[1].lower()
            if "/" in name or "\\" in name or name.startswith(".") or ext not in TYPES or not os.path.isfile(f) \
                    or os.path.dirname(os.path.realpath(f)) != os.path.realpath(OUTBOX):
                return self.js(404, {"error": "not an image in the outbox"})
            body = open(f, "rb").read()
            self.send_response(200); self.cors()
            self.send_header("Content-Type", TYPES[ext]); self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store"); self.end_headers(); self.wfile.write(body)
        except Exception as e:
            self.js(500, {"error": f"{type(e).__name__}: {e}"})

    def do_POST(self):
        try:
            if self.headers.get("Origin", "") not in ALLOWED:
                return self.js(403, {"error": "only the Google Flow page may send images here"})
            u = urlparse(self.path); q = {k: v[0] for k, v in parse_qs(u.query).items()}
            if u.path != "/ingest":
                return self.js(404, {"error": "unknown path"})
            n = int(self.headers.get("Content-Length", "0"))
            if n <= 0 or n > 80_000_000:
                return self.js(400, {"error": "empty or too large"})
            data = self.rfile.read(n)
            folder = slug(q.get("folder", ""), "misc"); prefix = slug(q.get("prefix", ""), "panel")
            d = os.path.join(INBOX, folder)
            with LOCK:
                os.makedirs(d, exist_ok=True)
                k = 1
                while os.path.exists(os.path.join(d, f"{prefix}_{k:03d}.png")):
                    k += 1
                dest = os.path.join(d, f"{prefix}_{k:03d}.png")
                orig = saved = "?"
                if Image is not None:
                    im = Image.open(io.BytesIO(data)); im.load(); orig = f"{im.width}x{im.height}"
                    if q.get("upscale", "1") == "1" and im.width < 2000:
                        im = im.resize((im.width * 2, im.height * 2), Image.LANCZOS)
                    if im.mode not in ("RGB", "RGBA"):
                        im = im.convert("RGBA" if "A" in im.getbands() else "RGB")
                    im.save(dest, "PNG"); saved = f"{im.width}x{im.height}"
                else:
                    if not (data[:8] == b"\x89PNG\r\n\x1a\n"):
                        if data[:3] == b"\xff\xd8\xff":
                            dest = dest[:-4] + ".jpg"
                        elif data[:4] == b"RIFF" and data[8:12] == b"WEBP":
                            return self.js(415, {"error": "webp needs Pillow (run Make Roblox Characters.bat once)"})
                        else:
                            return self.js(400, {"error": "body is not an image"})
                    open(dest, "wb").write(data)
            rel = os.path.relpath(dest, ROOT).replace("\\", "/")
            self.js(200, {"file": os.path.basename(dest), "path": rel, "folder": folder, "original": orig, "saved": saved,
                          "script": {"do": "panel", "file": f"{folder}/{os.path.basename(dest)}"}})
        except Exception as e:
            self.js(500, {"error": f"{type(e).__name__}: {e}"})


def main():
    os.makedirs(OUTBOX, exist_ok=True); os.makedirs(INBOX, exist_ok=True)
    try:
        srv = ThreadingHTTPServer(("127.0.0.1", PORT), H)
    except OSError:
        print(f"Port {PORT} is busy: the Flow drop-box is already running."); return 0
    print(f"PolyApp Flow drop-box on http://127.0.0.1:{PORT}\n  outbox: {OUTBOX}\n  inbox:  {INBOX}\nLeave this open (PolyApp starts it by itself).")
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main())
