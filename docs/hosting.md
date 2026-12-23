# Host a Coral server

Run a server when you want to listen on more than one device. If you only listen on one computer, the desktop app has a
server built in.

## With Docker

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

Keep `/config` and `/data` on volumes. They hold your settings, accounts, playlists and history.

The `latest` image is built from the newest code on the `main` branch.

## With the server download

Download the zip for your system from [Releases](https://github.com/GOATS2K/Coral/releases). There are zips for Windows
(x64), Linux (x64 and arm64) and macOS (Intel and Apple silicon). Unzip it, start `Coral.Api` (`Coral.Api.exe` on
Windows) and open `http://localhost:5000`.

**On macOS**, run this once after you unzip it, with the path of the unzipped folder. macOS then lets the server start.

```bash
xattr -dr com.apple.quarantine <folder>
```

Sound analysis needs a Mac with Apple silicon.

**On Linux**, the FFmpeg in the zip needs glibc 2.35 or newer, for example Ubuntu 22.04. On an older system, install
FFmpeg yourself and delete `ffmpeg` and `ffprobe` from the server's folder. Coral then uses the ones on your PATH. This
also works on the other systems if you want to use your own FFmpeg.

## Connect from other devices

Open the server's address in a browser, for example `http://192.168.1.20:5000`. In the desktop and iOS apps, enter the
same address when you connect.

This works on your local network and over [Tailscale](https://tailscale.com/). To use the web app from the internet, the
server needs an HTTPS address. Put a reverse proxy such as [Caddy](https://caddyserver.com/) in front of Coral. The proxy
must send the `X-Forwarded-Proto` and `X-Forwarded-For` headers. Caddy does this by default.

Devices on your local network or Tailscale can use passwordless sign-in as the server's owner. If you share your
network with others, turn this off: set `LocalNetworkSignIn` to `false` under `Auth` in `config.json`, then restart
Coral.

## Share a server

Every account on the server can see the server's folders and add music folders. Give accounts only to people you trust.

## Update check

Once a day, the server asks GitHub if there is a new version. To turn this off, set `Enabled` to `false` under
`UpdateCheck` in `config.json`.
