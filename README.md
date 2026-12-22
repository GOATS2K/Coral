<p align="center">
  <img src="src/clients/Coral.Web/public/logo.png" alt="Coral logo" width="160">
</p>

<h1 align="center">Coral</h1>

<p align="center">Stream your own music collection to your browser, computer and iPhone.</p>

Coral is a free, open source music streaming platform. Its goal is to help you rediscover your music collection. Point
Coral to your library and listen to it everywhere.

## What Coral can do

**Play your music**
- Plays FLAC, ALAC, MP3, AAC (M4A), Ogg, Opus, WAV and AIFF files.
- Plays albums without gaps between tracks. In the web app, this works for lossless files at original quality.
- Streams the original file, or a smaller version at 128 to 320 kbps to save data.
- Moves playback between your devices. Start on your computer and continue on your phone with **Play on**.

**Find something to play**
- Listens to each track and finds others that sound alike.
- Uses this for track radio, playlist suggestions and what plays when your queue ends.
- Learns from what you listen to and what you skip.
- Shows the key, BPM and mood of each track.

**Keep your library in order**
- Finds new and changed files on its own.
- Has playlists, favourites and listening history.
- Merges artists that are spelled in different ways.

**Listen offline**
- The desktop and iOS apps can download tracks, albums, artists and playlists.

## Get Coral

Coral 2.0 is in beta. Older releases (0.2.1 and below) are from 2023 and are very different from what is described here.

| | Where to get it |
|---|---|
| **Desktop app** for Windows, macOS and Linux | [Releases](https://github.com/GOATS2K/Coral/releases) |
| **Server** with the web app | [Docker image](https://github.com/GOATS2K/Coral/pkgs/container/coral), or a zip from [Releases](https://github.com/GOATS2K/Coral/releases) |
| **iOS app** for iPhone, iOS 26.1 or newer | [Build it with Xcode](src/clients/Coral.iOS/README.md) |

Do you only listen on one computer? Get the desktop app. It has its own server built in.
Do you want to listen on several devices? Run the server, then connect the apps to it.

### Desktop app

Download the file for your system:

- **Windows** (x64): unzip the file and open `Coral.Desktop.exe`. The app is not signed yet, so Windows shows a warning
  the first time. Select **More info**, then **Run anyway**.
- **macOS** (Apple silicon): unzip the file, move Coral to Applications and open it.
- **Linux** (x64): make the AppImage executable with `chmod +x`, then open it.

On first start, pick **Use this computer** and choose your music folder. To use a server you already have, pick
**Connect to a server**.

### Server with Docker

The image works on x64 and ARM64 machines, including the Raspberry Pi 4 and 5 with a 64-bit system.

```bash
docker run -d --name coral \
  -p 5000:5000 \
  -v coral-config:/config \
  -v coral-data:/data \
  -v /path/to/your/music:/music:ro \
  --restart unless-stopped \
  ghcr.io/goats2k/coral:latest
```

1. Open `http://localhost:5000` on the same machine.
2. Create the admin account.
3. Add `/music` as your music folder.

Keep `/config` and `/data` on volumes. They hold your settings, accounts, playlists and history. Without them, you start
from zero when you update.

The `latest` image is built from the newest code on the `main` branch.

### Server without Docker

Install [FFmpeg](https://ffmpeg.org/) and make sure `ffmpeg` and `ffprobe` are on your PATH. Then unzip the server from
[Releases](https://github.com/GOATS2K/Coral/releases), start `Coral.Api` and open `http://localhost:5000`.

### Connect from other devices

- **Web app**: open the server's address in a browser, for example `http://192.168.1.20:5000`.
- **Desktop and iOS apps**: enter the same address when you connect.

This works on your local network and over [Tailscale](https://tailscale.com/). To use the web app from the internet, the
server needs an HTTPS address. Put a reverse proxy such as [Caddy](https://caddyserver.com/) in front of Coral. The proxy
must send the `X-Forwarded-Proto` and `X-Forwarded-For` headers. Caddy does this by default.

Devices on your local network or Tailscale can sign in as the server's owner without a password. If you share your
network with others, turn this off: set `LocalNetworkSignIn` to `false` under `Auth` in `config.json`, then restart
Coral.

## How it works

1. **The server scans your music folders.** It reads the tags and covers and saves them in a SQLite database. It does
   not change your music files.
2. **It analyses the sound of each track.** Machine learning models from [Essentia](https://essentia.upf.edu/) turn each
   track into a list of numbers. Tracks that sound alike get similar numbers. Coral saves them in a DuckDB database and
   compares them to make recommendations.
3. **The apps connect to the server.** They get your library and stream your music from it. When you pick a lower
   quality, the server converts the track with FFmpeg while you listen.

The analysis runs on your own machine. Coral downloads the models (about 22 MB) the first time. A large library can take
a while, and you can play music while it runs. It can be faster on a recent NVIDIA graphics card (you turn this on in
**Settings › Sound analysis**) or on a Mac with Apple silicon.

Once a day, the server asks GitHub if there is a new version. To turn this off, set `Enabled` to `false` under
`UpdateCheck` in `config.json`.

## Build from source

You need:
- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- [Bun](https://bun.sh/)
- [FFmpeg](https://ffmpeg.org/), with `ffmpeg` and `ffprobe` on your PATH

**Server and web app**

```bash
cd src/clients/Coral.Web
bun install
cd ../../..
dotnet run --project src/server/Coral.Api
```

The server runs on port 5031. It also starts the web app at `http://localhost:5173`.

**Desktop app**

```bash
dotnet run --project src/clients/Coral.Desktop
```

The desktop app plays music with libmpv. On macOS, install it with `brew install mpv`. On Linux, install your system's
libmpv package. On Windows, [build Coral's own version](src/tools/libmpv-build/README.md).

**iOS app**: see [its README](src/clients/Coral.iOS/README.md).

**Tests**

```bash
dotnet test
```

### Where things are

| Folder | What it has |
|---|---|
| `src/server` | The server and its API |
| `src/lib` | The library scanner, recommendations, sound analysis, audio conversion and databases |
| `src/clients` | The web, desktop and iOS apps |
| `src/tools` | Tools for building libmpv and the sound analysis models |
| `docs` | Design rules, plans and [how versions work](docs/versioning.md) |

## Licence

Coral's code uses the [Apache License 2.0](LICENSE). The sound analysis models have their own licence,
[CC BY-NC-SA 4.0](src/tools/embedding-model/LICENSE.md), which does not allow commercial use.
