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
  ghcr.io/goats2k/coral:release
```

Open `http://localhost:5000` on the same machine, create the admin account and add `/music` as your music folder.

Keep `/config` and `/data` on volumes. They hold your settings, accounts, playlists and history.

The `release` image is the newest release, betas included. `latest` has the newest code on `main`, tested or not.

### New music doesn't show up right away

Coral watches your music folders for changes. Linux limits how much can be watched, and all your containers can share
the limits. On a NAS they are often low. When one is used up, Coral checks for new and removed files every minute
instead, and finds other changes, such as edited tags, in its hourly scan. Its log then says that the limit on `inotify
instances` or `inotify watches` has been reached. To see every change right away, raise both limits on the machine that
runs Docker, then restart Coral:

```bash
sudo sysctl fs.inotify.max_user_instances=1024 fs.inotify.max_user_watches=524288
```

This lasts until the machine restarts. To keep it, put both settings in `/etc/sysctl.d/99-inotify.conf`, one on each
line. On a NAS, run the command as a startup task instead.

## With the server download

Download the zip for your system from [Releases](https://github.com/GOATS2K/Coral/releases). There are zips for Windows
(x64), Linux (x64 and arm64) and macOS (Intel and Apple silicon). Unzip it, start `Coral.Api` (`Coral.Api.exe` on
Windows) and open `http://localhost:5000`. When it starts, the server prints the address to open on your other
devices, for example `Open Coral on other devices: http://192.168.1.20:5000`.

**On macOS**, sound analysis needs a Mac with Apple silicon.

**On Linux**, the FFmpeg in the zip needs glibc 2.35 or newer, for example Ubuntu 22.04. On an older system, install
FFmpeg yourself and delete `ffmpeg` and `ffprobe` from the server's folder. Coral then uses the ones on your PATH. This
also works on the other systems if you want to use your own FFmpeg.

## Address and port

The server download answers on port 5000 on all of its networks. Only devices on your local network and Tailscale can
connect. To change this, edit `Listen` in `config.json`, then restart Coral. The file is in `%APPDATA%\Coral` on
Windows and in `~/.config/Coral` on Linux and macOS.

```json
"Listen": {
  "Address": "0.0.0.0",
  "Port": 5000,
  "LocalNetworkOnly": true
}
```

`Address` is an IP address:

- `0.0.0.0` answers on every IPv4 address of this computer, and on localhost.
- `127.0.0.1` answers only on this computer. Use it when a reverse proxy runs on the same computer.
- An IP address of this computer, for example `192.168.1.20`, answers only on that address.

With `LocalNetworkOnly`, only devices on your local network and Tailscale can connect. Set it to `false` to let devices
on any network connect.

The `--urls` option and the `ASPNETCORE_URLS` variable win over `Listen`, for example
`Coral.Api --urls "http://*:5000"`. With them, devices on any network can connect. The Docker image sets
`ASPNETCORE_URLS`, and its port is the one you give `docker run`.

## Connect from other devices

Open the server's address in a browser, for example `http://192.168.1.20:5000`. The server prints its addresses when it
starts. In the desktop and iOS apps, enter the same address when you connect.

This works on your local network and over [Tailscale](https://tailscale.com/). To use the web app from the internet, the
server needs an HTTPS address. Put a reverse proxy such as [Caddy](https://caddyserver.com/) in front of Coral. The proxy
must send the `X-Forwarded-Proto` and `X-Forwarded-For` headers. Caddy does this by default. Coral needs `X-Forwarded-For` to tell people on the
internet from people at home. If your proxy can't send it, set `LocalNetworkSignIn` to `false` (see below), or anyone who
finds the address can sign in as you.

If another device can't open Coral, check the firewall on the server's computer:

- **Windows** asks the first time Coral starts. Pick "Private networks" and select "Allow access". This needs an
  administrator. If you select "Cancel", Windows blocks Coral. The server then prints a PowerShell command that allows
  it. Run that command in PowerShell as administrator. It also removes every other rule that blocks this copy of Coral,
  also one you made yourself. On a network set to Public, other devices can't connect. Set the
  network to Private in Settings › Network & internet.
- **macOS** has its firewall off by default. If it is on, allow `Coral.Api` when macOS asks, or add it in System
  Settings › Network › Firewall › Options.
- **Linux** with ufw: `sudo ufw allow 5000/tcp`. With firewalld:
  `sudo firewall-cmd --permanent --add-port=5000/tcp` and then `sudo firewall-cmd --reload`.

A VPN on the phone or on the server's computer can block your local network. Turn on its local network setting. In
Mullvad, this is "Local network sharing".

Devices on your local network or Tailscale can use passwordless sign-in as the server's owner. If you share your
network with others, turn this off: set `LocalNetworkSignIn` to `false` under `Auth` in `config.json`, then restart
Coral. Before the first account exists, anyone on your network who opens Coral can create it. Create your account
when you first start the server.

## Share a server

Every account can play all the music on the server. Only admins can see the server's folders, add music folders and change
the server's settings.

## Share an album

An admin can share one album with a link: "Share album" in the album's menu. Anyone with the link can play that album
without an account. Settings › Shared links lists the links and disables them.

Without "Allow downloads", visitors hear lossless music as AAC at 320 kbps. Coral makes these files in advance in its
`Transcodes` folder and deletes them when no link needs them.

The link starts with the address you have open. A link you copy at `http://192.168.1.20:5000` works only on your
network. To share with people outside it, open Coral at its HTTPS address (see "Connect from other devices") and copy
the link there. A reverse proxy that asks for its own password must let `/share`, `/api/shared` and the web app's own
files (`/assets`, `/logo.png`) through.

## Last.fm

Each user connects their own Last.fm account in Settings. A server built from source, and the Docker image `:latest`,
have no Last.fm key, so Settings doesn't show it. Make a key at <https://www.last.fm/api/account/create>, put it in
`config.json` (with Docker: `/config/config.json`), then restart Coral:

```json
"LastFm": {
  "ApiKey": "...",
  "SharedSecret": "..."
}
```

Or set the variables `CORAL_LastFm__ApiKey` and `CORAL_LastFm__SharedSecret`. This key wins over the one in a release.

## Update check

Once a day, the server asks GitHub if there is a new version. To turn this off, set `Enabled` to `false` under
`UpdateCheck` in `config.json`.
