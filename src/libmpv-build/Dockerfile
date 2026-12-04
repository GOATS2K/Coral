# Toolchain for build.sh: Ubuntu's own MinGW-w64 cross compiler, as mpv's CI uses, so no third-party binaries.
# The native gcc builds the helper tools FFmpeg runs during its build.
# ffmpeg is only for make-test-media.sh, which encodes the samples verify.py plays.
FROM ubuntu:24.04

RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
        ca-certificates git make nasm meson ninja-build pkgconf python3 gcc libc6-dev \
        gcc-mingw-w64-x86-64-posix g++-mingw-w64-x86-64-posix binutils-mingw-w64-x86-64 \
        ffmpeg \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /build
