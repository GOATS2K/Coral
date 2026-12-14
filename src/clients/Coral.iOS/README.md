# Coral for iOS

Native SwiftUI client for Coral, following the "Quiet Y2K" design in `docs/design/ios-prototype`
(`index.html` for the main screens, `screens-native.html` for sign in, playlist and account).
Audio plays through libmpv ([MPVKit](https://github.com/mpvkit/MPVKit)); lock screen and Control Center
controls go through `MPNowPlayingInfoCenter` / `MPRemoteCommandCenter`.

## Build

```bash
brew install xcodegen
cd src/clients/Coral.iOS
xcodegen generate          # Coral.xcodeproj is generated, not checked in
open Coral.xcodeproj       # pick your iPhone and Run
```

Signing uses `DEVELOPMENT_TEAM` in `project.yml`; Xcode must be signed in to that team (Settings → Accounts).

## Layout

- `Coral/API`: REST client and DTOs. Signs in as a native device and keeps the bearer token in the keychain.
- `Coral/Player`: `MPV.swift` wraps libmpv (audio only, exclusive session so iOS shows Now Playing).
  `Player.swift` owns the queue and keeps mpv's playlist at [current, next] for gapless playback.
- `Coral/UI`: screens and design tokens (`Theme.swift`).

## API client

`Coral/API/Generated` is generated from the server's spec (`src/server/Coral.Api/openapi.json`) by
[swift-openapi-generator](https://github.com/apple/swift-openapi-generator), pinned in `openapi/Package.swift`.
Never edit it by hand: change the spec or the config, then regenerate.

```bash
cd src/clients/Coral.iOS
scripts/generate-client.sh                          # from the repo's openapi.json
SPEC=/path/to/openapi.json scripts/generate-client.sh   # from another spec, e.g. a backend branch
```

Only the operations listed under `filter.operations` in `openapi/openapi-generator-config.yaml` are generated: add
an endpoint's operationId there when the app needs it. The script runs `swift run`, which can't run inside
another sandbox (such as an agent's); run it in a normal terminal.

## UI tests

Run against a Coral server with a test user. The simulator can't play sound when the Mac's output is unavailable
(e.g. lid closed), so `CORAL_TEST_MPV_AO=null` swaps mpv's output for a silent real-time one.

```bash
TEST_RUNNER_CORAL_TEST_SERVER=http://localhost:5031 \
TEST_RUNNER_CORAL_TEST_PASSWORD=... TEST_RUNNER_CORAL_TEST_TOKEN=... \
TEST_RUNNER_CORAL_TEST_MPV_AO=null TEST_RUNNER_CORAL_TEST_SHOTS=/tmp/shots \
xcodebuild -project Coral.xcodeproj -scheme Coral -destination 'platform=iOS Simulator,name=iPhone 18 Pro' test
```

To run a throwaway API for this without touching your real library, point its data directory elsewhere:
`CORAL_Paths__Data=/some/scratch/dir dotnet run --project src/server/Coral.Api` (overriding `HOME` does not work on macOS).
Or use CI's: `scripts/ci-server.sh <work dir> <port> <password>` starts one with generated tone albums (`CI Fixture
Album` is the test album), a scanned library and finished sound analysis, so track radio works; the radio tests'
`CORAL_TEST_RADIO_TRACK` and `CORAL_TEST_RADIO_NONE` are in `<work dir>/fixture.env`. The first start downloads
the embedding model from cdn.nectarine.sh.

## Notes from tasks

- CORAL_TEST_THEME for the iOS UI tests must be capitalised ("Light" or "Dark", the ThemeChoice raw values); "light" silently falls back to dark. A SwiftUI system Menu ignores .opacity on an item's label: only .disabled dims an item, and a disabled item takes no tap.
