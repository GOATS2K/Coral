#!/usr/bin/env bash
# Runs the package check (Coral.Desktop --check-package, Services/PackageCheck.cs) on a package (unpacked, or the AppImage), with new
# data folders and a copy of the test music.
#   check-package.sh <Coral folder | Coral.app | coral-desktop-*.AppImage> <tests/Content>
# A Coral folder is the app's own folder, or a Velopack install with the app in current/ (the portable zip, Setup).
# CORAL_CHECK_DATA=<folder> keeps the data folders and the music there, so a second run (check-update.sh, after an
# update) uses the same data.
# The test tracks last 2 s and sound analysis needs 60 s, so one 80 s track is made with the package's own ffmpeg.
# An AppImage runs as it is: mounted with FUSE, or with APPIMAGE_EXTRACT_AND_RUN=1 where there is no FUSE.
set -euo pipefail

package=${1:?package folder or Coral.app}
content=${2:?test music}
work=$(mktemp -d)
exe=""
case "$package" in
    *.AppImage)
        chmod +x "$package"
        app=("$(cd "$(dirname "$package")" && pwd)/$(basename "$package")")
        # Only for making the long track: the package's ffmpeg, extracted (the check itself runs the AppImage).
        (cd "$work" && "${app[0]}" --appimage-extract usr/bin/ffmpeg >/dev/null)
        ffmpeg=$work/squashfs-root/usr/bin/ffmpeg
        ;;
    *)
        if [ -d "$package/Contents/MacOS" ]; then dir=$package/Contents/MacOS
        elif [ -d "$package/current" ]; then dir=$package/current
        else dir=$package; fi
        [ -f "$dir/Coral.Desktop.exe" ] && exe=.exe
        app=("$dir/Coral.Desktop$exe")
        ffmpeg=$dir/ffmpeg$exe
        ;;
esac

data=${CORAL_CHECK_DATA:-$work}
music=$data/music
mkdir -p "$data/data" "$data/desktop"
if [ ! -d "$music/Package check" ]; then
    mkdir -p "$music/Package check"
    cp -R "$content/." "$music/"
    made_track=yes
fi
# Windows paths for the Windows app and its ffmpeg (Git Bash on the runner): Git Bash doesn't turn every POSIX path
# argument into a Windows one for a native program, so the first run of ffmpeg.exe couldn't open /tmp/....
native() { if [ -n "$exe" ] && command -v cygpath >/dev/null; then cygpath -w "$1"; else echo "$1"; fi; }

first=$(find "$music" -name '*.flac' | sort | head -1)
[ -z "${made_track:-}" ] || "$ffmpeg" -hide_banner -loglevel error -stream_loop 39 -i "$(native "$first")" -map 0:a:0 -map_metadata -1 \
    -metadata title="Long tone" -metadata artist="Coral" -metadata album="Package check" -metadata track=1 \
    -c:a flac "$(native "$music/Package check/01 - Long tone.flac")"

export CORAL_Paths__Data CORAL_DESKTOP_DATA
CORAL_Paths__Data=$(native "$data/data")
CORAL_DESKTOP_DATA=$(native "$data/desktop")

status=0
"${app[@]}" --check-package "$(native "$music")" >"$work/check.log" 2>&1 || status=$?
# The check's own lines; the server's log is in check.log.
grep -E '^(update key: |Music folders already added: |Server started|Scanned |Read |ffmpeg: |ffprobe: |Transcoded |Sound analysis |libmpv |Check )' "$work/check.log" || true
if [ "$status" -ne 0 ] || ! grep -q '^Check passed' "$work/check.log"; then
    echo "::group::The app's log"
    cat "$work/check.log"
    echo "::endgroup::"
    echo "The check failed with exit code $status." >&2
    exit 1
fi
