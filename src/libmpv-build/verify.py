"""Checks a built libmpv plays everything Coral needs: every file from make-test-media.sh, read from disk and over
HTTP (with range requests, like the Coral server), plus the HLS fMP4 stream, and a few over HTTPS. HTTPS has to work
with make-test-media.sh's test CA and fail without it, which shows certificates are checked. On Windows and macOS
the TLS backends only use the system's certificate store (SChannel has no CA file option; SecureTransport opens it
through the https protocol's whitelist, which has no "file"), so there the working case runs with checking off: the
TLS handshake only.
Plays silently and as fast as it decodes (ao=null, untimed). Exits 1 if anything fails to decode. Python 3.9+ of the library's architecture (on an arm64 Mac,
`arch -x86_64 /usr/bin/python3` for osx-x64).

Usage: python verify.py [path/to/libmpv-2.dll or libmpv.2.dylib] [path/to/test-media]
"""
import ctypes
import functools
import http.server
import platform
import ssl
import sys
import threading
from ctypes import POINTER, c_char_p, c_double, c_int, c_int64, c_uint64, c_void_p
from pathlib import Path

here = Path(__file__).resolve().parent


def default_library():
    """This machine's build in output/, by OS and the running Python's architecture."""
    arm = platform.machine().lower() in ("arm64", "aarch64")
    if sys.platform == "darwin":
        return here / "output" / ("osx-arm64" if arm else "osx-x64") / "libmpv.2.dylib"
    if sys.platform.startswith("linux"):
        return here / "output" / ("linux-arm64" if arm else "linux-x64") / "libmpv.so.2"
    return here / "output" / ("win-arm64" if arm else "win-x64") / "libmpv-2.dll"


dll_path = Path(sys.argv[1]) if len(sys.argv) > 1 else default_library()
media = Path(sys.argv[2]) if len(sys.argv) > 2 else here / "output" / "test-media"

EVENT_NONE, EVENT_LOG_MESSAGE, EVENT_START_FILE, EVENT_END_FILE, EVENT_FILE_LOADED = 0, 2, 6, 7, 8
END_FILE_REASONS = {0: "eof", 2: "stop", 3: "quit", 4: "error", 5: "redirect"}


class Event(ctypes.Structure):
    _fields_ = [("event_id", c_int), ("error", c_int), ("reply_userdata", c_uint64), ("data", c_void_p)]


class StartFile(ctypes.Structure):
    _fields_ = [("playlist_entry_id", c_int64)]


class EndFile(ctypes.Structure):
    _fields_ = [("reason", c_int), ("error", c_int), ("playlist_entry_id", c_int64)]


class LogMessage(ctypes.Structure):
    _fields_ = [("prefix", c_char_p), ("level", c_char_p), ("text", c_char_p), ("log_level", c_int)]


class RangeHandler(http.server.SimpleHTTPRequestHandler):
    """Serves files with single-range support, so mpv can seek in MP4s whose index sits at the end."""

    def log_message(self, *args):
        pass

    def send_head(self):
        path = Path(self.translate_path(self.path))
        header = self.headers.get("Range", "")
        if not path.is_file() or not header.startswith("bytes="):
            return super().send_head()
        size = path.stat().st_size
        first, _, last = header[len("bytes="):].partition("-")
        start = int(first) if first else size - int(last)
        end = int(last) if first and last else size - 1
        f = open(path, "rb")
        f.seek(start)
        self.send_response(206)
        self.send_header("Content-Type", self.guess_type(str(path)))
        self.send_header("Content-Range", f"bytes {start}-{end}/{size}")
        self.send_header("Content-Length", str(end - start + 1))
        self.send_header("Accept-Ranges", "bytes")
        self.end_headers()
        return f


def serve(directory, tls=None):
    """Serves the directory on a free local port, over HTTPS with (cert, key); returns the base URL."""
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(RangeHandler, directory=str(directory)))
    server.handle_error = lambda *args: None  # the refused handshakes are expected
    scheme = "http"
    if tls:
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        context.load_cert_chain(*tls)
        server.socket = context.wrap_socket(server.socket, server_side=True)
        scheme = "https"
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return f"{scheme}://127.0.0.1:{server.server_address[1]}"


def load(path):
    mpv = ctypes.CDLL(str(path))
    mpv.mpv_create.restype = c_void_p
    mpv.mpv_set_option_string.argtypes = [c_void_p, c_char_p, c_char_p]
    mpv.mpv_initialize.argtypes = [c_void_p]
    mpv.mpv_request_log_messages.argtypes = [c_void_p, c_char_p]
    mpv.mpv_command.argtypes = [c_void_p, POINTER(c_char_p)]
    mpv.mpv_wait_event.argtypes = [c_void_p, c_double]
    mpv.mpv_wait_event.restype = POINTER(Event)
    mpv.mpv_set_property_string.argtypes = [c_void_p, c_char_p, c_char_p]
    mpv.mpv_get_property_string.argtypes = [c_void_p, c_char_p]
    mpv.mpv_get_property_string.restype = c_void_p
    mpv.mpv_free.argtypes = [c_void_p]
    mpv.mpv_error_string.argtypes = [c_int]
    mpv.mpv_error_string.restype = c_char_p
    mpv.mpv_terminate_destroy.argtypes = [c_void_p]
    return mpv


def prop(mpv, ctx, name):
    p = mpv.mpv_get_property_string(ctx, name.encode())
    if not p:
        return None
    value = ctypes.string_at(p).decode()
    mpv.mpv_free(p)
    return value


def play(mpv, ctx, url):
    """Returns (ok, codec or error)."""
    # Loaded paused: untimed playback of a short file can be over before FILE_LOADED is handled here, and the codec
    # can't be read from a file that has already ended. Unpaused once the codec is read.
    mpv.mpv_set_property_string(ctx, b"pause", b"yes")
    args = (c_char_p * 4)(b"loadfile", url.encode(), b"replace", None)
    if (status := mpv.mpv_command(ctx, args)) < 0:
        return False, mpv.mpv_error_string(status).decode()
    # The previous file's events can still be queued, so only this playlist entry's count: "replace" leaves it the
    # only entry. FILE_LOADED carries no id, so it counts once this entry's START_FILE has been seen.
    entry = int(prop(mpv, ctx, "playlist/0/id"))
    started, codec, errors = False, None, []
    while True:
        ev = mpv.mpv_wait_event(ctx, 20).contents
        if ev.event_id == EVENT_NONE:
            return False, "timed out"
        if ev.event_id == EVENT_LOG_MESSAGE:
            log = ctypes.cast(ev.data, POINTER(LogMessage)).contents
            errors.append(f"[{log.prefix.decode()}] {log.text.decode().strip()}")
        elif ev.event_id == EVENT_START_FILE:
            started = ctypes.cast(ev.data, POINTER(StartFile)).contents.playlist_entry_id == entry
        elif ev.event_id == EVENT_FILE_LOADED and started:
            codec = prop(mpv, ctx, "audio-codec-name")
            mpv.mpv_set_property_string(ctx, b"pause", b"no")
        elif ev.event_id == EVENT_END_FILE:
            end = ctypes.cast(ev.data, POINTER(EndFile)).contents
            if end.playlist_entry_id != entry:
                continue
            if end.reason == 0 and codec:
                return True, codec
            reason = END_FILE_REASONS.get(end.reason, str(end.reason))
            detail = mpv.mpv_error_string(end.error).decode() if end.reason == 4 else "no audio track"
            log = "".join(f"\n      {line}" for line in errors[-15:])
            return False, f"{reason}: {detail}{log}"


def main():
    tls = media / "tls"
    if not dll_path.is_file() or not media.is_dir() or not (tls / "ca.pem").is_file():
        print(f"Need {dll_path} and {media} (with tls/); run build.sh and make-test-media.sh first.")
        return 1
    print(f"{dll_path} ({dll_path.stat().st_size / 1024 / 1024:.1f} MiB)")

    http_base = serve(media)
    https_base = serve(media, (tls / "server.pem", tls / "server.key"))

    mpv = load(dll_path)
    ctx = mpv.mpv_create()
    for name, value in [("ao", "null"), ("ao-null-untimed", "yes"), ("vo", "null"), ("vid", "no"),
                        ("audio-display", "no"), ("idle", "yes"), ("config", "no"), ("load-scripts", "no"),
                        ("ytdl", "no"), ("terminal", "no"), ("input-default-bindings", "no")]:
        mpv.mpv_set_option_string(ctx, name.encode(), value.encode())
    # Verbose, but only the last lines of a failing case are printed.
    mpv.mpv_request_log_messages(ctx, b"v")
    if (status := mpv.mpv_initialize(ctx)) < 0:
        print(f"mpv_initialize failed: {mpv.mpv_error_string(status).decode()}")
        return 1

    def tls_options(verify, ca_file):
        mpv.mpv_set_property_string(ctx, b"tls-verify", b"yes" if verify else b"no")
        mpv.mpv_set_property_string(ctx, b"tls-ca-file", str(ca_file).encode() if ca_file else b"")

    files = sorted(p for p in media.iterdir() if p.is_file())
    # (label, url, should play, tls-verify, tls-ca-file)
    cases = [(f.name, f.as_uri(), True, True, None) for f in files]
    cases += [(f"http {f.name}", f"{http_base}/{f.name}", True, True, None) for f in files]
    cases.append(("http hls/index.m3u8 (fMP4)", f"{http_base}/hls/index.m3u8", True, True, None))
    system_store_only = sys.platform in ("win32", "darwin")
    trusted = (False, None) if system_store_only else (True, tls / "ca.pem")
    note = " (no check)" if system_store_only else " (test CA)"
    for name in ("flac.flac", "aac.m4a", "hls/index.m3u8"):
        cases.append((f"https {name}{note}", f"{https_base}/{name}", True, *trusted))
    cases.append(("https flac.flac (untrusted)", f"{https_base}/flac.flac", False, True, None))

    failed = 0
    for label, url, should_play, verify, ca_file in cases:
        tls_options(verify, ca_file)
        played, detail = play(mpv, ctx, url)
        passed = played == should_play
        failed += not passed
        if not should_play:
            detail = "refused, as it should be" if passed else f"played an untrusted server: {detail}"
        print(f"  {'ok  ' if passed else 'FAIL'} {label:36} {detail}")

    mpv.mpv_terminate_destroy(ctx)
    print(f"{len(cases) - failed} of {len(cases)} passed")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
