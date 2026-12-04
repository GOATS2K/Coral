# libmpv-build

Builds Coral's own audio-only libmpv for Coral.Desktop: `libmpv-2.dll` for Windows and `libmpv.2.dylib` for macOS.
FFmpeg is compiled with only the decoders, demuxers and protocols Coral plays, and mpv with every optional feature
off. Everything is linked statically into the one library that `LibMpv.Candidates()` looks for.

| | |
|---|---|
| Decoders | AAC, ALAC, FLAC, MP1/2/3, Opus, Vorbis, PCM (8–64-bit, both endians, A-law, µ-law) |
| Containers | MP4/M4A, FLAC, MP3, Ogg, WAV, AIFF, ADTS AAC, HLS (fMP4 and TS) |
| Protocols | file, HTTP, HTTPS: the OS's own TLS on Windows (SChannel) and macOS (SecureTransport), mbedTLS on Linux. Also UDP, which FFmpeg's TLS code needs |
| Audio output | WASAPI on Windows, CoreAudio on macOS, ALSA and PulseAudio (which covers PipeWire) on Linux, and mpv's null output |

These cover the formats the server indexes (`src/Coral.Services/Indexer/DirectoryScanner.cs`): originals streamed
over HTTP(S) or played from downloads, plus the AAC over HLS fMP4 the lower streaming qualities use. A new format
in the indexer needs its decoder and demuxer added to the lists at the top of `build.sh`.

## Building

### Windows

Needs Docker. The toolchain is Ubuntu's own MinGW-w64 cross compiler, as mpv's CI uses. From this directory:

```bash
docker build -f Dockerfile.windows -t coral-libmpv .
docker run --rm -v coral-libmpv-work:/work -v "$PWD:/build" -e WORK=/work coral-libmpv bash /build/build.sh win-x64
```

On Windows in Git Bash, prefix `docker run` with `MSYS_NO_PATHCONV=1` and use `C:/Projects/Coral/src/libmpv-build`
instead of `$PWD`. The `coral-libmpv-work` volume keeps sources and finished dependencies between runs, so a rerun
only rebuilds mpv. Delete the volume after changing FFmpeg's component lists or a version in `versions.sh`.

The output lands in `output/win-x64/`: `libmpv-2.dll`, `licenses/`, and `BUILDINFO.txt` with the exact source
commits and FFmpeg components. To try it in the app, copy the DLL next to `Coral.Desktop.exe` or point
`CORAL_LIBMPV` at it.

### Linux

Also Docker, but native: build `linux-x64` on an x86-64 machine and `linux-arm64` on an arm64 one (the CI uses
GitHub's arm64 runners).

```bash
docker build -f Dockerfile.linux -t coral-libmpv-linux .
docker run --rm -v coral-libmpv-work:/work -v "$PWD:/build" -e WORK=/work coral-libmpv-linux bash /build/build.sh linux-x64
```

This gives `output/linux-*/libmpv.so.2`. It's built against Ubuntu 22.04, so it runs on glibc 2.35 or newer
(distros from 2022 on), and needs only glibc, ALSA (`libasound.so.2`) and PulseAudio (`libpulse.so.0`, which
PipeWire desktops provide through pipewire-pulse); the C++ runtime is linked in.

HTTPS uses a bundled mbedTLS, which doesn't read the system's certificate store. mpv checks certificates by
default, so the app has to point `tls-ca-file` at the distro's CA bundle (for example
`/etc/ssl/certs/ca-certificates.crt` on Debian, Ubuntu and Arch, `/etc/pki/tls/certs/ca-bundle.crt` on Fedora),
or every https stream fails.

### macOS

On a Mac with Xcode and `brew install meson ninja pkgconf nasm` (nasm only for osx-x64). Both architectures build
on Apple Silicon; osx-x64 is cross-compiled with `clang -arch x86_64`. Nothing links Homebrew libraries.

```bash
./build.sh osx-arm64
./build.sh osx-x64
```

This gives `output/osx-*/libmpv.2.dylib`, named `@rpath/libmpv.2.dylib` and ad-hoc signed. In the app bundle it goes
in `Contents/Frameworks/`, where the app's Developer ID signing re-signs it. The oldest macOS it runs on is 13.0;
set `MACOS_MIN` to change that.

## Verifying

```bash
docker run --rm -v "$PWD:/build" coral-libmpv bash /build/make-test-media.sh   # a tone in every format
python verify.py                                                               # this machine's build
arch -x86_64 /usr/bin/python3 verify.py output/osx-x64/libmpv.2.dylib          # osx-x64, under Rosetta
```

`make-test-media.sh` needs `openssl` and an `ffmpeg` with libmp3lame and libopus: the Docker images have both, as
does Homebrew. `verify.py` loads the library and plays every sample silently, from disk and over HTTP with range
requests, plus an HLS fMP4 stream, and fails if anything doesn't decode. It also plays over HTTPS, which has to
work with the test CA from `make-test-media.sh` and fail without it, so certificate checking is on. (On Windows,
SChannel only trusts the system store, so the working case runs with checking off.) The `libmpv` GitHub workflow
runs all of this on every change here.

## Licensing

The library is LGPL (mpv with `-Dgpl=false`, FFmpeg without `--enable-gpl`): LGPLv2.1+ on Windows and macOS, and
LGPLv3 on Linux, because FFmpeg only allows mbedTLS (Apache-2.0) in a version 3 build. Coral loads it at runtime
and never links it in, so it stays a separate, replaceable library, which the LGPL requires. Ship `licenses/`
alongside it, and keep the sources at the commits in `BUILDINFO.txt` available.

## Updating

Bump a tag in `versions.sh`, rebuild with a fresh work volume, and run `verify.py`. mpv also requires libplacebo
and libass (with freetype, fribidi and harfbuzz) even for audio, so they're built in with as little as they allow.
