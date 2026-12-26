# Shared by the package scripts (Coral.Desktop's and Coral.Api's Packaging/package.sh): the lines of
# licenses/SOURCES.txt that name the LGPL sources. Source this file, then call the functions.

# The sources in a BUILDINFO.txt (lines "<name> <version> <commit> <url>"), two lines each.
sources_of() {
    grep -E '^[a-z0-9]+ +[^ ]+ +[0-9a-f]{40} ' "$1" | awk '{ printf "  %-11s %s, commit %s\n  %11s %s\n", $1, $2, $3, "", $4 }'
}

# The header: sources_header <title> <repo> <commit> <this package's script>
sources_header() {
    echo "$1"
    echo
    echo "Built from https://github.com/$2/tree/$3"
    echo "The build scripts and their options are in that commit:"
    echo "  src/tools/libmpv-build: build.sh (the configure and meson options), versions.sh (the pinned sources),"
    echo "    audio-decoders.txt, and Dockerfile.windows and Dockerfile.linux (the toolchains)"
    echo "  $4 (this package)"
}

# The ffmpeg and ffprobe paragraph: sources_ffmpeg <the package's licenses folder>
sources_ffmpeg() {
    echo "ffmpeg and ffprobe (LGPL 2.1 or later; licenses/ffmpeg), from these sources."
    echo "The exact configure options are in licenses/ffmpeg/BUILDINFO.txt."
    sources_of "$1/ffmpeg/BUILDINFO.txt"
}
