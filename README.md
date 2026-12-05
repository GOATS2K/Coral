# Coral

A brand new take on a self-hosted music streaming platform.

## Features

- A web client (React + Vite) and a native iOS app
- Gapless audio playback on all platforms
- A recommendation system powered by [Essentia's](https://essentia.upf.edu/) ML models.
- On-demand, on-the-fly audio transcoding

## Build

- .NET 9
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
