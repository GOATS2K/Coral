# Versioning

Coral's version tells an app what it can expect from a server.

## Server, Web and Desktop

- The version is major.minor.patch. The `VERSION` file at the repo root sets it for the server, Coral.Web and
  Coral.Desktop (Directory.Build.props, vite.config.ts, create-release.yml).
- **Major** goes up on a breaking API change: an endpoint or field is removed or renamed, or its meaning changes.
- **Minor** goes up when the API gains something and nothing breaks.
- **Major and minor go up at most once per release**, betas included. A pull request that adds to the API raises the
  minor only when `VERSION` still has the major.minor of the newest `v*` tag. When it is already higher, leave it as it
  is. The same goes for the major and a breaking change. `VERSION` never goes down.
- **Patch** is for server fixes.
- Web and Desktop always have the server's exact version.

## Apps that ship on their own (iOS)

- The version is major.minor.app-change, plus a build number in the platform's own build field.
- major.minor is the server version the app needs. Only the server raises them. An app never does on its own.
  Between releases it doesn't tell which additions of the coming version a build needs: use the newest server with it.
- app-change goes up for app-only features and fixes: 1.3.0, 1.3.1, 1.3.2.
- Apps show the build number after the version: "1.4.2 (37)".
- iOS works both out from git when it builds (`src/clients/Coral.iOS/scripts/version.sh`), so no pull request
  bumps them. app-change counts the first-parent commits since `VERSION` last changed that touch
  what is built into the app (`src/clients/Coral.iOS/scripts/app-paths.txt`), so not its tests, scripts or docs. The build number is the first-parent commit count. A shallow clone (CI) shows `VERSION`
  as it is, with no build number.
- A feature that needs new API ships on the server first. The app then moves to that major.minor.

## Compatibility

An app on X.Y works with a server on X.Z when Z >= Y. The server's patch and the app's app-change number never matter.

- The server answers its version at `GET /api/version` (`version`). Apps compare against it.
- `CoralVersion` (src/lib/Coral.Configuration/CoralVersion.cs) has the rule: `TryParse`, `IsNewerThan` and
  `Supports`. Coral.Web's `isNewer` is in src/clients/Coral.Web/src/lib/version.ts.

## The CI check

The `build` job in `.github/workflows/dotnet.yml` runs `.github/scripts/check-api-version.sh`. It compares
`src/server/Coral.Api/openapi.json` with the file at the newest release tag, betas included (`v1.2.3-beta.1`, then
`v1.2.3`), using
[oasdiff](https://github.com/oasdiff/oasdiff):
- A breaking change (oasdiff ERR or WARN) needs a higher major in `VERSION`.
- Any other API change (oasdiff INFO) needs a higher major or minor.
- Edits to summaries and descriptions are no API change.
- `.github/oasdiff-levels.txt` counts a removed optional response field as breaking.
- A beta counts because Desktop users get betas, and Desktop compares its major.minor with a standalone server: what a
  version meant in a beta can't change later. So an API addition after `v2.5.0-beta.1` needs 2.6.0.
- With no release tag, or a tag without openapi.json, the check passes.

To run it locally: install oasdiff, then `.github/scripts/check-api-version.sh` (or `OASDIFF=<path>`). Its test:
`bash .github/scripts/check-api-version.test.sh`.

## Update check

Once a day the server reads the newest release of GOATS2K/Coral from GitHub and answers it as `latest` in
`GET /api/version` (null when unknown, when the check is off or after a failed check). It runs only in a Release build
outside the Development environment. Turn it off with `"UpdateCheck": { "Enabled": false }` in config.json or
`CORAL_UpdateCheck__Enabled=false`.

## Desktop updates

Coral Desktop updates itself with [Velopack](https://github.com/velopack/velopack) from the GitHub releases (task 438):
- Each release has, per RID, the update package `CoralDesktop-<version>-desktop-<rid>-full.nupkg`, the feed
  `releases.desktop-<rid>.json` and its signature `releases.desktop-<rid>.json.sig`. The app reads only these files,
  so the server zips in the same release are never read.
- The feed is signed with an ECDSA P-256 key: the `UPDATE_FEED_KEY` secret of the `release` environment (PKCS#8 PEM,
  made with `openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -pkeyopt ec_param_enc:named_curve`). The app holds the public keys
  (SubjectPublicKeyInfo PEM, the current one and a spare) in `src/clients/Coral.Desktop/Services/UpdateKey.cs` and
  refuses a feed none of them signed. A tag fails, with nothing published, when the secret is missing or its public
  key is not the app's current key.
- A stable version gets stable releases. A pre-release (`2.0.0-beta.1`) also gets newer pre-releases.
- Connected to a standalone server, the app offers an update only when the server supports its major.minor
  (see Compatibility). Otherwise Settings › Updates says which server version it needs.
- A feed counts only for Coral Desktop on its platform: its packages must be `CoralDesktop` for the app's channel
  (`desktop-<rid>`). A correctly signed feed of another platform is refused.
- A database a newer Coral migrated stops an older server: "This music library was opened by a newer Coral. Update
  this server to use it." Before migrations change a database with data, the server copies it with SQLite
  (`VACUUM INTO`, which includes the WAL) to `backups/coral-before-<last migration>.db` (the newest copy only). When
  there is no space for the copy, the server stops before anything changes: "There is not enough space to back up
  the database. Free some space and start Coral again." This applies to the standalone server too: say it in the
  release notes of the first release that has it.
- Debug builds, try copies and copies Velopack didn't install never update themselves.

### The update keys

The app trusts every key in `UpdateKey.Release`: the current one (first) and a spare. The release job signs with the
current one only, and checks that `UPDATE_FEED_KEY` is it. The spare's private half stays offline, never on GitHub.
`UpdateKeyTests` pins each key's SHA-256, so change it there too.

To replace a key (lost, leaked, or old), ship one release that installed apps still trust and that knows the new key:
1. Make a new pair (Git Bash or WSL on Windows, or any shell with OpenSSL 3):
   ```bash
   openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -pkeyopt ec_param_enc:named_curve -out coral-feed-new.pem
   openssl pkey -in coral-feed-new.pem -pubout -out coral-feed-new.pub.pem
   openssl pkey -pubin -in coral-feed-new.pub.pem -outform DER | sha256sum   # for UpdateKeyTests
   ```
2. In `UpdateKey.cs`, make the spare the current key (first) and the new public key the spare. Drop a leaked key.
3. Put the private key of the key that is now current into the secret, from a file, never pasted anywhere:
   `gh secret set UPDATE_FEED_KEY --env release < coral-feed-current.pem`. Keep the new spare's private half offline.
4. Release. Installed apps trust the feed (it is signed with a key they know) and update to a version that trusts the
   new pair. With both private keys lost, installed apps can't update any more: they need a new install by hand.

## Releasing

Change `VERSION` in a pull request and merge it. Then push the matching tag (`v1.1.0` for 1.1.0).
Add `docs/releases/<tag>.md` first to give the release hand-written notes (see `docs/releases/README.md`).
A tag with a suffix on the same version (`v1.1.0-beta.1`) is published as a GitHub pre-release. The server never
offers a pre-release. Desktop on a pre-release also gets newer pre-releases, then the stable release.
