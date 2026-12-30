#!/usr/bin/env bash
# Builds Coral's audio-only libmpv: FFmpeg with only the decoders, demuxers and protocols Coral plays, and libmpv on
# top, all linked statically into the one library Coral.Desktop loads (LibMpv.Candidates). Also the ffmpeg and
# ffprobe programs Desktop's built-in server runs (output/<rid>/programs). See README.md.
#   build.sh win-x64                  in the Dockerfile.windows container, cross-compiled with MinGW-w64
#   build.sh linux-x64 | linux-arm64  in the Dockerfile.linux container, on a machine of that architecture
#   build.sh osx-arm64 | osx-x64      on a Mac with Xcode, meson, ninja, pkg-config (and nasm for osx-x64)
#   build.sh linux-x64 programs       only the ffmpeg and ffprobe programs, no libmpv (the repo's Dockerfile)
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
. "$here/versions.sh"

rid=${1:?Usage: build.sh win-x64 | linux-x64 | linux-arm64 | osx-arm64 | osx-x64 [programs]}
only=${2:-}
work=${WORK:-$here/work}
src=$work/src
prefix=$work/prefix-$rid
zlib_prefix=$work/zlib-$rid
lame_prefix=$work/lame-$rid
out=${OUT:-$here/output}/$rid
cross=$work/cross-$rid.txt
jobs=$(getconf _NPROCESSORS_ONLN)
macos_min=${MACOS_MIN:-13.0}

# Every audio codec FFmpeg can decode on its own (audio-decoders.txt, from list-audio-decoders.sh), and every
# container and parser so those codecs can be read from whatever they come in. No video decoders: mpv only plays
# the audio track. The network streaming demuxers (RTSP, RTP, SDP, SAP) are left out; they'd pull in protocols
# Coral never uses.
decoders=$(grep -v '^#' "$here/audio-decoders.txt" | tr '\n' ',' | sed 's/,$//')
streaming_demuxers=rtsp,rtp,sdp,sap
# udp: FFmpeg's TLS code calls its helpers for DTLS even when only TLS is built.
protocols=file,http,https,tcp,tls,udp
filters=aformat,anull,aresample

# The ffmpeg and ffprobe programs: what Coral's server asks of them (Coral.Encoders, Coral.Inference's AudioDecoder,
# Helpers/Ffprobe). Every audio decoder, the encoders it transcodes to, and every muxer, as a remux keeps the source's
# container. Local files and pipes only: no network.
program_encoders=aac,alac,flac,libmp3lame,pcm_f32le,pcm_s16be,pcm_s16le,pcm_s24be,pcm_s24le
# The ffmpeg program's filter graph always has buffer sources and sinks; format and null are its video defaults.
program_filters=abuffer,abuffersink,aformat,anull,aresample,buffer,buffersink,format,null
program_muxers_off=rtsp,rtp,rtp_mpegts,sap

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
        programs_platform=(--target-os=mingw32 --cross-prefix="$target-" --enable-w32threads
            --extra-ldflags="-static")
        exe=.exe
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
        # AudioToolbox: Apple's AAC encoder (aac_at), which Coral prefers on macOS (FfmpegForMacOS).
        programs_platform=(--target-os=darwin --enable-pthreads --enable-audiotoolbox
            --extra-ldflags="$platform_flags")
        program_encoders+=,aac_at
        exe=""
        mpv_platform=(-Dcoreaudio=enabled)
        mpv_link="-Wl,-dead_strip -lc++"
        ;;
    linux-x64 | linux-arm64)
        arch=$([ "$rid" = linux-arm64 ] && echo aarch64 || echo x86_64)
        if [ "$(uname -m)" != "$arch" ]; then
            echo "$rid builds natively: run it on an $arch machine (this is $(uname -m))." >&2
            exit 1
        fi
        cc=gcc
        cxx=g++
        library=libmpv.so.2
        cross_binaries="c = 'gcc'
cpp = 'g++'
ar = 'ar'
strip = 'strip'"
        cross_system=linux
        platform_flags=""
        # Linux has no TLS of its own, so mbedTLS is linked in. FFmpeg counts it as LGPLv3-compatible only, hence
        # --enable-version3: the Linux library is LGPLv3, the others LGPLv2.1+. --enable-pic because the static
        # libraries end up in a shared one.
        ffmpeg_platform=(--target-os=linux --enable-pthreads --enable-pic --enable-mbedtls --enable-version3)
        # No TLS in the programs, so they stay LGPLv2.1+. zlib (build_zlib) reads M4A files with a compressed index.
        programs_platform=(--target-os=linux --enable-pthreads --enable-zlib --pkg-config=pkg-config)
        exe=""
        # PulseAudio also covers PipeWire desktops (pipewire-pulse); 22.04's PipeWire is older than mpv supports.
        mpv_platform=(-Dalsa=enabled -Dpulse=enabled)
        # The C++ runtime and libgcc are linked in so the library doesn't depend on the system's libstdc++
        # version; --exclude-libs keeps the bundled libraries' symbols out of its exports. -z defs makes an
        # unresolved symbol a link error rather than a library that fails to load.
        mpv_link="-Wl,-z,defs -Wl,--gc-sections -Wl,--exclude-libs,ALL -static-libgcc -Wl,-Bstatic -lstdc++ -Wl,-Bdynamic"
        ;;
    *)
        echo "Unsupported RID '$rid': win-x64, linux-x64, linux-arm64, osx-arm64 or osx-x64." >&2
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
if [ "$cross_system" = linux ]; then
    # The system's ALSA and PulseAudio, after the libraries built here.
    PKG_CONFIG_LIBDIR+=":/usr/lib/$(gcc -dumpmachine)/pkgconfig:/usr/share/pkgconfig"
fi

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

# Fails when a decoder of audio-decoders.txt is not in FFmpeg's configuration. configure itself ignores a name it doesn't
# know when another name in the list matches.
# $1: FFmpeg's build directory
check_decoders() {
    local missing
    missing=$(LC_ALL=C comm -23 <(tr ',' '\n' <<<"$decoders" | LC_ALL=C sort) \
        <(sed -n 's/^#define CONFIG_\(.*\)_DECODER 1$/\1/p' "$1/config_components.h" | tr '[:upper:]' '[:lower:]' | LC_ALL=C sort))
    [ -z "$missing" ] && return 0
    echo "FFmpeg's configure left out these decoders of audio-decoders.txt:" $missing >&2
    exit 1
}

build_ffmpeg() {
    local args=(
        --prefix="$prefix" --arch="$arch" --enable-cross-compile --cc="$cc" --cxx="$cxx"
        --pkg-config=pkg-config --pkg-config-flags=--static
        "${ffmpeg_platform[@]}"
        --enable-static --disable-shared --disable-programs --disable-doc --disable-debug --enable-small
        --disable-autodetect --disable-everything --disable-avdevice
        --enable-decoder="$decoders" --enable-demuxers --disable-demuxer="$streaming_demuxers" --enable-parsers
        --enable-protocol="$protocols" --enable-filter="$filters"
        --extra-cflags="$platform_flags -ffunction-sections -fdata-sections"
    )
    # Rebuilt whenever its configuration changes (a decoder added, a version bumped), otherwise kept.
    local stamp=$prefix/ffmpeg-configure.txt
    local config
    config=$(printf '%s\n' "$FFMPEG_TAG" "${args[@]}")
    [ -f "$prefix/lib/pkgconfig/libavcodec.pc" ] && [ "$(cat "$stamp" 2>/dev/null)" = "$config" ] && return 0
    echo "::group::ffmpeg"
    local build=$src/ffmpeg/build-$rid
    rm -rf "$build"
    mkdir -p "$build"
    (cd "$build" && "$src/ffmpeg/configure" "${args[@]}" | tee configure.out)
    if grep -q "did not match anything" "$build/configure.out"; then
        echo "FFmpeg doesn't know one of the components listed in build.sh or audio-decoders.txt." >&2
        exit 1
    fi
    check_decoders "$build"
    make -C "$build" -j"$jobs" install
    printf '%s\n' "$config" >"$stamp"
    echo "::endgroup::"
}

# ffmpeg and ffprobe, from the same FFmpeg source in a build of their own, linked statically. Only these two targets
# are made; nothing is installed into the prefix, so libmpv's FFmpeg stays as it is.
build_programs() {
    local args=(
        --arch="$arch" --enable-cross-compile --cc="$cc" --cxx="$cxx"
        "${programs_platform[@]}"
        --enable-static --disable-shared --disable-doc --disable-debug --enable-small
        --disable-autodetect --disable-everything --disable-avdevice --disable-network --disable-ffplay
        --enable-ffmpeg --enable-ffprobe
        --enable-decoder="$decoders" --enable-encoder="$program_encoders"
        --enable-demuxers --disable-demuxer="$streaming_demuxers" --enable-muxers --disable-muxer="$program_muxers_off"
        --enable-parsers --enable-bsfs --enable-protocol=file,pipe,fd --enable-filter="$program_filters"
        --enable-libmp3lame --extra-cflags="$platform_flags -I$lame_prefix/include" --extra-ldflags="-L$lame_prefix/lib"
    )
    local build=$src/ffmpeg/build-programs-$rid
    local stamp=$build/configure-args.txt
    local config
    config=$(printf '%s\n' "$FFMPEG_TAG" "${args[@]}")
    if [ ! -f "$build/ffprobe$exe" ] || [ "$(cat "$stamp" 2>/dev/null)" != "$config" ]; then
        echo "::group::ffmpeg programs"
        rm -rf "$build"
        mkdir -p "$build"
        # Only the zlib built here: the toolchain has a shared one, which the programs must not need.
        (cd "$build" && PKG_CONFIG_LIBDIR=$zlib_prefix/lib/pkgconfig "$src/ffmpeg/configure" "${args[@]}" | tee configure.out)
        if grep -q "did not match anything" "$build/configure.out"; then
            echo "FFmpeg doesn't know one of the program components listed in build.sh." >&2
            exit 1
        fi
        check_decoders "$build"
        make -C "$build" -j"$jobs" "ffmpeg$exe" "ffprobe$exe"
        printf '%s\n' "$config" >"$stamp"
        echo "::endgroup::"
    fi
}

# Static, in a prefix of its own: only the programs use it.
build_zlib() {
    [ -f "$zlib_prefix/lib/libz.a" ] && return 0
    echo "::group::zlib"
    (cd "$src/zlib" && CFLAGS="-Os" ./configure --static --prefix="$zlib_prefix" && make -j"$jobs" install)
    echo "::endgroup::"
}

# LAME, FFmpeg's MP3 encoder: static, in a prefix of its own, as only the programs use it. The library alone, without
# its own programs and its decoder. The automake tools are off: git gives every file the time of the clone, so make
# would write its generated files again.
build_lame() {
    [ -f "$lame_prefix/lib/libmp3lame.a" ] && return 0
    echo "::group::lame"
    local build=$src/lame/build-$rid host=()
    case "$rid" in
        win-*) host=(--host="$target") ;;
        osx-*) host=(--host="$arch-apple-darwin") ;;
    esac
    rm -rf "$build"
    mkdir -p "$build"
    (cd "$build" && CC="$cc" CFLAGS="-O2 $platform_flags" ../configure ${host[@]+"${host[@]}"} --prefix="$lame_prefix" \
        --enable-static --disable-shared --disable-frontend --disable-decoder \
        && make -j"$jobs" ACLOCAL=: AUTOCONF=: AUTOHEADER=: AUTOMAKE=: install)
    echo "::endgroup::"
}

build_mbedtls() {
    [ -f "$prefix/lib/pkgconfig/mbedtls.pc" ] && return 0
    echo "::group::mbedtls"
    local build=$src/mbedtls/build-$rid
    rm -rf "$build"
    cmake -S "$src/mbedtls" -B "$build" -G Ninja -DCMAKE_BUILD_TYPE=MinSizeRel \
        -DCMAKE_INSTALL_PREFIX="$prefix" -DCMAKE_INSTALL_LIBDIR=lib -DCMAKE_POSITION_INDEPENDENT_CODE=ON \
        -DCMAKE_C_FLAGS="-ffunction-sections -fdata-sections" \
        -DENABLE_PROGRAMS=OFF -DENABLE_TESTING=OFF -DMBEDTLS_FATAL_WARNINGS=OFF \
        -DUSE_STATIC_MBEDTLS_LIBRARY=ON -DUSE_SHARED_MBEDTLS_LIBRARY=OFF
    cmake --build "$build"
    cmake --install "$build"
    echo "::endgroup::"
}

# Makes each .pc file built here list its private dependencies as public ones. On Linux, mpv can't ask pkg-config
# for static linking: that would also pull in the private libraries of the system's PulseAudio, which only exist
# as shared ones. With this, the libraries built here still bring their whole static closure along.
flatten_pkgconfig() {
    local pc
    for pc in "$prefix"/lib/pkgconfig/*.pc; do
        awk '
            /^Requires:/         { sub(/^Requires:/, "");         req = req " " $0; next }
            /^Requires\.private:/ { sub(/^Requires\.private:/, ""); reqp = reqp " " $0; next }
            /^Libs:/             { sub(/^Libs:/, "");             libs = libs " " $0; next }
            /^Libs\.private:/     { sub(/^Libs\.private:/, "");     libsp = libsp " " $0; next }
            { print }
            END { print "Requires:" req " " reqp; print "Libs:" libs " " libsp }
        ' "$pc" | sed 's/,/ /g' >"$pc.flat"
        mv "$pc.flat" "$pc"
    done
}

build_mpv() {
    echo "::group::mpv"
    local build=$src/mpv/build-$rid
    rm -rf "$build"
    local prefer_static=true
    if [ "$cross_system" = linux ]; then
        flatten_pkgconfig
        prefer_static=false
    fi
    local link_extra=""
    if [ "$cross_system" = darwin ]; then
        # mpv compiles osdep/utils-mac.c only with cocoa, which needs its Swift code, but ao_coreaudio calls it
        # (cfstr_from_cstr, cfstr_get_cstr): without it the dylib links but won't load. Built on its own here.
        $cc $platform_flags -Os -I"$src/mpv" -c "$src/mpv/osdep/utils-mac.c" -o "$work/utils-mac-$rid.o"
        link_extra=" $work/utils-mac-$rid.o"
    fi
    # Every optional feature off, then only what an audio-only libmpv needs. LGPL (gpl=false), so the library can
    # ship with Coral as long as it stays a separate, replaceable file.
    local options=(
        -Ddefault_library=shared -Dauto_features=disabled
        -Dgpl=false -Dlibmpv=true -Dcplayer=false -Dbuild-date=false -Dtests=false
        -Dlua=disabled -Dgl=disabled "${mpv_platform[@]}" -Dprefer_static="$prefer_static"
        -Dc_link_args="$platform_flags $mpv_link$link_extra"
    )
    # BUILDINFO.txt lists them, for the LGPL's pointer to how the library was built.
    printf '%s\n' "${options[@]}" >"$work/mpv-options-$rid.txt"
    meson setup "$build" "$src/mpv" --cross-file "$cross" --prefix "$prefix" --libdir lib "${options[@]}"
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
    # mpv links with -undefined dynamic_lookup, so a missing symbol would only show when the library is loaded.
    local unresolved
    unresolved=$(nm -m "$out/$library" | grep "dynamically looked up" || true)
    if [ -n "$unresolved" ]; then
        echo "$library has unresolved symbols:" >&2
        echo "$unresolved" >&2
        exit 1
    fi
}

package_linux() {
    strip --strip-unneeded -o "$out/$library" "$(readlink -f "$src/mpv/build-$rid/$library")"
    local needed
    needed=$(readelf -d "$out/$library" | sed -n 's/.*Shared library: \[\(.*\)\]/\1/p')
    echo "Needs:" $needed
    echo "Newest glibc symbol: $(objdump -T "$out/$library" | grep -o 'GLIBC_[0-9.]*' | sort -uV | tail -1)"
    # glibc, ALSA and PulseAudio, which every desktop has; not libstdc++ or libgcc_s, which are linked in.
    local foreign
    foreign=$(grep -vE '^(libc|libm|libdl|libpthread|librt)\.so\.[0-9]+$|^ld-linux.*\.so\.[0-9]+$|^libasound\.so\.2$|^libpulse\.so\.0$' <<<"$needed" || true)
    if [ -n "$foreign" ]; then
        echo "$library needs libraries a desktop may not have: $foreign" >&2
        exit 1
    fi
}

# Like the library, each program has to run on a bare system.
package_programs() {
    local dir=$out/programs build=$src/ffmpeg/build-programs-$rid program
    mkdir -p "$dir/licenses"
    for program in ffmpeg ffprobe; do
        local file=$dir/$program$exe
        case "$rid" in
            win-*)
                "$target-strip" --strip-unneeded -o "$file" "$build/$program$exe"
                local imports
                imports=$("$target-objdump" -p "$file" | sed -n 's/^\s*DLL Name: //p' | sort -u)
                echo "$program imports:" $imports
                if grep -qi '^lib' <<<"$imports"; then
                    echo "$program needs DLLs that don't ship with Windows: $(grep -i '^lib' <<<"$imports")" >&2
                    exit 1
                fi
                ;;
            osx-*)
                cp "$build/$program" "$file"
                strip "$file"
                codesign --force --sign - "$file"
                local links
                links=$(otool -L "$file" | tail -n +2 | awk '{print $1}')
                echo "$program links:" $links
                if grep -vqE "^(/usr/lib/|/System/Library/)" <<<"$links"; then
                    echo "$program links libraries macOS doesn't have: $(grep -vE "^(/usr/lib/|/System/Library/)" <<<"$links")" >&2
                    exit 1
                fi
                ;;
            linux-*)
                strip --strip-unneeded -o "$file" "$build/$program"
                local needed
                needed=$(readelf -d "$file" | sed -n 's/.*Shared library: \[\(.*\)\]/\1/p')
                echo "$program needs:" $needed
                if grep -vqE '^(libc|libm|libdl|libpthread|librt)\.so\.[0-9]+$|^ld-linux.*\.so\.[0-9]+$' <<<"$needed"; then
                    echo "$program needs libraries a desktop may not have: $needed" >&2
                    exit 1
                fi
                ;;
        esac
        chmod +x "$file"
    done
    cp "$src/ffmpeg/COPYING.LGPLv2.1" "$dir/licenses/ffmpeg-LGPL.txt"
    cp "$src/ffmpeg/LICENSE.md" "$dir/licenses/ffmpeg-LICENSE.md"
    cp "$src/ffmpeg/CREDITS" "$dir/licenses/ffmpeg-CREDITS.txt"
    cp "$src/lame/COPYING" "$dir/licenses/lame-LGPL.txt"
    if [ "$cross_system" = linux ]; then cp "$src/zlib/LICENSE" "$dir/licenses/zlib.txt"; fi
    {
        echo "Coral's ffmpeg and ffprobe for $rid, built $(date -u +%Y-%m-%dT%H:%M:%SZ)"
        printf '%-11s %s %s %s\n' ffmpeg "$(git -C "$src/ffmpeg" describe --tags --always)" "$(git -C "$src/ffmpeg" rev-parse HEAD)" "$FFMPEG_REPO"
        printf '%-11s %s %s %s\n' lame "$LAME_TAG" "$(git -C "$src/lame" rev-parse HEAD)" "$LAME_REPO"
        if [ "$cross_system" = linux ]; then
            printf '%-11s %s %s %s\n' zlib "$(git -C "$src/zlib" describe --tags --always)" "$(git -C "$src/zlib" rev-parse HEAD)" "$ZLIB_REPO"
        fi
        echo "decoders:  $(tr ',' '\n' <<<"$decoders" | wc -l | tr -d ' ') audio decoders, see audio-decoders.txt"
        echo "encoders:  $program_encoders"
        echo "demuxers:  all but $streaming_demuxers"
        echo "muxers:    all but $program_muxers_off"
        echo "parsers:   all"
        echo "bsfs:      all"
        echo "protocols: file, pipe, fd"
        echo "filters:   $program_filters"
        echo "configure options (FFmpeg's configure, one per line):"
        tail -n +2 "$build/configure-args.txt" | sed 's/^/  /'
    } >"$dir/licenses/BUILDINFO.txt"
    ls -l "$dir"
}

package() {
    rm -rf "$out"
    mkdir -p "$out/licenses"
    case "$rid" in
        win-*) package_windows ;;
        osx-*) package_macos ;;
        linux-*) package_linux ;;
    esac

    cp "$src/mpv/LICENSE.LGPL" "$out/licenses/mpv-LGPL.txt"
    cp "$src/mpv/Copyright" "$out/licenses/mpv-Copyright.txt"
    # FFmpeg's LICENSE.md says which license applies to which part, and CREDITS where its copyright holders are.
    cp "$src/ffmpeg/LICENSE.md" "$out/licenses/ffmpeg-LICENSE.md"
    cp "$src/ffmpeg/CREDITS" "$out/licenses/ffmpeg-CREDITS.txt"
    if [ "$cross_system" = linux ]; then
        # The LGPLv3 adds its terms to the GPLv3, so both texts ship.
        cp "$src/ffmpeg/COPYING.LGPLv3" "$out/licenses/ffmpeg-LGPLv3.txt"
        cp "$src/ffmpeg/COPYING.GPLv3" "$out/licenses/ffmpeg-GPLv3.txt"
        cp "$src/mbedtls/LICENSE" "$out/licenses/mbedtls.txt"
    else
        cp "$src/ffmpeg/COPYING.LGPLv2.1" "$out/licenses/ffmpeg-LGPL.txt"
    fi
    cp "$src/libplacebo/LICENSE" "$out/licenses/libplacebo.txt"
    cp "$src/libass/COPYING" "$out/licenses/libass.txt"
    cp "$src/freetype/LICENSE.TXT" "$out/licenses/freetype.txt"
    cp "$src/freetype/docs/FTL.TXT" "$out/licenses/freetype-FTL.txt"
    cp "$src/fribidi/COPYING" "$out/licenses/fribidi.txt"
    cp "$src/harfbuzz/COPYING" "$out/licenses/harfbuzz.txt"

    {
        echo "Coral audio-only libmpv for $rid, built $(date -u +%Y-%m-%dT%H:%M:%SZ)"
        for dir in mpv ffmpeg libplacebo libass freetype fribidi harfbuzz mbedtls; do
            [ "$dir" = mbedtls ] && [ "$cross_system" != linux ] && continue
            local repo_var
            repo_var=$(tr '[:lower:]' '[:upper:]' <<<"$dir")_REPO
            printf '%-11s %s %s %s\n' "$dir" "$(git -C "$src/$dir" describe --tags --always)" "$(git -C "$src/$dir" rev-parse HEAD)" "${!repo_var}"
        done
        echo "decoders:  $(tr ',' '\n' <<<"$decoders" | wc -l | tr -d ' ') audio decoders, see audio-decoders.txt"
        echo "demuxers:  all but $streaming_demuxers"
        echo "parsers:   all"
        echo "protocols: $protocols"
        echo "filters:   $filters"
        echo "FFmpeg configure options (one per line):"
        tail -n +2 "$prefix/ffmpeg-configure.txt" | sed 's/^/  /'
        echo "mpv meson options (one per line):"
        sed 's/^/  /' "$work/mpv-options-$rid.txt"
    } >"$out/BUILDINFO.txt"
    cat "$out/BUILDINFO.txt"
    ls -l "$out/$library"
    package_programs
}

fetch ffmpeg "$FFMPEG_REPO" "$FFMPEG_TAG"
fetch lame "$LAME_REPO" "$LAME_TAG"
build_lame
if [ "$cross_system" = linux ]; then
    fetch zlib "$ZLIB_REPO" "$ZLIB_TAG"
    build_zlib
fi
if [ "$only" = programs ]; then
    build_programs
    package_programs
    exit 0
fi

fetch mpv "$MPV_REPO" "$MPV_TAG"
fetch libplacebo "$LIBPLACEBO_REPO" "$LIBPLACEBO_TAG"
fetch libass "$LIBASS_REPO" "$LIBASS_TAG"
fetch freetype "$FREETYPE_REPO" "$FREETYPE_TAG"
fetch fribidi "$FRIBIDI_REPO" "$FRIBIDI_TAG"
fetch harfbuzz "$HARFBUZZ_REPO" "$HARFBUZZ_TAG"
if [ "$cross_system" = linux ]; then
    fetch mbedtls "$MBEDTLS_REPO" "$MBEDTLS_TAG"
    build_mbedtls
fi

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
build_programs
package
