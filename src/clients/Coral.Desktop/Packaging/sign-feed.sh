#!/usr/bin/env bash
# Signs Coral Desktop's update feeds (releases.desktop-<rid>.json) with an ECDSA P-256 key, as the app checks them
# (Services/UpdateKey.cs): openssl dgst -sha256, a DER signature in <feed>.sig.
#   sign-feed.sh key                       writes UPDATE_FEED_KEY (PKCS#8 PEM) to a file only this job can read, prints its path
#   sign-feed.sh check <UpdateKey.cs> <key> fails unless the key's public half is the app's current key
#   sign-feed.sh sign <key> <feed>...      writes <feed>.sig for each feed, and checks it
#   sign-feed.sh release-key <UpdateKey.cs> prints the app's current key (the first PEM in UpdateKey.cs); nothing when none
#   sign-feed.sh fingerprint <public PEM>  the first 16 hex digits of its SubjectPublicKeyInfo's SHA-256 (as --check-package prints)
#   sign-feed.sh cleanup                   deletes the key file (run it after a failure too)
# The secret comes from the environment and never goes to the log. No set -x here.
set -euo pipefail

temp=${RUNNER_TEMP:-${TMPDIR:-/tmp}}
secrets_dir=$temp/coral-feed
key_file=$secrets_dir/feed-key.pem

sha256() { if command -v sha256sum >/dev/null; then sha256sum; else shasum -a 256; fi | cut -d' ' -f1; }

key() {
    if [ -z "${UPDATE_FEED_KEY:-}" ]; then
        echo "The release environment has no UPDATE_FEED_KEY: a release without signed update feeds is never published." >&2
        exit 1
    fi
    mkdir -p "$secrets_dir"
    chmod 700 "$secrets_dir"
    (umask 077 && printf '%s\n' "$UPDATE_FEED_KEY" >"$key_file")
    if ! grep -q -- '-----BEGIN PRIVATE KEY-----' "$key_file" || ! openssl pkey -in "$key_file" -noout 2>/dev/null; then
        echo "UPDATE_FEED_KEY is not a PKCS#8 PEM private key (-----BEGIN PRIVATE KEY-----) without a password." >&2
        exit 1
    fi
    if ! openssl pkey -in "$key_file" -text -noout 2>/dev/null | grep -q 'NIST CURVE: P-256'; then
        echo "UPDATE_FEED_KEY is not a P-256 key." >&2
        exit 1
    fi
    echo "$key_file"
}

release_key() {
    local source=${1:?UpdateKey.cs}
    # The first PEM in the Release array, which ends at "];".
    awk '/string\[\] Release =/ { inside = 1 }
        inside && /-----BEGIN PUBLIC KEY-----/ { on = 1 }
        on { line = $0; sub(/^[ \t"]+/, "", line); sub(/[",]+[ \t]*$/, "", line); print line }
        on && /-----END PUBLIC KEY-----/ { exit }
        inside && !on && /\];/ { exit }' "$source"
}

fingerprint() {
    local pem=${1:?public PEM}
    openssl pkey -pubin -in "$pem" -outform DER | sha256 | cut -c1-16
}

check() {
    local source=${1:?UpdateKey.cs} key=${2:?key file}
    local release ours
    release=$(mktemp)
    release_key "$source" >"$release"
    if [ ! -s "$release" ]; then
        echo "UpdateKey.cs has no release key: commit the public key before a release." >&2
        exit 1
    fi
    ours=$(openssl pkey -in "$key" -pubout | openssl pkey -pubin -outform DER | sha256 | cut -c1-16)
    if [ "$ours" != "$(fingerprint "$release")" ]; then
        echo "UPDATE_FEED_KEY's public key ($ours) is not the app's current key ($(fingerprint "$release"))." >&2
        exit 1
    fi
    rm -f "$release"
    echo "The feed key is the app's current key ($ours)."
}

sign() {
    local key=${1:?key file}
    shift
    local feed public
    public=$(mktemp)
    openssl pkey -in "$key" -pubout -out "$public"
    for feed in "$@"; do
        openssl dgst -sha256 -sign "$key" -out "$feed.sig" "$feed"
        openssl dgst -sha256 -verify "$public" -signature "$feed.sig" "$feed" >/dev/null
        echo "Signed $(basename "$feed")"
    done
    rm -f "$public"
}

cleanup() { rm -rf "$secrets_dir"; }

command=${1:?Usage: sign-feed.sh key | check <UpdateKey.cs> <key> | sign <key> <feed>... | release-key <UpdateKey.cs> | fingerprint <pem> | cleanup}
shift
case "$command" in
    key | check | sign | fingerprint | cleanup) "$command" "$@" ;;
    release-key) release_key "$@" ;;
    *) echo "Unknown command $command" >&2; exit 1 ;;
esac
