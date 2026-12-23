# Install Coral Desktop

Coral Desktop has everything it needs to play the music on your computer, including a server. Download the file for your
system from [Releases](https://github.com/GOATS2K/Coral/releases).

On first start, pick **Use this computer** and then your music folder.

## Windows

Open `coral-desktop-<version>-windows-x64-setup.exe`. It installs Coral for your user account and adds it to the Start
menu.

There is also a portable version. Unzip `coral-desktop-<version>-windows-x64-portable.zip` and open `Coral.exe`.

Windows shows "Windows protected your PC" the first time. Select **More info**, then **Run anyway**.

## macOS

You need a Mac with Apple silicon. Open the zip in Finder, move Coral to Applications and open it.

## Linux

You need a 64-bit Intel or AMD computer with glibc 2.35 or newer, for example Ubuntu 22.04. The file is an AppImage. Make
it executable, then open it:

```bash
chmod +x coral-desktop-*-linux-x64.AppImage
./coral-desktop-*-linux-x64.AppImage
```

The first time it opens, Coral adds itself to your app list, with its icon. To hide it, delete
`~/.local/share/applications/coral.desktop`: Coral doesn't add it again. To get it back, also delete
`~/.config/Coral Desktop/linux-app-entry` and open the AppImage. If you move the AppImage, open it once from its new
place.

Coral uses these system libraries. Most desktops already have them.

| Library | Debian, Ubuntu | Fedora |
|---|---|---|
| ALSA (`libasound.so.2`) | `libasound2` (`libasound2t64` on Ubuntu 24.04 and newer) | `alsa-lib` |
| PulseAudio client (`libpulse.so.0`), also needed with PipeWire | `libpulse0` | `pulseaudio-libs` |
| fontconfig | `libfontconfig1` | `fontconfig` |
| ICU | `libicu72`, `libicu74` or your release's `libicu` | `libicu` |
| OpenSSL 3 | `libssl3` (`libssl3t64` on Ubuntu 24.04 and newer) | `openssl-libs` |
| FUSE, to open the AppImage | `fuse3` | `fuse3` |

If the AppImage says it cannot mount, install `fuse3` or run it with `--appimage-extract-and-run`.

Keep the AppImage in a folder you can write to, such as `~/Applications`, so Coral can update it.

## Updates

Coral looks for a new version once a day and shows a dot on Settings when it finds one. Open **Settings › Updates** and
select **Download**, then **Restart**. Select **Check now** to look for a new version yourself.

To turn the daily check off, set `Enabled` to `false` under `UpdateCheck` in Coral's `config.json`.
