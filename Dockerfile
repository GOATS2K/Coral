# Coral's image: linux/amd64 and linux/arm64. Embeddings run in process (Coral.Inference: ffmpeg + ONNX Runtime), so
# the only native build is Coral's own ffmpeg and ffprobe. The other build stages run on the build machine's own platform
# and publish for the target.

# Stage 1: Frontend Build (coral-web: React + Vite, built with Bun)
# The repo's layout, so vite.config.ts finds the VERSION file at ../../../VERSION. The image has no .git: the commit
# and its date come as build args (server-image.yml); without them the app shows its version alone.
FROM --platform=$BUILDPLATFORM oven/bun:1 AS frontend-build
WORKDIR /src/src/clients/Coral.Web
COPY src/clients/Coral.Web/package.json src/clients/Coral.Web/bun.lock* ./
RUN bun install --frozen-lockfile
COPY VERSION /src/VERSION
COPY src/clients/Coral.Web/ ./
ARG CORAL_COMMIT=""
ARG CORAL_COMMIT_DATE=""
RUN CORAL_COMMIT="$CORAL_COMMIT" CORAL_COMMIT_DATE="$CORAL_COMMIT_DATE" bun run build
# The licenses of the packages in the web app (Vite's build.license) and of its font, which Vite leaves out
RUN mkdir /licenses && mv dist/licenses.md /licenses/web.md && cp node_modules/@fontsource-variable/inter/LICENSE /licenses/inter.txt

# Coral's own ffmpeg and ffprobe with their licenses (src/tools/libmpv-build), for the target. server-image.yml gives
# the verified build of the release here (--build-context programs=...), so this compiles only in a build by hand.
FROM ubuntu:22.04 AS programs-build
ARG TARGETARCH
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates git make nasm pkgconf gcc libc6-dev && \
    rm -rf /var/lib/apt/lists/*
COPY src/tools/libmpv-build /build
RUN WORK=/work OUT=/out bash /build/build.sh "$([ "$TARGETARCH" = "arm64" ] && echo linux-arm64 || echo linux-x64)" programs
FROM scratch AS programs
COPY --from=programs-build /out/*/programs/ /

# Stage 2: Backend Build (.NET SDK)
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS backend-build
ARG TARGETARCH
# For the tests: ffmpeg/ffprobe (AtlCodecTests make real audio files) and fontconfig, which SkiaSharp's native
# library needs (Coral.Desktop.Tests render covers)
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg libfontconfig1 && \
    rm -rf /var/lib/apt/lists/*
WORKDIR /src
# Copy everything and restore
COPY . .
RUN dotnet restore
# Run the server's tests (Coral.Desktop.Tests run in CI: the desktop app isn't part of this image). Their Debug bin
# folders (about 4.8 GB, mostly native libraries for every platform) are dropped in the same step: publish builds
# Release, and the layer stays small in the build cache.
RUN for project in tests/lib/*.Tests/*.csproj; do dotnet test "$project" --no-restore --verbosity normal || exit 1; done \
 && find . -type d -name bin -prune -exec rm -rf {} +
# Copy frontend build to wwwroot
COPY --from=frontend-build /src/src/clients/Coral.Web/dist/ src/server/Coral.Api/wwwroot/
# Publish self-contained for the target (amd64 -> linux-x64, arm64 -> linux-arm64): the runtime stage has no .NET.
# The frontend is built in its own stage.
# The commit and its date for Settings › About (Directory.Build.targets); the version comes from VERSION.
ARG CORAL_COMMIT=""
ARG CORAL_COMMIT_DATE=""
# A release (server-image.yml) gives its version and Coral's Last.fm key. The key is a build secret: it is in no layer's
# history. Docker's cache doesn't look at secrets, so the version makes a release build this step again.
ARG CORAL_RELEASE=""
RUN --mount=type=secret,id=lastfm_api_key --mount=type=secret,id=lastfm_shared_secret \
    export LASTFM_API_KEY="$(cat /run/secrets/lastfm_api_key 2>/dev/null)" \
           LASTFM_SHARED_SECRET="$(cat /run/secrets/lastfm_shared_secret 2>/dev/null)" && \
    echo "Release: ${CORAL_RELEASE:-none}" && \
    RID=$([ "$TARGETARCH" = "arm64" ] && echo linux-arm64 || echo linux-x64) && \
    dotnet publish src/server/Coral.Api/Coral.Api.csproj -c Release -o /app/publish \
    -r "$RID" --self-contained \
    -p:SkipFrontendBuild=true -p:SkipSwaggerGen=true \
    -p:SourceRevisionId="$CORAL_COMMIT" -p:CoralCommitDate="$CORAL_COMMIT_DATE"
RUN dotnet run src/tools/licenses/licenses.cs -- src/server/Coral.Api/bin/Release/net11.0/linux-*/Coral.Api.deps.json \
    "$(dotnet nuget locals global-packages --list | sed 's/^global-packages: //')" LICENSE /app/publish/licenses/dotnet

# Stage 3: Runtime Image
# Coral.Api is self-contained, so no .NET image. ffmpeg decodes for embeddings and transcoding: .NET starts the one next
# to Coral.Api.
FROM ubuntu:noble AS runtime
# .NET's own dependencies (ICU for globalization, OpenSSL, zlib, time zones) and fontconfig for SkiaSharp
RUN apt-get update && apt-get install -y --no-install-recommends \
    libicu74 libssl3t64 zlib1g libstdc++6 libgcc-s1 tzdata ca-certificates libfontconfig1 && \
    rm -rf /var/lib/apt/lists/*

WORKDIR /app
# An artifact download loses the executable bits (server-image.yml)
COPY --from=programs --chmod=755 ffmpeg ffprobe ./
COPY --from=programs licenses ./licenses/ffmpeg/
COPY --from=backend-build /app/publish ./
# Every program and library here has its license in /app/licenses, or /usr/share/doc for Ubuntu's packages.
COPY --from=frontend-build /licenses ./licenses/
COPY LICENSE ./licenses/
ARG CORAL_COMMIT=""
RUN --mount=type=bind,source=src,target=/src \
    bash /src/server/Coral.Api/Packaging/image-sources.sh "${CORAL_COMMIT:-main}" /app/licenses > /app/licenses/SOURCES.txt
# Create directories:
# - /config: for config.json (detected via /.dockerenv)
# - /data: default data directory (configurable in config.json:Paths.Data)
# - /music: mount point for music library
# Owned by uid 1000 (the image's ubuntu user): a new named volume copies this, so --user 1000 can write to it
RUN mkdir -p /config /data /music && chown 1000:1000 /config /data && touch /.dockerenv
# config.json and the data (databases, keys, artwork, embeddings): mount both, or a recreated container starts empty
VOLUME ["/config", "/data"]
ENV ASPNETCORE_URLS=http://+:5000
ENV DOTNET_RUNNING_IN_CONTAINER=true
# Fewer memory pools in Linux's malloc: it gives back the memory that sound analysis has finished with
ENV MALLOC_ARENA_MAX=2
ENV ASPNETCORE_ENVIRONMENT=Production
# With `docker run --gpus all` the NVIDIA container toolkit mounts the driver's CUDA library (libcuda.so.1). Coral then
# finds the GPU and offers the GPU files (Settings › Sound analysis › GPU), which it downloads into /data.
ENV NVIDIA_DRIVER_CAPABILITIES=compute,utility
EXPOSE 5000
ENTRYPOINT ["./Coral.Api"]
