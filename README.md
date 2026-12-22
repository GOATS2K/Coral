<p align="center">
  <img src="src/clients/Coral.Web/public/logo.png" alt="Coral logo" width="160">
</p>

<h1 align="center">Coral</h1>

<p align="center">Stream your own music collection to your browser, computer and iPhone.</p>

Coral is a free, open source music streaming platform. Its goal is to help you rediscover your music collection. Point
Coral to your library and listen to it everywhere.

## What Coral can do

### Rediscover your collection

Coral listens to every track in your library and recommends music based on how it sounds, using
[Essentia's](https://essentia.upf.edu/) machine learning models. Start a radio from any track, find music that fits a
playlist, or let Coral choose what plays when your queue ends. It learns what you like from how you listen to its
recommendations.

All of this runs on your own hardware, and your listening history stays there.

### Know your tracks

Coral works out the key, BPM and mood of your music. Use them to plan a DJ set or to build a playlist that flows.

### Listen in native apps

The desktop and iOS apps are native and powered by [mpv](https://mpv.io/). They support the vast majority of audio
codecs and play lossless albums without gaps. Download music to listen offline, or let Coral convert it to AAC while you
listen when your connection is poor.

The desktop app has a full Coral server inside, so you can start with one app and one music folder.

### Turn your devices into a jukebox

With **Play on**, every device can control the others. Start an album on your computer, continue on your phone, or use
your phone as the remote.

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

Download the file for your system from [Releases](https://github.com/GOATS2K/Coral/releases).

On **Windows** (x64), unzip the file and open `Coral.Desktop.exe`. The app is not signed yet, so Windows shows a warning
the first time. Select **More info**, then **Run anyway**.

On **macOS** (Apple silicon), unzip the file, move Coral to Applications and open it.

On **Linux** (x64), make the AppImage executable with `chmod +x`, then open it.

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

Open `http://localhost:5000` on the same machine, create the admin account and add `/music` as your music folder.

Keep `/config` and `/data` on volumes. They hold your settings, accounts, playlists and history. Without them, you start
from zero when you update.

The `latest` image is built from the newest code on the `main` branch.

### Server without Docker

Install [FFmpeg](https://ffmpeg.org/) and make sure `ffmpeg` and `ffprobe` are on your PATH. Then unzip the server from
[Releases](https://github.com/GOATS2K/Coral/releases), start `Coral.Api` and open `http://localhost:5000`.

### Connect from other devices

Open the server's address in a browser, for example `http://192.168.1.20:5000`. In the desktop and iOS apps, enter the
same address when you connect.

This works on your local network and over [Tailscale](https://tailscale.com/). To use the web app from the internet, the
server needs an HTTPS address. Put a reverse proxy such as [Caddy](https://caddyserver.com/) in front of Coral. The proxy
must send the `X-Forwarded-Proto` and `X-Forwarded-For` headers. Caddy does this by default.

Devices on your local network or Tailscale can sign in as the server's owner without a password. If you share your
network with others, turn this off: set `LocalNetworkSignIn` to `false` under `Auth` in `config.json`, then restart
Coral.

## How it works

The server scans your music folders. It reads the tags and covers and saves them in a SQLite database. It does not
change your music files.

It then analyses the sound of each track. Machine learning models from Essentia turn each track into a list of numbers,
and tracks that sound alike get similar numbers. Coral saves them in a DuckDB database and compares them to make
recommendations.

The apps get your library from the server and stream your music from it. When you pick a lower quality, the server
converts the track with FFmpeg while you listen.

The analysis runs on your own machine. Coral downloads the models (about 22 MB) the first time. A large library can take
a while, and you can play music while it runs. It can be faster on a recent NVIDIA graphics card (you turn this on in
**Settings › Sound analysis**) or on a Mac with Apple silicon.

Once a day, the server asks GitHub if there is a new version. To turn this off, set `Enabled` to `false` under
`UpdateCheck` in `config.json`.

## Build from source

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download), [Bun](https://bun.sh/) and
[FFmpeg](https://ffmpeg.org/), with `ffmpeg` and `ffprobe` on your PATH.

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
