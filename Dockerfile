# Stage 1: Frontend Build (coral-web: React + Vite, built with Bun)
FROM oven/bun:1 AS frontend-build
WORKDIR /app/coral-web
COPY src/clients/Coral.Web/package.json src/clients/Coral.Web/bun.lock* ./
RUN bun install --frozen-lockfile
COPY src/clients/Coral.Web/ ./
RUN bun run build

# Stage 2: Essentia CLI Build
# Using Ubuntu Noble (24.04) because the pre-built Essentia library requires FFmpeg 6.x.
# The native stages are linux/amd64 only: Essentia and TensorFlow have no linux-arm64 builds yet, so on arm64 hosts
# (Apple Silicon, Raspberry Pi) the image builds through emulation instead of failing to link.
FROM --platform=linux/amd64 ubuntu:noble AS essentia-build
# Install build dependencies (same as Makefile but without sudo)
RUN apt-get update && apt-get install -y \
    build-essential cmake wget ca-certificates pkg-config curl unzip \
    libeigen3-dev libyaml-dev libfftw3-dev \
    libavcodec-dev libavformat-dev libavutil-dev libswresample-dev \
    libsamplerate0-dev libtag1-dev libchromaprint-dev

# Install TensorFlow C library
# TensorFlow C library 2.18.0 (CPU, x86_64); Google publishes no checksum, this is the archive's as downloaded
ARG TENSORFLOW_SHA256=605bfcb370c7e7ec981eabada880f60784e3de018395be95c95c3e5592c3d9a2
RUN wget -q https://storage.googleapis.com/tensorflow/versions/2.18.0/libtensorflow-cpu-linux-x86_64.tar.gz && \
    echo "${TENSORFLOW_SHA256}  libtensorflow-cpu-linux-x86_64.tar.gz" | sha256sum -c - && \
    tar -C /usr/local -xzf libtensorflow-cpu-linux-x86_64.tar.gz && \
    ldconfig /usr/local/lib && \
    rm libtensorflow-cpu-linux-x86_64.tar.gz

WORKDIR /app
# Copy entire Essentia CLI directory
COPY src/inference/Coral.Essentia.Cli/ ./
# Download Essentia release (Makefile uses sudo which isn't available in Docker): a pinned release and its checksum
ARG ESSENTIA_RELEASE=2.1-beta6-dev-1
ARG ESSENTIA_SHA256=9931f62ec012129616ff5e7ce42ad031c9cc4a2ea63c3125f9917a7dd984a2fa
RUN wget -q https://github.com/GOATS2K/essentia-builds/releases/download/${ESSENTIA_RELEASE}/essentia-ubuntu-amd64.zip -O /tmp/essentia.zip && \
    echo "${ESSENTIA_SHA256}  /tmp/essentia.zip" | sha256sum -c - && \
    mkdir -p lib include && \
    unzip -o /tmp/essentia.zip -d /tmp/essentia-extract && \
    cp -r /tmp/essentia-extract/lib/* lib/ && \
    cp -r /tmp/essentia-extract/include/* include/ && \
    rm -rf /tmp/essentia.zip /tmp/essentia-extract
# Configure and build
RUN make configure && make build

# Stage 3: Backend Build (.NET SDK)
# amd64 too: the published Coral.Api launcher is native to the stage's platform
FROM --platform=linux/amd64 mcr.microsoft.com/dotnet/sdk:11.0 AS backend-build
# For the tests: ffmpeg/ffprobe (AtlCodecTests make real audio files) and fontconfig, which SkiaSharp's native
# library needs (Coral.Desktop.Tests render covers)
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg libfontconfig1 && \
    rm -rf /var/lib/apt/lists/*
WORKDIR /src
# Copy everything and restore
COPY . .
RUN dotnet restore
# Run the server's tests (Coral.Desktop.Tests run in CI: the desktop app isn't part of this image)
RUN for project in tests/lib/*.Tests/*.csproj; do dotnet test "$project" --no-restore --verbosity normal || exit 1; done
# Copy frontend build to wwwroot
COPY --from=frontend-build /app/coral-web/dist/ src/server/Coral.Api/wwwroot/
# Publish self-contained with skip flags (frontend/essentia built in dedicated Docker stages): the runtime stage has
# no .NET, since .NET 11 images are Ubuntu 26.04 only and the prebuilt Essentia needs 24.04's FFmpeg 6
RUN dotnet publish src/server/Coral.Api/Coral.Api.csproj -c Release -o /app/publish \
    -r linux-x64 --self-contained \
    -p:SkipFrontendBuild=true -p:SkipEssentiaBuild=true -p:SkipSwaggerGen=true

# Stage 4: Runtime Image
# Ubuntu Noble (24.04) for the pre-built Essentia's FFmpeg 6.x; Coral.Api is self-contained, so no .NET image
FROM --platform=linux/amd64 ubuntu:noble AS runtime
# .NET's own dependencies (ICU for globalization, OpenSSL, zlib, time zones), then the Essentia CLI's (FFmpeg 6.x)
RUN apt-get update && apt-get install -y --no-install-recommends \
    libicu74 libssl3t64 zlib1g libstdc++6 libgcc-s1 tzdata \
    libfftw3-double3 libfftw3-single3 libavcodec60 libavformat60 libavutil58 libswresample4 \
    libsamplerate0 libtag1v5 libchromaprint1 libyaml-0-2 wget ca-certificates ffmpeg \
    libfontconfig1 && \
    rm -rf /var/lib/apt/lists/*

# Install TensorFlow C library (same as build stage)
# TensorFlow C library 2.18.0 (CPU, x86_64); Google publishes no checksum, this is the archive's as downloaded
ARG TENSORFLOW_SHA256=605bfcb370c7e7ec981eabada880f60784e3de018395be95c95c3e5592c3d9a2
RUN wget -q https://storage.googleapis.com/tensorflow/versions/2.18.0/libtensorflow-cpu-linux-x86_64.tar.gz && \
    echo "${TENSORFLOW_SHA256}  libtensorflow-cpu-linux-x86_64.tar.gz" | sha256sum -c - && \
    tar -C /usr/local -xzf libtensorflow-cpu-linux-x86_64.tar.gz && \
    ldconfig /usr/local/lib && \
    rm libtensorflow-cpu-linux-x86_64.tar.gz

WORKDIR /app
COPY --from=backend-build /app/publish ./
COPY --from=essentia-build /app/build/Coral.Essentia.Cli ./
COPY --from=essentia-build /app/lib/* /usr/local/lib/
RUN ldconfig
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
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 5000
ENTRYPOINT ["./Coral.Api"]
