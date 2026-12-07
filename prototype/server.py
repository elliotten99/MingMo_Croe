"""Run the offline workshop in a local browser."""
import argparse
from http.cookies import SimpleCookie
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
from pathlib import Path
from secrets import token_urlsafe
from urllib.parse import urlsplit
import webbrowser
from .controller import Conflict, Workshop


class Handler(BaseHTTPRequestHandler):
    def respond(self, content, kind, status=200, cookie=None):
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        if cookie:
            self.send_header("Set-Cookie", f"workshop={cookie}; HttpOnly; SameSite=Strict; Path=/")
        self.send_header("Content-Length", str(len(content)))
        self.end_headers()
        self.wfile.write(content)

    def result(self, data, status=200, cookie=None):
        self.respond(json.dumps(data, ensure_ascii=False).encode(), "application/json; charset=utf-8", status, cookie)

    def allowed(self):
        hosts = {f"{n}:{self.server.server_port}" for n in ("localhost", "127.0.0.1")}
        host = self.headers.get("Host")
        origin = self.headers.get("Origin")
        if host not in hosts or origin is not None and origin != "http://" + host:
            self.result({"error": "请使用本机的原型地址。"}, 403)
            return False
        return True

    def player(self):
        prior = SimpleCookie(self.headers.get("Cookie", "")).get("workshop")
        if prior and prior.value in self.server.players:
            return self.server.players[prior.value], None
        key = token_urlsafe(24)
        self.server.players[key] = Workshop()
        return self.server.players[key], key

    def do_GET(self):
        if not self.allowed():
            return
        route = urlsplit(self.path).path
        if route in ("/", "/index.html"):
            self.respond(Path(__file__).with_name("index.html").read_bytes(), "text/html; charset=utf-8")
        elif route == "/api/state":
            player, key = self.player()
            self.result(player.state(), cookie=key)
        elif route == "/favicon.ico":
            self.respond(b"", "image/x-icon", 204)
        else:
            self.result({"error": "找不到此页。"}, 404)

    def do_POST(self):
        if not self.allowed():
            return
        if self.path not in ("/api/new", "/api/act", "/api/save", "/api/load"):
            self.result({"error": "未知操作。"}, 404)
            return
        if self.headers.get_content_type() != "application/json":
            self.result({"error": "请求格式有误。"}, 415)
            return
        try:
            size = int(self.headers.get("Content-Length", "0"))
            if not 0 < size <= 8192:
                raise ValueError("请求大小有误。")
            data = json.loads(self.rfile.read(size))
            player, key = self.player()
            self.result(player.request(self.path, data), cookie=key)
        except Conflict as exc:
            self.result({"error": str(exc)}, 409)
        except (ValueError, KeyError, TypeError) as exc:
            self.result({"error": str(exc)}, 400)


def main():
    parser = argparse.ArgumentParser(description="集镇工坊原型")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--open", action="store_true")
    args = parser.parse_args()
    with HTTPServer(("127.0.0.1", args.port), Handler) as server:
        server.players = {}
        url = f"http://127.0.0.1:{server.server_port}/"
        print(url, flush=True)
        if args.open:
            webbrowser.open(url)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


if __name__ == "__main__":
    main()
