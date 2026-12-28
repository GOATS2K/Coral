# Pinned sources for the audio-only libmpv. Bump a tag here, rebuild, and run verify.py before shipping.
# The library versions follow the ones mpv's own mingw CI builds against (mpv ci/build-mingw64.sh).
MPV_REPO=https://github.com/mpv-player/mpv.git;                 MPV_TAG=v0.42.0
FFMPEG_REPO=https://github.com/FFmpeg/FFmpeg.git;               FFMPEG_TAG=n8.1.4
LIBPLACEBO_REPO=https://code.videolan.org/videolan/libplacebo.git; LIBPLACEBO_TAG=v7.387.0
LIBASS_REPO=https://github.com/libass/libass.git;               LIBASS_TAG=0.17.5
FREETYPE_REPO=https://gitlab.freedesktop.org/freetype/freetype.git; FREETYPE_TAG=VER-2-14-3
FRIBIDI_REPO=https://github.com/fribidi/fribidi.git;            FRIBIDI_TAG=v1.0.16
HARFBUZZ_REPO=https://github.com/harfbuzz/harfbuzz.git;         HARFBUZZ_TAG=14.2.0
# Linux only: TLS for https (Windows and macOS use the OS's own). The 3.6 branch is mbedTLS's long-term support.
MBEDTLS_REPO=https://github.com/Mbed-TLS/mbedtls.git;           MBEDTLS_TAG=v3.6.8
# Linux programs only: M4A files with a compressed index (macOS and Windows builds have no zlib).
ZLIB_REPO=https://github.com/madler/zlib.git;                   ZLIB_TAG=v1.3.2
# Programs only: the MP3 encoder. LAME has no git of its own; Debian's has its releases, unpacked.
LAME_REPO=https://salsa.debian.org/multimedia-team/lame.git;    LAME_TAG=upstream/3.100
