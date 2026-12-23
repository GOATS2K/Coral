"""Serves a folder over HTTP for CI's update test (check-update.sh), cutting every .nupkg off halfway.

    python3 -I serve-cut.py <folder> <port file>

It answers the full Content-Length and closes the connection after half the bytes, like a lost connection. It
listens on a free port of 127.0.0.1 and writes the port to <port file>.
"""
import functools
import http.server
import os
import sys


class Handler(http.server.SimpleHTTPRequestHandler):
    def do_GET(self):
        path = self.translate_path(self.path)
        if not path.endswith(".nupkg") or not os.path.isfile(path):
            return super().do_GET()
        size = os.path.getsize(path)
        self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Length", str(size))
        self.end_headers()
        with open(path, "rb") as f:
            self.wfile.write(f.read(size // 2))
        self.wfile.flush()
        self.close_connection = True

    def log_message(self, format, *args):
        sys.stderr.write("serve-cut: " + (format % args) + "\n")


def main():
    folder, port_file = sys.argv[1], sys.argv[2]
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Handler, directory=folder))
    with open(port_file, "w") as f:
        f.write(str(server.server_address[1]))
    server.serve_forever()


if __name__ == "__main__":
    main()
