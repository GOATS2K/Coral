# Coral

A brand new take on a self-hosted music streaming platform.

## Features

- A web client (React + Vite) and a native iOS app
- Gapless audio playback on all platforms
- A recommendation system powered by [Essentia's](https://essentia.upf.edu/) ML models.
- On-demand, on-the-fly audio transcoding

## Coral Desktop

Coral Desktop plays the music on your computer. You need no separate server.
Download the file for your system from the [latest release](https://github.com/GOATS2K/Coral/releases/latest).

- **Windows**: open `coral-desktop-*-windows-x64-setup.exe`. It installs Coral for you, with no administrator
  rights, and adds it to the Start menu. Or unzip `coral-desktop-*-windows-x64-portable.zip` and open `Coral.exe`.
  Windows shows "Windows protected your PC" the first time. The app is not signed yet. Select **More info**, then
  **Run anyway**.
- **macOS** (Apple silicon): open the zip in Finder and move Coral to Applications. Open it.
  A build that Apple has not notarised does not open the first time. macOS says it could not verify Coral. Select
  **Done**, then open **System Settings › Privacy & Security** and select **Open Anyway**.
- **Linux** (x64, glibc 2.35 or newer): the file is an AppImage. Make it executable, then open it:
  `chmod +x coral-desktop-*-linux-x64.AppImage` and `./coral-desktop-*-linux-x64.AppImage`.
  It needs these libraries. Most desktops have them. PipeWire desktops usually have the PulseAudio library too.

  | Library | Debian, Ubuntu | Fedora |
  |---|---|---|
  | ALSA (`libasound.so.2`) | `libasound2` (`libasound2t64` on Ubuntu 24.04 and newer) | `alsa-lib` |
  | PulseAudio client (`libpulse.so.0`), also without a PulseAudio server | `libpulse0` | `pulseaudio-libs` |
  | fontconfig | `libfontconfig1` | `fontconfig` |
  | ICU | `libicu72`, `libicu74` or your release's `libicu` | `libicu` |
  | OpenSSL 3 | `libssl3` (`libssl3t64` on Ubuntu 24.04 and newer) | `openssl-libs` |
  | FUSE, to open the AppImage | `fuse3` | `fuse3` |

  Without FUSE, the AppImage says it cannot mount. Install `fuse3`, or run it with `--appimage-extract-and-run`.
  Keep the AppImage in a folder you can write to, such as `~/Applications`, so Coral can update it.

On first start, pick **Use this computer** and then your music folder.

Coral Desktop looks for updates once a day and shows a dot on Settings when there is one. Open **Settings › Updates**
to check now, download the update and restart Coral. Turn the daily check off with
`"UpdateCheck": { "Enabled": false }` in Coral's `config.json`.

## Coral server

Run Coral on a computer that stays on. Use it from a browser, the iOS app or Coral Desktop.
Download the zip for your system from the [latest release](https://github.com/GOATS2K/Coral/releases/latest).
There are zips for Windows x64, Linux x64 and arm64, and macOS on Intel and Apple silicon.
Unzip it and start `Coral.Api` (`Coral.Api.exe` on Windows).

- The zip has its own ffmpeg and ffprobe. Coral uses them to transcode and to analyse sound.
- To use your own ffmpeg, delete `ffmpeg` and `ffprobe` from the folder. Coral then uses the ones on PATH.
- On Linux, the bundled ffmpeg needs glibc 2.35 or newer. On older systems, delete `ffmpeg` and `ffprobe` from the folder and install your own.
- On macOS, run `xattr -dr com.apple.quarantine <folder>` once after you unzip it. The server is not signed.
- On Intel Macs, sound analysis does not run.

## Run with Docker

```bash
$ docker build -t coral .
$ docker run -d -p 5000:5000 \
    -v coral-config:/config \
    -v coral-data:/data \
    -v /path/to/music:/music:ro \
    coral
```

`/config` holds `config.json`. `/data` holds the databases, the web sign-in keys, artwork and the recommendation
data: keep both on volumes, or updating the image starts a fresh server. The image builds for linux/amd64 and
linux/arm64 (Apple Silicon, Raspberry Pi 4/5), natively for the machine it is built on.

## Build

- .NET 11
- Bun
- make
- ffmpeg
- libmpv

Install frontend dependencies.

```bash
$ cd src/clients/Coral.Web
$ bun install
```

### Backend
You will need to have a C++ toolchain setup to compile the inference program. 

On Windows, you can [install MSVC](https://code.visualstudio.com/docs/cpp/config-msvc#_prerequisites) to do that. 

On Linux, you should be fine with the `build-essential` package.

 On macOS, you'll need `brew` installed.

```bash
$ cd src/inference/Coral.Essentia.Cli
$ make install-deps 
$ make configure
$ make build
$ cd ../Coral.Api
$ dotnet run --
```

### Web

```bash
$ cd src/clients/Coral.Web
$ bun dev
```

Vite proxies `/api` and `/hubs` to the server in `CORAL_API` (default `http://127.0.0.1:5037`). After API changes, run `bun generate-client` to regenerate the typed client from `src/server/Coral.Api/openapi.json`.

### iOS

The native iOS app lives in `src/clients/Coral.iOS`; see its README.
