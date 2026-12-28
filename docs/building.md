# Build Coral from source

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
libmpv package. On Windows, [build Coral's own version](../src/tools/libmpv-build/README.md).

**iOS app**: see [its README](../src/clients/Coral.iOS/README.md).

**Docker image**

Run `docker build .` in the repo. The first build also builds FFmpeg. This takes about 5 more minutes.

**Tests**

```bash
dotnet test
```

## Where things are

| Folder | What it has |
|---|---|
| `src/server` | The server and its API |
| `src/lib` | The library scanner, recommendations, sound analysis, audio conversion and databases |
| `src/clients` | The web, desktop and iOS apps |
| `src/tools` | Tools for building libmpv and the sound analysis models |
| `docs` | Design rules, plans and [how versions work](versioning.md) |
