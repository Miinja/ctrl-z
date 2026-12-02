#!/usr/bin/env python3
"""Graphical Wi-Fi choice of the key: a page served to this PC only, shown by browser.sh.

Exit status 0 once connected, 1 otherwise (closed, or no display): session.sh then
falls back on NetworkManager's text menu.

  wifi.py save   (root) keeps the Wi-Fi connected now, password included, on the key
  wifi.py load   (root) gives the networks kept back to NetworkManager, which reconnects
"""
import hashlib
import http.server
import json
import os
import re
import secrets
import subprocess
import sys
import tempfile
import threading
import uuid
from pathlib import Path

HERE = Path(__file__).resolve().parent
PROFILES = "/run/NetworkManager/system-connections"  # in memory
NMTUI_PROFILES = "/etc/NetworkManager/system-connections"
CACHE = "/etc/ctrl-z/wifi"  # in the persistence


def nmcli(*args):
    return subprocess.run(["sudo", "nmcli", *args], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                          stdin=subprocess.DEVNULL, universal_newlines=True, timeout=60)


def parse_networks(text):
    """`nmcli -t -f SSID-HEX,SIGNAL,SECURITY` output -> one entry per network, strongest first."""
    best = {}
    for line in text.splitlines():
        ssid, _, rest = line.partition(":")
        signal, _, security = rest.partition(":")
        if not re.fullmatch(r"(?:[0-9A-Fa-f]{2}){1,32}", ssid) or not signal.isdigit():
            continue  # hidden network, or a line that is not one
        kinds = set(security.split())
        if not kinds or kinds == {"--"}:
            kind = "open"
        elif kinds & {"802.1X", "WEP", "OWE"}:
            kind = "unsupported"
        else:
            kind = "sae" if kinds == {"WPA3"} else "wpa-psk"
        entry = {"ssid": ssid.lower(), "name": bytes.fromhex(ssid).decode("utf-8", "replace"),
                 "signal": int(signal), "kind": kind}
        if entry["ssid"] not in best or entry["signal"] > best[entry["ssid"]]["signal"]:
            best[entry["ssid"]] = entry
    return sorted(best.values(), key=lambda n: -n["signal"])


def networks(rescan):
    nmcli("radio", "wifi", "on")
    out = nmcli("-t", "-f", "SSID-HEX,SIGNAL,SECURITY", "device", "wifi", "list", "--rescan", "yes" if rescan else "auto")
    return parse_networks(out.stdout)


def profile(ssid, kind, password, ident):
    """NetworkManager keyfile. Raises ValueError on what cannot be a network or a password."""
    if not re.fullmatch(r"(?:[0-9a-f]{2}){1,32}", ssid) or kind not in ("open", "wpa-psk", "sae"):
        raise ValueError("network")
    lines = ["[connection]", "id=ctrl-z-wifi", "uuid=" + ident, "type=wifi",
             "[wifi]", "ssid=" + "".join("%d;" % b for b in bytes.fromhex(ssid))]
    if kind != "open":
        if not (kind == "sae" and password or 8 <= len(password.encode()) <= 64) or not password.isprintable():
            raise ValueError("password")
        # the file format strips spaces and reads backslashes as escapes
        psk = password.replace("\\", "\\\\").replace(" ", "\\s")
        lines += ["[wifi-security]", "key-mgmt=" + kind, "psk=" + psk]
    return "\n".join(lines + ["[ipv4]", "method=auto", "[ipv6]", "method=auto", ""])


def connect(ssid, kind, password):
    ident = str(uuid.uuid4())
    path = "%s/ctrl-z-%s.nmconnection" % (PROFILES, ident)
    text = profile(ssid, kind, password, ident)
    # On standard input: the password never shows in a command line.
    subprocess.run(["sudo", "sh", "-c", 'umask 077; mkdir -p "${1%/*}" && cat > "$1"', "sh", path],
                   input=text, universal_newlines=True, check=True, timeout=10)
    try:
        nmcli("connection", "load", path)
        if nmcli("--wait", "40", "connection", "up", "uuid", ident).returncode == 0:
            return True
    except subprocess.TimeoutExpired:
        pass
    nmcli("connection", "delete", "uuid", ident)
    subprocess.run(["sudo", "rm", "-f", path], timeout=10)
    return False


def put(path, text):
    """Root only, and never half written: the key may be pulled out."""
    path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
    tmp = path.with_suffix(".tmp")
    tmp.unlink(missing_ok=True)
    with open(os.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w", encoding="utf-8") as out:
        out.write(text)
        out.flush()
        os.fsync(out.fileno())
    tmp.replace(path)


def save(cache=CACHE, sources=(NMTUI_PROFILES, PROFILES)):
    # Only what is connected: a mistyped password must not be kept.
    active = set(nmcli("-t", "-f", "UUID", "connection", "show", "--active").stdout.split())
    for source in sources:
        for path in Path(source).glob("*.nmconnection"):
            text = path.read_text(encoding="utf-8")
            ident = re.search(r"^uuid=(.+)$", text, re.M)
            ssid = re.search(r"^ssid=(.+)$", text, re.M)
            if ident and ident.group(1) in active and ssid and re.search(r"^type=(wifi|802-11-wireless)$", text, re.M):
                # one file per network: a new password replaces the old one
                put(Path(cache) / (hashlib.sha256(ssid.group(1).encode()).hexdigest()[:16] + ".nmconnection"), text)


def load(cache=CACHE, target=PROFILES):
    nmcli("radio", "wifi", "on")
    for path in Path(cache).glob("*.nmconnection"):
        copy = Path(target) / ("ctrl-z-kept-" + path.name)
        put(copy, path.read_text(encoding="utf-8"))
        nmcli("connection", "load", str(copy))


class Handler(http.server.BaseHTTPRequestHandler):
    files = {"": ("wifi.html", "text/html"), "setup.css": ("setup.css", "text/css")}

    def log_message(self, *args):
        pass

    def reply(self, code, body, kind="application/json"):
        data = body if isinstance(body, bytes) else json.dumps(body).encode()
        self.send_response(code)
        self.send_header("Content-Type", kind + "; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def action(self):
        """The path after the secret one, or None: only our page knows it."""
        prefix = "/%s/" % self.server.token
        return self.path[len(prefix):] if self.path.startswith(prefix) else None

    def send_file(self):
        if self.action() in self.files:
            name, kind = self.files[self.action()]
            self.reply(200, (HERE / name).read_bytes(), kind)
        else:
            self.reply(404, {})

    def do_GET(self):
        action = self.action()
        if action in ("networks", "rescan"):
            try:
                self.reply(200, networks(action == "rescan"))
            except (OSError, subprocess.SubprocessError):
                self.reply(500, {})
        else:
            self.send_file()

    def do_POST(self):
        if self.action() != "connect":
            return self.reply(404, {})
        try:
            asked = json.loads(self.rfile.read(min(int(self.headers.get("Content-Length", 0)), 4096)).decode())
            with self.server.lock:  # one attempt at a time
                ok = connect(str(asked["ssid"]), str(asked["kind"]), str(asked.get("password", "")))
        except (ValueError, KeyError, TypeError):
            return self.reply(400, {"ok": False})
        except (OSError, subprocess.SubprocessError):
            ok = False
        self.reply(200, {"ok": ok})
        if ok:
            self.server.done.touch()


def serve(done, handler=Handler):
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), handler)
    server.token, server.lock, server.done = secrets.token_urlsafe(24), threading.Lock(), done
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


def main():
    with tempfile.TemporaryDirectory(dir=os.environ.get("XDG_RUNTIME_DIR")) as tmp:
        done = Path(tmp) / "done"
        server = serve(done)
        lang = "en" if os.environ.get("RECOVERY_LANG") == "en" else "fr"
        url = "http://127.0.0.1:%d/%s/#%s" % (server.server_port, server.token, lang)
        subprocess.run(["bash", str(HERE / "browser.sh"), "--show", url, str(done)])
        return 0 if done.exists() else 1


if __name__ == "__main__":
    if sys.argv[1:] in (["save"], ["load"]):
        sys.exit({"save": save, "load": load}[sys.argv[1]]())
    sys.exit(main())
