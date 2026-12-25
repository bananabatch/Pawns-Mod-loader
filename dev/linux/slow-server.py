#!/usr/bin/env python3
"""A pretend marketplace for the click test. Usage: slow-server.py <folder> <mod.spacemod>

Serves the folder's files, and adds two mods to its mods.json: one that takes ten seconds to download, and one that
stops half way and never goes on."""
import hashlib, http.server, json, pathlib, sys, time

folder, mod = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2]).read_bytes()


def listing(id, name):
    return {"id": id, "name": name, "author": "Test", "version": "1.0.0", "kind": "game", "download": id,
            "sha256": hashlib.sha256(mod).hexdigest(), "description": "Made for this test. " * 12}


class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        name = self.path.strip("/")
        body = mod if name in ("test.slow", "test.stuck") else (folder / name).read_bytes()
        if name == "mods.json":
            body = json.dumps({**json.loads(body), "mods": [listing("test.slow", "The slow mod"), listing("test.stuck", "The stuck mod")]}).encode()
        self.send_response(200)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        if body is not mod:
            self.wfile.write(body)
            return
        for part in range(20 if name == "test.slow" else 10):
            self.wfile.write(mod[len(mod) * part // 20:len(mod) * (part + 1) // 20])
            time.sleep(0.5)
        if name == "test.stuck": time.sleep(300)


http.server.ThreadingHTTPServer(("127.0.0.1", 18733), Handler).serve_forever()
