<p align="center">
  <img src="src/clients/Coral.Web/public/logo.png" alt="Coral logo" width="160">
</p>

<h1 align="center">Coral</h1>

<p align="center">Rediscover your music collection.</p>

<p align="center">
  <img src="https://github.com/user-attachments/assets/e4f492a4-fc44-476e-bbe3-c6e7b05825ad" alt="Coral's desktop app playing an album, with similar albums below it" width="900">
</p>

Coral is a free, open source music streaming platform. Its goal is to help you rediscover your music collection. Point
Coral to your library and listen to it everywhere.

**Want to try it?** Download the [desktop app](https://github.com/GOATS2K/Coral/releases), pick your music folder and
press play.

## Why I made Coral

I have a big music collection and I want it with me everywhere. That used to mean converting every new album by hand and
syncing it to my phone. When I forgot, I logged into my computer from my phone, on public transport, over a sketchy
LTE connection, just to convert an album.

I tried the music servers that were out there, and none of them felt right to me. I'm picky! I wanted an app that looks
good and makes you want to explore your own music. So in 2022, in my final year at university, I started building one.

You can read [the whole story](https://coral.nectarine.sh/story.html) on the website.

## What it's like to use

### Find music you forgot you had

Put on a track you love and start a radio. Coral finds the tracks in your library that sound like it. When your
queue ends, it keeps the music going. When you make a playlist, it suggests what else would fit.

Coral does this by listening to the music itself, with machine learning models from
[Essentia](https://essentia.upf.edu/). It also learns what you like from how you listen to its recommendations. All of
this runs on your own hardware.

### See who did what

"Which tunes did this guy remix again?" "Did he collab with anyone?" Coral lets you know, just from reading your tags.

Open an artist to see their albums, EPs and singles. You also see where they are featured, what they remixed and which
compilations they are on. When a track is called "(feat. Someone)" or "(Someone Remix)", you find it on that artist's
page too.

You can also search for record labels and catalogue numbers, if they are in your tags. Your collection, your rules: Coral
works with the tags you already have.

<p align="center">
  <img src="https://github.com/user-attachments/assets/4efa1dc0-304e-451b-84f0-bb383066b7ca" alt="An artist's discography in Coral, with albums, EPs, singles and the releases they are featured in" width="900">
</p>

### Take it with you

Download albums and playlists to your phone or laptop before you leave. Or stream them on the way: pick a
lower quality, and Coral converts your music to AAC while you listen.

### Turn your devices into a jukebox

With **Play on**, every device can control the others. Start an album on your computer, continue on your phone, or use
your phone as the remote.

<p align="center">
  <img src="https://github.com/user-attachments/assets/f1f7e7a7-c260-4b30-be8d-e63f04c71666" alt="Coral on an iPhone, controlling the music on a computer" width="280">
</p>

### Hear every album as it was made

The desktop and iOS apps are native and powered by [mpv](https://mpv.io/). They support the vast majority of audio codecs
and gapless playback of lossless albums.

### Know what's in your mixes

Got long DJ mixes in your library? Coral listens to them and finds the tunes you own. You get a tracklist with start
times, so you can skip from tune to tune. If Coral gets one wrong or misses one, you can fix it yourself. If you don't
have a tune, type in its name and it's still in the list.

<p align="center">
  <img src="https://github.com/user-attachments/assets/30792f8c-a2b1-4a5e-b6c7-45dd256a03fd" alt="A DJ mix playing in Coral, with the start time, cover and artist of each tune in it" width="900">
</p>

### Plan your next set

Coral works out the key, BPM and mood of your music. Use them to plan a DJ set or to build a playlist that flows.

<p align="center">
  <img src="https://github.com/user-attachments/assets/6c74beab-24f7-49bf-81bd-07f75896684c" alt="The key, BPM and mood of a track in Coral" width="420">
</p>

<p align="center">
  <img src="https://github.com/user-attachments/assets/ec763330-32a7-4447-8e43-8db8adc95d20" alt="An album in Coral with the key and BPM of each track" width="900">
</p>

## Get Coral

**On one computer:** get the desktop app for Windows, macOS (Apple silicon) or Linux from
[Releases](https://github.com/GOATS2K/Coral/releases). On first start, pick **Use this computer** and choose your music
folder. The [install guide](docs/desktop.md) has the steps for each system.

**On all your devices:** to use your phone or **Play on**, run the server. It includes the web app, and the other apps
connect to it.

```bash
docker run -d --name coral \
  -p 5000:5000 \
  -v coral-config:/config \
  -v coral-data:/data \
  -v /path/to/your/music:/music:ro \
  --restart unless-stopped \
  ghcr.io/goats2k/coral:release
```

Open `http://localhost:5000`, create your account and add `/music` as your music folder. The
[hosting guide](docs/hosting.md) covers the server download, HTTPS and passwordless sign-in on your network.

**On your iPhone:** for now, you need a Mac to [build the iOS app with Xcode](src/clients/Coral.iOS/README.md).

## Coral is in beta

I use Coral every day. Some things may still break. If you find a problem,
[open an issue](https://github.com/GOATS2K/Coral/issues) and tell me about it.

## AI disclosure

I wrote most of Coral by hand until the autumn of 2025, when I started experimenting with Essentia's machine learning
models. That's when I realised how powerful LLMs are. I never had the time to build everything I wanted by myself, so I
started using Claude Code to bring Coral back to life. Today, Claude writes most of the new code.

I'm a software engineer by trade. I decide what gets built, and I test it myself. Still, I may not catch every bug or
security issue that Claude introduces, so you run Coral at your own risk. I'm not responsible for damage to your server
or music collection.

To be on the safe side, run Coral in Docker with read-only access to your music. The Docker command above does this.

## How it works

The server scans your music folders and saves the tags and covers in a SQLite database.

It then turns the sound of each track into a list of numbers. Tracks that sound alike get similar numbers, so Coral can
compare them to find music that fits together. A large library can take a while to analyse, and you can play music while
it runs. An NVIDIA graphics card or a Mac with Apple silicon can make it faster.

Do you want to look inside or change something? See [how to build Coral](docs/building.md).

## Licence

Coral's code uses the [Apache License 2.0](LICENSE). The sound analysis models have their own licence,
[CC BY-NC-SA 4.0](src/tools/embedding-model/LICENSE.md), which is for non-commercial use only.
