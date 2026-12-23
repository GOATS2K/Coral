# Velopack's vpk for package.sh and pack-macos.sh (sourced): pinned and checked by the SHA-512 of its NuGet package,
# installed from that file only, and run with .NET 11 (it targets up to .NET 10).
#   install_vpk <folder>     then: vpk <arguments>
VPK_VERSION=1.2.161
VPK_SHA512=359f48f056f0973e1b1cf971bd67862b1dd35c21147f801d3c78541e2769a6033708a56dd5b1801c7add0630a36344b5ba892997ad2f03cf3dc00ccedbf8b19b

install_vpk() {
    vpk_dir=$1
    mkdir -p "$vpk_dir/feed"
    local nupkg=$vpk_dir/feed/vpk.$VPK_VERSION.nupkg sum
    curl -fsSL -o "$nupkg" "https://api.nuget.org/v3-flatcontainer/vpk/$VPK_VERSION/vpk.$VPK_VERSION.nupkg"
    if command -v sha512sum >/dev/null; then sum=$(sha512sum "$nupkg"); else sum=$(shasum -a 512 "$nupkg"); fi
    [ "${sum%% *}" = "$VPK_SHA512" ] || { echo "vpk $VPK_VERSION does not have the pinned SHA-512." >&2; exit 1; }
    cat >"$vpk_dir/nuget.config" <<CONFIG
<?xml version="1.0" encoding="utf-8"?>
<configuration><packageSources><clear /><add key="vpk" value="$vpk_dir/feed" /></packageSources></configuration>
CONFIG
    dotnet tool install vpk --version "$VPK_VERSION" --tool-path "$vpk_dir/tool" --configfile "$vpk_dir/nuget.config" >/dev/null
}

vpk() { DOTNET_ROLL_FORWARD=Major "$vpk_dir/tool/vpk" "$@" --yes --skip-updates; }
