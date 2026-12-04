#!/usr/bin/env bash
# Builds Coral's audio-only libmpv: FFmpeg with only the decoders, demuxers and protocols Coral plays, and libmpv on
# top, all linked statically into the one library Coral.Desktop loads (LibMpv.Candidates). See README.md.
#   build.sh win-x64                  in the container from the Dockerfile, cross-compiled with MinGW-w64
#   build.sh osx-arm64 | osx-x64      on a Mac with Xcode, meson, ninja, pkg-config (and nasm for osx-x64)
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
. "$here/versions.sh"

rid=${1:?Usage: build.sh win-x64 | osx-arm64 | osx-x64}
work=${WORK:-$here/work}
src=$work/src
prefix=$work/prefix-$rid
out=${OUT:-$here/output}/$rid
cross=$work/cross-$rid.txt
jobs=$(getconf _NPROCESSORS_ONLN)
macos_min=${MACOS_MIN:-13.0}

# What Coral plays: the formats the server indexes (src/Coral.Services/Indexer/DirectoryScanner.cs) streamed as
# originals over HTTP(S) or played from downloads, and AAC over HLS fMP4 for the lower streaming qualities.
decoders=aac,alac,flac,mp1float,mp2float,mp3float,opus,vorbis,pcm_s8,pcm_u8,pcm_s16le,pcm_s16be,pcm_s24le,pcm_s24be,pcm_s32le,pcm_s32be,pcm_f32le,pcm_f32be,pcm_f64le,pcm_f64be,pcm_alaw,pcm_mulaw
demuxers=aac,aiff,flac,hls,mov,mp3,ogg,wav
parsers=aac,flac,mpegaudio,opus,vorbis
protocols=file,http,https,tcp,tls
filters=aformat,anull,aresample

# Per platform: the compilers, FFmpeg's target, threads and TLS, mpv's audio output, and how the library links.
case "$rid" in
    win-x64)
        arch=x86_64
        target=$arch-w64-mingw32
        cc=$target-gcc-posix
        cxx=$target-g++-posix
        library=libmpv-2.dll
        cross_binaries="c = '$cc'
cpp = '$cxx'
ar = '$target-ar'
strip = '$target-strip'
windres = '$target-windres'
dlltool = '$target-dlltool'"
        cross_system=windows
        platform_flags=""
        # --disable-autodetect also turns off Win32 threads and SChannel (TLS for https), so they're named here.
        ffmpeg_platform=(--target-os=mingw32 --cross-prefix="$target-" --enable-w32threads --enable-schannel)
        mpv_platform=(-Dwin32-threads=enabled -Dwasapi=enabled)
        # libplacebo has a little C++ (std::to_chars) and mpv links with the C compiler, so the C++ runtime is
        # named here; -static links it and the rest of the MinGW runtime into the DLL.
        mpv_link="-static -Wl,--gc-sections -lstdc++"
        ;;
    osx-arm64 | osx-x64)
        arch=$([ "$rid" = osx-arm64 ] && echo aarch64 || echo x86_64)
        clang_arch=$([ "$rid" = osx-arm64 ] && echo arm64 || echo x86_64)
        cc="clang -arch $clang_arch"
        cxx="clang++ -arch $clang_arch"
        library=libmpv.2.dylib
        cross_binaries="c = ['clang', '-arch', '$clang_arch']
cpp = ['clang++', '-arch', '$clang_arch']
objc = ['clang', '-arch', '$clang_arch']
ar = 'ar'
strip = 'strip'"
        cross_system=darwin
        platform_flags="-mmacosx-version-min=$macos_min"
        # SecureTransport is macOS's own TLS, so https needs nothing bundled.
        ffmpeg_platform=(--target-os=darwin --enable-pthreads --enable-securetransport
            --extra-ldflags="$platform_flags")
        mpv_platform=(-Dcoreaudio=enabled)
        mpv_link="-Wl,-dead_strip -lc++"
        ;;
    *)
        echo "Unsupported RID '$rid': win-x64, osx-arm64 or osx-x64." >&2
        exit 1
        ;;
esac

# Quotes its arguments as a meson list: 'a', 'b'
meson_list() {
    local list=""
    for arg in "$@"; do list+="'$arg', "; done
    echo "${list%, }"
}

mkdir -p "$src" "$out"
export PKG_CONFIG_LIBDIR=$prefix/lib/pkgconfig
unset PKG_CONFIG_PATH

# Everything but mpv itself is a static library, optimised for size; nothing here is hot enough to need -O2.
# needs_exe_wrapper is false because the build machine can run what it builds (Rosetta for osx-x64 on arm64).
cat >"$cross" <<EOF
[binaries]
$cross_binaries
pkg-config = 'pkg-config'

[host_machine]
system = '$cross_system'
cpu_family = '$arch'
cpu = '$arch'
endian = 'little'

[properties]
needs_exe_wrapper = false

[built-in options]
buildtype = 'minsize'
default_library = 'static'
prefer_static = true
wrap_mode = 'nodownload'
c_args = [$(meson_list $platform_flags -ffunction-sections -fdata-sections)]
cpp_args = [$(meson_list $platform_flags -ffunction-sections -fdata-sections)]
objc_args = [$(meson_list $platform_flags -ffunction-sections -fdata-sections)]
c_link_args = [$(meson_list $platform_flags)]
cpp_link_args = [$(meson_list $platform_flags)]
objc_link_args = [$(meson_list $platform_flags)]
EOF

# $1: directory under src, $2: repository, $3: tag
fetch() {
    [ -d "$src/$1" ] && return 0
    git -c advice.detachedHead=false clone -q --depth 1 --recurse-submodules --shallow-submodules -b "$3" "$2" "$src/$1"
}

# $1: directory under src, $2: the .pc file it installs (skips the build when present), then meson options
meson_dep() {
    local dir=$1 pc=$2
    shift 2
    [ -f "$prefix/lib/pkgconfig/$pc.pc" ] && return 0
    echo "::group::$dir"
    rm -rf "$src/$dir/build-$rid"
    meson setup "$src/$dir/build-$rid" "$src/$dir" --cross-file "$cross" --prefix "$prefix" --libdir lib "$@"
    meson install -C "$src/$dir/build-$rid"
    echo "::endgroup::"
}

build_ffmpeg() {
    [ -f "$prefix/lib/pkgconfig/libavcodec.pc" ] && return 0
    echo "::group::ffmpeg"
    local build=$src/ffmpeg/build-$rid
    rm -rf "$build"
    mkdir -p "$build"
    (cd "$build" && "$src/ffmpeg/configure" \
        --prefix="$prefix" --arch="$arch" --enable-cross-compile --cc="$cc" --cxx="$cxx" --pkg-config=pkg-config \
        "${ffmpeg_platform[@]}" \
        --enable-static --disable-shared --disable-programs --disable-doc --disable-debug --enable-small \
        --disable-autodetect --disable-everything --disable-avdevice \
        --enable-decoder="$decoders" --enable-demuxer="$demuxers" --enable-parser="$parsers" \
        --enable-protocol="$protocols" --enable-filter="$filters" \
        --extra-cflags="$platform_flags -ffunction-sections -fdata-sections" | tee configure.out)
    if grep -q "did not match anything" "$build/configure.out"; then
        echo "FFmpeg doesn't know one of the components listed in build.sh." >&2
        exit 1
    fi
    make -C "$build" -j"$jobs" install
    echo "::endgroup::"
}

build_mpv() {
    echo "::group::mpv"
    local build=$src/mpv/build-$rid
    rm -rf "$build"
    # Every optional feature off, then only what an audio-only libmpv needs. LGPL (gpl=false), so the library can
    # ship with Coral as long as it stays a separate, replaceable file.
    meson setup "$build" "$src/mpv" --cross-file "$cross" --prefix "$prefix" --libdir lib \
        -Ddefault_library=shared -Dauto_features=disabled \
        -Dgpl=false -Dlibmpv=true -Dcplayer=false -Dbuild-date=false -Dtests=false \
        -Dlua=disabled -Dgl=disabled "${mpv_platform[@]}" \
        -Dc_link_args="$platform_flags $mpv_link"
    meson compile -C "$build"
    echo "::endgroup::"
}

# The library has to load on a bare system: everything it needs beyond the OS is linked in.
package_windows() {
    "$target-strip" --strip-unneeded -o "$out/$library" "$src/mpv/build-$rid/$library"
    local imports
    imports=$("$target-objdump" -p "$out/$library" | sed -n 's/^\s*DLL Name: //p' | sort -u)
    echo "Imports:" $imports
    # Windows' own DLLs; the MinGW runtime (libgcc, libstdc++, libwinpthread) would show up as lib*.dll.
    if grep -qi '^lib' <<<"$imports"; then
        echo "$library needs DLLs that don't ship with Windows: $(grep -i '^lib' <<<"$imports")" >&2
        exit 1
    fi
}

package_macos() {
    cp "$src/mpv/build-$rid/$library" "$out/$library"
    # Loaded from next to the app or from Contents/Frameworks in the bundle, so it names itself by @rpath.
    install_name_tool -id "@rpath/$library" "$out/$library"
    strip -x "$out/$library"
    # Ad-hoc signature, which arm64 requires to load at all; the app's Developer ID signing replaces it.
    codesign --force --sign - "$out/$library"
    local links
    links=$(otool -L "$out/$library" | tail -n +2 | awk '{print $1}')
    echo "Links:" $links
    local foreign
    foreign=$(grep -vE "^(/usr/lib/|/System/Library/|@rpath/$library$)" <<<"$links" || true)
    if [ -n "$foreign" ]; then
        echo "$library links libraries macOS doesn't have: $foreign" >&2
        exit 1
    fi
}

package() {
    rm -rf "$out"
    mkdir -p "$out/licenses"
    case "$rid" in
        win-*) package_windows ;;
        osx-*) package_macos ;;
    esac

    cp "$src/mpv/LICENSE.LGPL" "$out/licenses/mpv-LGPL.txt"
    cp "$src/mpv/Copyright" "$out/licenses/mpv-Copyright.txt"
    cp "$src/ffmpeg/COPYING.LGPLv2.1" "$out/licenses/ffmpeg-LGPL.txt"
    cp "$src/libplacebo/LICENSE" "$out/licenses/libplacebo.txt"
    cp "$src/libass/COPYING" "$out/licenses/libass.txt"
    cp "$src/freetype/LICENSE.TXT" "$out/licenses/freetype.txt"
    cp "$src/freetype/docs/FTL.TXT" "$out/licenses/freetype-FTL.txt"
    cp "$src/fribidi/COPYING" "$out/licenses/fribidi.txt"
    cp "$src/harfbuzz/COPYING" "$out/licenses/harfbuzz.txt"

    {
        echo "Coral audio-only libmpv for $rid, built $(date -u +%Y-%m-%dT%H:%M:%SZ)"
        for dir in mpv ffmpeg libplacebo libass freetype fribidi harfbuzz; do
            printf '%-11s %s %s\n' "$dir" "$(git -C "$src/$dir" describe --tags --always)" "$(git -C "$src/$dir" rev-parse HEAD)"
        done
        echo "decoders:  $decoders"
        echo "demuxers:  $demuxers"
        echo "parsers:   $parsers"
        echo "protocols: $protocols"
        echo "filters:   $filters"
    } >"$out/BUILDINFO.txt"
    cat "$out/BUILDINFO.txt"
    ls -l "$out/$library"
}

fetch mpv "$MPV_REPO" "$MPV_TAG"
fetch ffmpeg "$FFMPEG_REPO" "$FFMPEG_TAG"
fetch libplacebo "$LIBPLACEBO_REPO" "$LIBPLACEBO_TAG"
fetch libass "$LIBASS_REPO" "$LIBASS_TAG"
fetch freetype "$FREETYPE_REPO" "$FREETYPE_TAG"
fetch fribidi "$FRIBIDI_REPO" "$FRIBIDI_TAG"
fetch harfbuzz "$HARFBUZZ_REPO" "$HARFBUZZ_TAG"

build_ffmpeg
# libplacebo: only the CPU-side code mpv links against; no GPU APIs, shader compilers or colour management.
meson_dep libplacebo libplacebo -Dauto_features=disabled -Ddemos=false -Dtests=false
# libass and its font stack: required by mpv, never used for audio, so as small as they go.
meson_dep freetype freetype2 -Dbrotli=disabled -Dbzip2=disabled -Dharfbuzz=disabled -Dpng=disabled -Dzlib=disabled
meson_dep fribidi fribidi -Ddocs=false -Dbin=false -Dtests=false
meson_dep harfbuzz harfbuzz -Dauto_features=disabled -Draster=disabled -Dvector=disabled -Dgpu=disabled \
    -Dsubset=disabled -Dtests=disabled -Dutilities=disabled -Ddocs=disabled
meson_dep libass libass -Dauto_features=disabled -Drequire-system-font-provider=false -Dasm=disabled
build_mpv
package
