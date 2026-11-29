# Ultra Puck arena maker helper: opens Tools/arena_maker.html and lets its "Test in game" button start the game.
# Start it with "Arena Maker.bat" at the project root (or: python Tools/arena_maker.py).
#
#   Test in game   the page sends the arena zip here; it's saved to a temp folder and Builds/Windows/UltraPuck.exe
#                  starts straight into free play on it (env ULTRAPUCK_ARENA_TEST, see GameRunner.StartArenaTest).
#                  Testing again closes the last test game first. Nothing goes in Custom_Arenas.
#
# The page itself still works on its own (double-click it); only "Test in game" needs this running.
# Standard library only. Serves on 127.0.0.1 (this PC only).
import json
import os
import pathlib
import re
import socket
import subprocess
import sys
import tempfile
import threading
import time
import urllib.request
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PAGE = os.path.join(ROOT, 'Tools', 'arena_maker.html')
GAME = os.path.join(ROOT, 'Builds', 'Windows', 'UltraPuck.exe')
TEMP = os.path.join(tempfile.gettempdir(), 'UltraPuck Arena Test')
PORT = 8766
MAX = 200 * 1024 * 1024
# the page opened from disk (file://, Origin "null") or from this helper
ORIGINS = (None, 'null', 'http://127.0.0.1:%d' % PORT, 'http://localhost:%d' % PORT)
game = {'proc': None}


def start_game(name, data):
    if not os.path.isfile(GAME):
        return 'No game build at Builds/Windows/UltraPuck.exe yet: run Build Windows.bat first.'
    old = game['proc']
    if old is not None and old.poll() is None:  # the last test game: close it so only one is open
        old.terminate()
        try:
            old.wait(5)
        except subprocess.TimeoutExpired:
            old.kill()
    os.makedirs(TEMP, exist_ok=True)
    safe = re.sub(r'[^\w\- ]+', '', name).strip() or 'arena'
    path = os.path.join(TEMP, safe + '.zip')
    with open(path, 'wb') as f:
        f.write(data)
    env = dict(os.environ, ULTRAPUCK_ARENA_TEST=path, ULTRAPUCK_NOUPDATE='1')
    game['proc'] = subprocess.Popen([GAME], cwd=os.path.dirname(GAME), env=env)
    return None


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def cors(self):
        origin = self.headers.get('Origin')
        if origin in ORIGINS and origin:
            self.send_header('Access-Control-Allow-Origin', origin)
            self.send_header('Access-Control-Allow-Methods', 'GET, POST')
            self.send_header('Access-Control-Allow-Headers', 'Content-Type')
            self.send_header('Access-Control-Allow-Private-Network', 'true')

    def send(self, body, kind='application/json', code=200):
        if isinstance(body, dict):
            body = json.dumps(body)
        if isinstance(body, str):
            body = body.encode('utf-8')
        self.send_response(code)
        self.cors()
        self.send_header('Content-Type', kind)
        self.send_header('Content-Length', str(len(body)))
        self.send_header('Cache-Control', 'no-store')
        self.end_headers()
        self.wfile.write(body)

    def do_OPTIONS(self):
        self.send_response(204 if self.headers.get('Origin') in ORIGINS else 403)
        self.cors()
        self.end_headers()

    def do_GET(self):
        path = urlparse(self.path).path
        if path == '/':
            self.send(open(PAGE, 'rb').read(), 'text/html; charset=utf-8')
        elif path == '/ping':
            self.send({'ok': True, 'game': os.path.isfile(GAME)})
        else:
            self.send('not found', 'text/plain', 404)

    def do_POST(self):
        if self.headers.get('Origin') not in ORIGINS:
            return self.send({'error': 'wrong origin'}, code=403)
        url = urlparse(self.path)
        size = int(self.headers.get('Content-Length', 0))
        if url.path == '/test':
            if size <= 0 or size > MAX:
                return self.send({'error': 'no arena sent' if size <= 0 else 'arena too big'}, code=400)
            data = self.rfile.read(size)
            if data[:2] != b'PK':
                return self.send({'error': 'that is not a zip'}, code=400)
            name = parse_qs(url.query).get('name', ['arena'])[0]
            problem = start_game(name, data)
            self.send({'error': problem} if problem else {'ok': True})
        elif url.path == '/quit':  # a newer copy of the helper is starting: make way for it
            self.rfile.read(size)
            self.send({'ok': True})
            threading.Thread(target=self.server.shutdown, daemon=True).start()
        else:
            self.send({'error': 'not found'}, code=404)


class Server(ThreadingHTTPServer):
    # Only one helper on the port: Windows otherwise lets two share it, and requests go to either one at random.
    allow_reuse_address = False

    def server_bind(self):
        if hasattr(socket, 'SO_EXCLUSIVEADDRUSE'):
            self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        super().server_bind()


def main():
    url = 'http://127.0.0.1:%d/' % PORT
    try:  # an older helper still open? ask it to close so only this one answers
        urllib.request.urlopen(urllib.request.Request(url + 'quit', b'', method='POST'), timeout=1)
    except Exception:
        pass
    server = None
    for _ in range(30):
        try:
            server = Server(('127.0.0.1', PORT), Handler)
            break
        except OSError:
            time.sleep(0.2)
    if server is None:
        print('Another arena maker helper is already running. Close its window, then start this again.')
        sys.exit(1)
    print('Ultra Puck arena maker helper on', url, '(close this window to stop "Test in game")')
    if '--no-browser' not in sys.argv:
        # the page from disk, like double-clicking it, so the work kept in the browser is the same
        webbrowser.open(pathlib.Path(PAGE).as_uri())
    server.serve_forever()
    server.server_close()


if __name__ == '__main__':
    main()
