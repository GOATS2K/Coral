"""Checks one unpacked server zip, or the server in the Docker image (check-image.sh), with no .NET and no ffmpeg on PATH.

    python3 -I check-server.py <server folder> <tests/Content> <test media> [--analysis run|unavailable]
                            [--lastfm yes|no]

1. Coral.Api, ffmpeg and ffprobe are executable (Linux, macOS), as the zip has them.
2. Every ffmpeg and ffprobe command line of the server, with the zip's own programs, on each file of the test media
   (src/tools/libmpv-build/make-test-media.sh: one file of each type the indexer reads).
3. The server on an empty data folder and a PATH with no ffmpeg, so only its own programs can run: it scans a copy of the test
   music, serves the web app and a track, transcodes to AAC (HLS and a file), and analyses sound. With
   --analysis unavailable (osx-x64: ONNX Runtime has no library there), it says that sound analysis is not available.
   With --lastfm: a zip with Coral's Last.fm key offers to connect, one without doesn't.
   The single-file Coral.Api unpacks nothing (DOTNET_BUNDLE_EXTRACT_BASE_DIR stays empty): every library that loads is
   a file of the zip, which the macOS release signs.
One line per step; exit code 0 when all pass. The server's log is printed when a step fails.
"""

import argparse
import json
import os
import shutil
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

WINDOWS = sys.platform == "win32"
MACOS = sys.platform == "darwin"
EXE = ".exe" if WINDOWS else ""


class CheckFailed(Exception):
    pass


def run(args, cwd=None, stdin=None, what=None):
    """Runs one program; its stdout as bytes. Fails with its stderr."""
    result = subprocess.run([str(a) for a in args], cwd=cwd, input=stdin, capture_output=True, timeout=120)
    if result.returncode != 0:
        raise CheckFailed(f"{what or Path(args[0]).name} exited with {result.returncode}: "
                          f"{result.stderr.decode(errors='replace').strip()[-2000:]}")
    return result.stdout


def check_bits(folder):
    if WINDOWS:
        return
    for name in ("Coral.Api", "ffmpeg", "ffprobe"):
        if not os.access(folder / name, os.X_OK):
            raise CheckFailed(f"{name} is not executable after unzip.")
    print("Executable: Coral.Api, ffmpeg, ffprobe")


# DeliveryResolver's codecs that each HLS segment type carries as they are (remuxed, never re-encoded).
FMP4_CODECS = {"flac", "alac", "aac", "mp3", "opus"}
TS_CODECS = {"aac", "mp3"}


def normalize(codec):
    """DeliveryResolver.NormalizeCodec: ffprobe's codec name as the server's codec token."""
    codec = codec.lower()
    if codec.startswith("pcm_"):
        return "pcm"
    if codec.startswith("dsd_") or codec == "dst":
        return "dsd"
    if codec in ("wmav1", "wmav2", "wmapro", "wmavoice"):
        return "wma"
    return codec


def check_commands(folder, media, work):
    """The server's own command lines (Coral.Encoders, Coral.Inference's AudioDecoder, Helpers/Ffprobe)."""
    ffmpeg, ffprobe = folder / f"ffmpeg{EXE}", folder / f"ffprobe{EXE}"
    aac = "aac_at" if MACOS else "aac"  # AudioToolboxAac on macOS, FfmpegAac elsewhere
    files = sorted(p for p in media.iterdir() if p.is_file())
    if sys.platform == "linux":
        files += sorted((media / "linux").iterdir())  # what only the Linux programs read
    if not files:
        raise CheckFailed(f"{media} has no test media.")
    hls = ["-f", "hls", "-hls_time", "5", "-hls_playlist_type", "event"]
    fmp4 = hls + ["-hls_segment_type", "fmp4", "-hls_fmp4_init_filename", "init.mp4"]
    ts = hls + ["-hls_segment_type", "mpegts"]

    # Coral.Configuration's FfmpegInput.AudioFilesOnly
    whitelist = ["-format_whitelist", "flac,mp3,wav,aiff,mov,ogg,wv,ape,asf,dsf,iff,matroska,aac,w64"]

    def probe(path):
        info = json.loads(run([ffprobe, "-v", "quiet", "-print_format", "json", "-show_format", "-show_streams",
                               *whitelist, path]))
        audio = [s for s in info.get("streams", []) if s.get("codec_type") == "audio"]
        if not audio:
            raise CheckFailed(f"ffprobe found no audio in {path.name}.")
        return audio[0]["codec_name"]

    def encode(source, out, codec_args, extra):
        out.parent.mkdir(parents=True, exist_ok=True)
        run([ffmpeg, "-hide_banner", "-loglevel", "error", *whitelist, "-i", source, "-map", "0:a:0", *codec_args,
             *extra, out.name], cwd=out.parent, what=f"ffmpeg ({' '.join(codec_args)}) on {source.name}")
        if not out.exists() or out.stat().st_size == 0:
            raise CheckFailed(f"ffmpeg wrote no {out.name} for {source.name}.")
        return out

    for source in files:
        codec = normalize(probe(source))
        out = work / "commands" / source.name.replace(".", "-")
        # Sound analysis (AudioDecoder): 32-bit float WAV on stdout.
        wav = run([ffmpeg, "-v", "error", "-nostdin", "-threads", "1", *whitelist, "-i", source, "-map", "0:a:0",
                   "-af", "aformat=sample_fmts=flt:channel_layouts=mono|stereo", "-c:a", "pcm_f32le", "-f", "wav", "-"],
                  what=f"the analysis decode of {source.name}")
        if wav[:4] != b"RIFF" or len(wav) < 1000:
            raise CheckFailed(f"The analysis decode of {source.name} gave no WAV.")
        # FfmpegEncoder: DSD comes down to 88.2 kHz for FLAC and ALAC, 44.1 kHz for AAC.
        lossless_rate = ["-ar", "88200"] if codec == "dsd" else []
        aac_rate = ["-ar", "44100"] if codec == "dsd" else []
        flac = ["-c:a", "flac", *lossless_rate]
        alac = ["-c:a", "alac", *lossless_rate]
        to_aac = ["-c:a", aac, "-b:a", "256k", *aac_rate]
        probe(encode(source, out / "flac.flac", flac, ["-y"]))
        probe(encode(source, out / "alac.m4a", alac, ["-y"]))
        probe(encode(source, out / "aac.m4a", to_aac, ["-y"]))
        # Convert (Mp3, Aiff, Wav), with FfmpegEncoder's arguments for a conversion.
        bare = ["-map_metadata", "-1", "-map_chapters", "-1", "-y"]
        probe(encode(source, out / "v0.mp3", ["-c:a", "libmp3lame", "-q:a", "0", *aac_rate], ["-id3v2_version", "3", *bare]))
        probe(encode(source, out / "s24.aiff", ["-c:a", "pcm_s24be", *lossless_rate], ["-write_id3v2", "1", "-id3v2_version", "3", *bare]))
        probe(encode(source, out / "s16.wav", ["-c:a", "pcm_s16le", *lossless_rate], bare))
        encode(source, out / "aac-fmp4" / "index.m3u8", to_aac, fmp4)
        encode(source, out / "aac-ts" / "index.m3u8", to_aac, ts)
        encode(source, out / "flac-fmp4" / "index.m3u8", flac, fmp4)
        encode(source, out / "alac-fmp4" / "index.m3u8", alac, fmp4)
        # Remux (RemuxFFmpeg): a codec HLS carries as it is goes into the playlist unchanged; raw ADTS AAC gets
        # aac_adtstoasc. Other codecs are never remuxed (DeliveryResolver).
        copy = ["-c:a", "copy"] + (["-bsf:a", "aac_adtstoasc"] if source.suffix == ".aac" else [])
        if codec in FMP4_CODECS:
            encode(source, out / "remux-fmp4" / "index.m3u8", copy, fmp4)
        if codec in TS_CODECS:
            encode(source, out / "remux-ts" / "index.m3u8", copy, ts)
        print(f"Commands: {source.name} ({codec})")

    # The stdin segmenter (HlsSegmenterFromStdin, after qaac on Windows): ADTS AAC from a pipe into HLS.
    adts = run([ffmpeg, "-hide_banner", "-loglevel", "error", "-i", files[0], "-map", "0:a:0", "-c:a", "aac",
                "-b:a", "256k", "-f", "adts", "-"], what="the ADTS encode")
    for kind, args in (("fmp4", ["-bsf:a", "aac_adtstoasc", *fmp4]), ("ts", ts)):
        out = work / "commands" / f"stdin-{kind}"
        out.mkdir(parents=True)
        run([ffmpeg, "-hide_banner", "-loglevel", "error", "-i", "-", "-c:a", "copy", *args, "index.m3u8"],
            cwd=out, stdin=adts, what=f"the stdin segmenter ({kind})")
        if not (out / "index.m3u8").exists():
            raise CheckFailed(f"The stdin segmenter ({kind}) wrote no playlist.")
    print("Commands: HLS from stdin (fmp4, ts)")


def make_music(folder, content, work):
    """A copy of the test music and one 80 s track (sound analysis skips tracks under 60 s)."""
    music = work / "music"
    shutil.copytree(content, music)
    first = sorted(music.rglob("*.flac"))[0]
    long_track = music / "Package check" / "01 - Long tone.flac"
    long_track.parent.mkdir()
    run([folder / f"ffmpeg{EXE}", "-hide_banner", "-loglevel", "error", "-stream_loop", "39", "-i", first,
         "-map", "0:a:0", "-map_metadata", "-1", "-metadata", "title=Long tone", "-metadata", "artist=Coral",
         "-metadata", "album=Package check", "-metadata", "track=1", "-c:a", "flac", long_track],
        what="making the long track")
    return music


def clean_path():
    """System folders only. Fails when ffmpeg or ffprobe is still on it."""
    if WINDOWS:
        root = os.environ.get("SystemRoot", r"C:\Windows")
        folders = [rf"{root}\System32", root, rf"{root}\System32\Wbem"]
    else:
        folders = ["/usr/bin", "/bin", "/usr/sbin", "/sbin"]
    path = os.pathsep.join(folders)
    for program in ("ffmpeg", "ffprobe"):
        found = shutil.which(program, path=path)
        if found:
            raise CheckFailed(f"{program} is on the clean PATH ({found}). The check needs a runner without it.")
    return path


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


class Server:
    def __init__(self, folder, work):
        self.port = free_port()
        self.base = f"http://127.0.0.1:{self.port}/"
        self.log_path = work / "server.log"
        data = work / "data"
        data.mkdir()
        env = {k: v for k, v in os.environ.items() if not k.startswith(("CORAL_", "ASPNETCORE_", "DOTNET_"))}
        self.extract = work / "bundle-extract"
        self.extract.mkdir()
        env.update(PATH=clean_path(), CORAL_Paths__Data=str(data), ASPNETCORE_URLS=self.base.rstrip("/"),
                   DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(self.extract))
        self.log = open(self.log_path, "wb")
        self.process = subprocess.Popen([str(folder / f"Coral.Api{EXE}")], cwd=folder, env=env,
                                        stdout=self.log, stderr=subprocess.STDOUT)
        self.token = None

    def request(self, method, path, body=None, raw=False):
        url = urllib.parse.urljoin(self.base, path)
        headers = {"Accept": "application/json"}
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            headers["Content-Type"] = "application/json"
        if self.token:
            headers["Authorization"] = f"Bearer {self.token}"
        request = urllib.request.Request(url, data=data, method=method, headers=headers)
        try:
            with urllib.request.urlopen(request, timeout=120) as response:
                content = response.read()
        except urllib.error.HTTPError as e:
            raise CheckFailed(f"{method} {urllib.parse.urlparse(url).path} answered {e.code}: "
                              f"{e.read().decode(errors='replace')[:500]}")
        if raw:
            return content
        return json.loads(content) if content else None

    def wait_started(self, timeout=120):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            if self.process.poll() is not None:
                raise CheckFailed(f"Coral.Api exited with {self.process.returncode}.")
            try:
                return self.request("GET", "api/health", raw=True).decode()
            except (CheckFailed, urllib.error.URLError, ConnectionError, OSError):
                time.sleep(1)
        raise CheckFailed(f"Coral.Api did not answer in {timeout} s.")

    def stop(self):
        if self.process.poll() is None:
            self.process.terminate()
            try:
                self.process.wait(30)
            except subprocess.TimeoutExpired:
                self.process.kill()
        self.log.close()


def wait_for_albums(server, timeout=180):
    deadline = time.monotonic() + timeout
    last = -1
    while True:
        albums = server.request("GET", "api/albums/all")
        folders = server.request("GET", "api/music-folders")
        indexed = folders and all(
            f.get("scan") is None
            or f["scan"]["tracksAdded"] + f["scan"]["tracksUpdated"] + f["scan"]["tracksSkipped"] >= f["scan"]["expectedTracks"]
            for f in folders)
        if indexed and albums and len(albums) == last:
            return albums
        last = len(albums)
        if time.monotonic() > deadline:
            raise CheckFailed(f"The scan did not end in {timeout} s ({len(albums)} albums).")
        time.sleep(1)


def read_hls(server, link):
    playlist_url = urllib.parse.urljoin(server.base, link)
    playlist = server.request("GET", playlist_url, raw=True).decode()
    segments = [l.strip() for l in playlist.splitlines() if l.strip() and not l.startswith("#")]
    if not segments:
        raise CheckFailed("The playlist has no segment.")
    segment = server.request("GET", urllib.parse.urljoin(playlist_url, segments[0]), raw=True)
    if not segment:
        raise CheckFailed("The first segment is empty.")


def check_server(folder, music, work, analysis, lastfm):
    server = Server(folder, work)
    try:
        server.wait_started()
        # PATH has no ffmpeg, so every transcode and analysis below runs the zip's own programs.
        print("Server started")

        login = server.request("POST", "api/auth/register", {
            "username": "check", "password": "check-password-1",
            "device": {"name": "Server check", "type": "Native", "os": "Windows" if WINDOWS else "MacOS" if MACOS else "Linux"},
        })
        server.token = login["accessToken"]
        server.request("POST", "api/music-folders", {"path": str(music)})
        albums = wait_for_albums(server)
        print(f"Scanned {len(albums)} albums")

        page = server.request("GET", "/", raw=True).decode(errors="replace")
        if "<html" not in page.lower():
            raise CheckFailed("/ is not the web app.")
        print("Read the web app")

        if lastfm:
            state = server.request("GET", "api/integrations/lastfm")["state"]
            if state != ("NotConnected" if lastfm == "yes" else "Unavailable"):
                raise CheckFailed(f"Last.fm is {state}, and the zip was built with a key: {lastfm}.")
            print(f"Last.fm: {state}")

        tracks = server.request("GET", "api/tracks")
        track = next((t for t in tracks if t["title"] != "Long tone"), tracks[0])
        original = server.request("GET", f"api/stream/tracks/{track['id']}?delivery=original&quality=original")
        size = len(server.request("GET", original["link"], raw=True))
        print(f"Read {track['title']} ({size} bytes)")

        hls = server.request("GET", f"api/stream/tracks/{track['id']}?delivery=hls:fmp4&quality=aac:256")
        read_hls(server, hls["link"])
        print("Transcoded to AAC (HLS)")
        file = server.request("GET", f"api/stream/tracks/{track['id']}?delivery=original&quality=aac:256")
        size = len(server.request("GET", file["link"], raw=True))
        print(f"Transcoded to AAC (file, {size} bytes)")

        if analysis == "run":
            deadline = time.monotonic() + 600
            while True:
                status = server.request("GET", "api/sound-analysis")
                if status["analysedTracks"] > 0:
                    break
                if not status["analysing"] and status["failedTracks"] > 0:
                    raise CheckFailed(f"Sound analysis failed for {status['failedTracks']} tracks. The log says why.")
                if time.monotonic() > deadline:
                    raise CheckFailed("No track was analysed in 10 minutes.")
                time.sleep(2)
            print("Sound analysis done")
        else:
            health = server.request("GET", "api/health", raw=True).decode()
            if "Sound analysis is not available on this computer." not in health:
                raise CheckFailed(f"/api/health does not say that sound analysis is not available: {health!r}")
            print("Sound analysis: not available, as /api/health says")
        if any(server.extract.iterdir()):
            raise CheckFailed("Coral.Api wrote files to DOTNET_BUNDLE_EXTRACT_BASE_DIR.")
        print("Unpacked nothing")
    except Exception:
        server.stop()
        print("::group::The server's log")
        print(server.log_path.read_text(errors="replace"))
        print("::endgroup::")
        raise
    server.stop()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path)
    parser.add_argument("content", type=Path)
    parser.add_argument("media", type=Path)
    parser.add_argument("--analysis", choices=["run", "unavailable"], default="run")
    parser.add_argument("--lastfm", choices=["yes", "no"])
    args = parser.parse_args()
    # Track titles in any language, also on a Windows console.
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    folder = args.folder.resolve()
    work = Path(tempfile.mkdtemp(prefix="coral-server-check-"))
    try:
        check_bits(folder)
        check_commands(folder, args.media.resolve(), work)
        music = make_music(folder, args.content.resolve(), work)
        check_server(folder, music, work, args.analysis, args.lastfm)
    except CheckFailed as e:
        print(f"Check failed: {e}")
        return 1
    print("Check passed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
