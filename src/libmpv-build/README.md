# libmpv-build

Builds Coral's own audio-only libmpv for Coral.Desktop: `libmpv-2.dll` for Windows and `libmpv.2.dylib` for macOS.
FFmpeg is compiled with only the decoders, demuxers and protocols Coral plays, and mpv with every optional feature
off. Everything is linked statically into the one library that `LibMpv.Candidates()` looks for.

| | |
|---|---|
| Decoders | AAC, ALAC, FLAC, MP1/2/3, Opus, Vorbis, PCM (8–64-bit, both endians, A-law, µ-law) |
| Containers | MP4/M4A, FLAC, MP3, Ogg, WAV, AIFF, ADTS AAC, HLS (fMP4 and TS) |
| Protocols | file, HTTP, HTTPS (the OS's own TLS: SChannel on Windows, SecureTransport on macOS) |
| Audio output | WASAPI on Windows, CoreAudio on macOS (and mpv's built-in null output) |

These cover the formats the server indexes (`src/Coral.Services/Indexer/DirectoryScanner.cs`): originals streamed
over HTTP(S) or played from downloads, plus the AAC over HLS fMP4 the lower streaming qualities use. A new format
in the indexer needs its decoder and demuxer added to the lists at the top of `build.sh`.

## Building

### Windows

Needs Docker. The toolchain is Ubuntu's own MinGW-w64 cross compiler, as mpv's CI uses. From this directory:

```bash
docker build -t coral-libmpv .
docker run --rm -v coral-libmpv-work:/work -v "$PWD:/build" -e WORK=/work coral-libmpv bash /build/build.sh win-x64
```

On Windows in Git Bash, prefix `docker run` with `MSYS_NO_PATHCONV=1` and use `C:/Projects/Coral/src/libmpv-build`
instead of `$PWD`. The `coral-libmpv-work` volume keeps sources and finished dependencies between runs, so a rerun
only rebuilds mpv. Delete the volume after changing FFmpeg's component lists or a version in `versions.sh`.

The output lands in `output/win-x64/`: `libmpv-2.dll`, `licenses/`, and `BUILDINFO.txt` with the exact source
commits and FFmpeg components. To try it in the app, copy the DLL next to `Coral.Desktop.exe` or point
`CORAL_LIBMPV` at it.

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

`make-test-media.sh` needs an `ffmpeg` with libmp3lame, libvorbis and libopus: the Docker image has one, and so
does Homebrew's. `verify.py` loads the library and plays every sample silently, from disk and over HTTP with range
requests, plus an HLS fMP4 stream, and fails if anything doesn't decode. The `libmpv` GitHub workflow runs both on
every change here.

## Licensing

The library is LGPL (mpv with `-Dgpl=false`, FFmpeg without `--enable-gpl`). Coral loads it at runtime and never links
it in, so it stays a separate, replaceable library, which the LGPL requires. Ship `licenses/` alongside it, and
keep the sources at the commits in `BUILDINFO.txt` available.

## Updating

Bump a tag in `versions.sh`, rebuild with a fresh work volume, and run `verify.py`. mpv also requires libplacebo
and libass (with freetype, fribidi and harfbuzz) even for audio, so they're built in with as little as they allow.
