# 551: The music you play in any Coral app is scrobbled to Last.fm

Each user connects their own Last.fm account in Settings, on the web and on desktop. From then on the server sends every
play that counts, from every app. The iPhone's plays go along. The old plugin goes.

## In the app now

I ran this branch's API on the test library (300 tracks), with the web app on it.

- Settings has nothing about Last.fm.
- I played "Waterlogged" (6:57). After 25 seconds the play was in the database with its start time and 0 listened seconds.
  The web app sends the seconds when the play counts, on pause and at the end. Nothing goes to Last.fm.
- The API has an older try: `GET /api/integrations/lastfm` answers "not connected", and `…/authorize` answers 400 "Save
  your Last.fm API key first." Each user would need an own API key. No app uses these calls.
- That try needs Last.fm to send the browser back to Coral's address. The server inside Coral Desktop has no address.
- `HistoryService.OnPlayCounted` runs once for each play that starts to count. It is empty and waits for this task.
- `GET /api/Configuration` (admins) answers the whole config without the JWT secret. A new secret would show there.

Last.fm's documentation (an archived copy, last.fm refuses this box) says:

- 50 plays in one request. Only tracks longer than 30 seconds, after half the track or 4 minutes.
- Errors 11 and 16: send again later. Error 9: the user must connect again.
- An answer can ignore single plays: 1 artist, 2 track, 3 too old, 4 too new, 5 the day's limit is reached.
- The documentation names no 14 days, only "too old". 14 days is what the task says, and the plan uses it. Plays that
  Last.fm calls too old are not sent again.

## The key

| Where the server comes from | Its Last.fm key |
|---|---|
| A release: server zip, Coral Desktop, the release's Docker image | Coral's own, put in when it is built |
| Any build with `LastFm` in its configuration | The configured one. It wins |
| A fork, a developer's build or the image of main, not configured | None. Settings shows no Last.fm card |

**Your own server** is built from main, so it takes the key from its configuration. In `config.json` (Docker:
`/config/config.json`, else `~/.config/Coral/config.json`, on Windows `%APPDATA%\Coral\config.json`), then restart Coral:

```json
"LastFm": { "ApiKey": "…", "SharedSecret": "…" }
```

Or as environment variables: `CORAL_LastFm__ApiKey` and `CORAL_LastFm__SharedSecret`. `docs/hosting.md` gets the same.

- **In the build:** `Directory.Build.targets` turns the environment variables `LASTFM_API_KEY` and `LASTFM_SHARED_SECRET`
  into assembly metadata of Coral.Api, as it does for the commit date. Coral.Desktop has the same Coral.Api inside. They
  are never on a command line, so no build log has them. When they are empty, nothing is added.
- **In the workflows:** `create-release.yml` gives the two secrets to `server.yml` and `desktop.yml` only when the ref is a
  `v*` tag. Pull requests and runs by hand get empty values. Only the "Package" steps have them in their environment.
- **Docker:** there is no release image today. `server-image.yml` builds main only. It also becomes callable, and the
  release calls it on a tag. It pushes `ghcr.io/goats2k/coral:<version>` and `:release` (the newest release, betas too).
  `:latest` stays main.
  - The secrets come in with `RUN --mount=type=secret,…,env=…` on the publish step. The layer history and the build
    arguments don't have them.
  - Docker's cache ignores secrets. A release could take main's cached layer, without the key. So the release passes the
    build argument `CORAL_RELEASE=<version>` before that step, and writes no cache (main's cache is public).
  - `:release` first exists when the next `v*` tag is built. So `README.md` and `docs/hosting.md` keep `:latest` in this pull
    request, and their command works all the time. They change to `:release` after beta 3 has made the image (see "Next tasks").
- **Check:** the release's check starts each server zip. On a tag with the secrets it also asks for the Last.fm state and
  fails when it is `Unavailable`. The run's summary says "Last.fm key: yes" or "no".
- The key can be read out of a released app, as any shipped key.

## What changes

### 1. The data

- `TrackPlay.Scrobble`, a new nullable column: null, `Sending` or `Done`. No second list of plays: the plays waiting for
  Last.fm are one query.
- `UserIntegration.Config` for `LastFm` becomes `{ Username, SessionKey, SendFrom, Offer }`. The migration deletes the old
  `LastFm` rows: they hold keys of the older try and have no `SendFrom`.
- **A play waits for Last.fm when:** it is the user's, it started at or after `SendFrom` and in the last 14 days, it has a
  listened time and counts (`PlayCounting.Counted`), its track is longer than 30 seconds, and `Scrobble` is null.
- Plays from older apps without a listened time are never sent: the server can't know if they count.

### 2. Connecting

Last.fm's desktop sign-in, for both apps. It needs no address of Coral.

1. `POST /api/integrations/lastfm/connect`: the server gets a token from Last.fm (10 s limit) and answers the address of
   Last.fm's page. 424 when Last.fm can't be reached: the web app reads a 502 as Coral itself being away.
2. The app opens the page. The web opens the tab in the click and then gives it the address, so the browser allows it.
3. The worker asks Last.fm every 3 s if the user allowed it, for 10 minutes. Then it saves the name and the session key.
   The token belongs to the signed-in Coral user on the server, so the account can only go to that user.
4. Meanwhile the app reads `GET /api/integrations/lastfm` every 2 s.

- A new connection: `SendFrom` is now, `Offer` is on.
- The same Last.fm name after "No longer connected": `SendFrom` stays, so the plays in between are sent.
- `GET` answers `{ state, username, recentPlays, recentDays }`. The state is `Unavailable`, `NotConnected`, `Waiting`, `Connected` or
  `Disconnected`. `recentPlays` is the offer's count, null when there is no offer. `recentDays`
  is 14: the rule is one number in the server (`LastFmAccounts.MaxAgeDays`), and the apps' offer names it from there.
- `POST …/recent-plays` with `{ send }` answers the offer. Yes moves `SendFrom` 14 days back. Both end the offer.
- `DELETE …/lastfm` cancels the waiting or disconnects. When the user then connects, plays still in `Sending` become
  `Done`, so they never reach another account.
- The session key is in no answer and no log. It is as safe as the database, which it is stored in.

### 3. Sending

`ScrobbleWorker`, one loop that reads a channel. It is the only code that talks to Last.fm after connecting, so there are
no locks. `HistoryService` only writes to the channel: a slow Last.fm never slows a play.

- **Now playing:** a play logged in the last 5 minutes (the existing `LivePlayWindow`) and not over yet. One try. When
  several wait for one user, only the newest is sent.
- **Plays:** when a play counts, at start, after connecting, and every 5 minutes while something failed. Oldest first, 50
  at a time, one user after another. One user's error doesn't stop the others. A disconnect stops the next batch.
- **Artist:** the artist tag exactly as it is in the file (`Track.ArtistTag`), also for now playing. The main artists joined
  with ", " only when there is no tag. Last.fm has a page for each spelling: "Malaky & Satl" is not "Malaky, Satl".
- Sent: artist, track, album, album artist, number, length, and the
  time the play started.

**Once, and never lost:**

1. The batch is marked `Sending` in the database, then sent.
2. Last.fm answers: accepted or ignored (1 to 4) becomes `Done`. The day's limit (5) becomes null and waits an hour.
3. Last.fm answers an error, or can't be reached at all: null again. Errors 8 and 16 can come after Last.fm took the plays,
   so those stay `Sending` (see 4). Error 9 also removes the session key: "No longer connected". Error 6 (a bad
   request) becomes `Done` with a warning, or it would block the plays behind it.
4. No answer, or Coral stopped in between: the plays stay `Sending`. After a minute, and before it sends more, the worker reads the user's
   recent tracks from Last.fm (`user.getRecentTracks`) and compares the start times. Found becomes `Done`, the others null.
   When Last.fm refuses to show them (a private profile), they become `Done`: never twice comes first.

A play waits at most 14 days.

**A track that leaves the library and returns** (an unplugged drive): `TrackMemory` saves its plays as JSON and makes
them again when the file is back. Its `Play` record, `Remember` and `Recall` carry `Scrobble`:

- `Done` comes back as `Done`: not sent again.
- `Sending` comes back as `Sending`: the worker looks at Last.fm first, as in step 4. This also covers a track that
  leaves while its play is on the way.
- Null comes back as null: sent if it is still inside the 14 days. While the track is away, its plays wait.
- Plays saved before this change have no `Scrobble` and read as null. That is right: none was ever sent.

### 4. The apps

The card is in this commit, without data. After approval:

- **Web:** `Settings.tsx` loads the state, and the buttons call the API. `schema.d.ts` is generated.
- **Desktop:** `LastFmViewModel` does the same through `ICoralApi`, and opens the page as Updates opens a release. It also
  works with the server inside the app. `Models.g.cs` is generated.
- A server without this feature answers no state: no card.

### 5. What goes

- `src/plugins/Coral.Plugin.LastFM`, and it goes from `Coral.sln`. `LastFmClient` makes the plugin's calls with the same
  fields, signature and answers. It is async, POST only, sends batches and reads errors. One file of about 145 lines does it,
  where the plugin's service and answer types have about 400. It uses `HttpClient`, so the RestSharp package goes.
- The older try: `IntegrationsController`, `IntegrationService`, `LastFmIntegrationService` and their DTOs.
- `PlaybackService` and `TrackPlaybackEventEmitter`: only the plugin listened.
- The plugin host stays. It is a feature of its own, and removing it is not this task.

The removed API calls are breaking. No release since 0.2.1 has them as a promise, and `VERSION` is already 2.1.0, so the
version check passes.

## Copy

All new, web and desktop:

- — → "Last.fm" (header)
- — → "Not connected"
- — → "Coral can send the tracks you play to Last.fm."
- — → "Connect"
- — → "Couldn’t reach Last.fm. Try again."
- — → "Waiting for Last.fm"
- — → "Allow Coral on the Last.fm page."
- — → "Cancel"
- — → "Coral sends the tracks you play to Last.fm."
- — → "Disconnect"
- — → "Send the last 14 days"
- — → "86 plays. Last.fm shows a play twice if another app sent it too."
- — → "Skip"
- — → "Send"
- — → "No longer connected"
- — → "Connect again to send your plays."

## Design

One card between Key and BPM and About, in the look of the GPU and Updates cards, so there are no new styles but the
offer's line. The rules are in `docs/design/web/README.md` › Settings › Last.fm. The offer is in the card: it stays until it
is answered, also when the page was closed. On the web, the check mark in these cards was grey. It now has the brand text
colour, as the rules say. This changes the GPU card and Sound analysis too.

## Files

- Server: `Coral.Services/LastFm/LastFmClient.cs` (sign, POST in the body, read errors), `LastFmAccounts.cs`,
  `Coral.Api/Workers/ScrobbleWorker.cs`, `Controllers/LastFmController.cs`, `Coral.Dto/Integrations/LastFmDto.cs`,
  `HistoryService.cs`, `Indexer/TrackMemory.cs`, `CoralServer.cs`, `ServiceCollectionExtensions.cs` (server and CLI).
- Data and config: `TrackPlay.cs`, a migration, `ServerConfiguration.cs`, `ConfigMigrator6.cs` (config version 7),
  `ConfigurationController.cs` (its answer has no Last.fm key, and a save keeps the stored one).
- Apps: `LastFm.tsx`, `Settings.tsx`, `queries.ts`, `index.css`; `LastFm.cs`, `Settings.cs`, `SettingsView.axaml`,
  `CoralApi.cs`.
- Build: `Directory.Build.targets`, `Dockerfile`, `create-release.yml`, `server.yml`, `desktop.yml`, `server-image.yml`,
  `check-server.py`.
- Docs: `docs/hosting.md` (where the key goes), `docs/design/web/README.md`, `CLAUDE.md` (the plugin's lines).

## Tests

No test reaches Last.fm: a fake `HttpMessageHandler` answers, and no test build has a key.

- **`Coral.Services.Tests`:** the signature against a known value (`artist[10]` before `artist[1]`), errors, which plays
  wait (30 seconds, 14 days, no listened time, `SendFrom`), the config migration.
  In `IndexerServiceTests.Memory.cs`: a track leaves and returns after its play was sent, and the play is still `Done` and
  doesn't wait for Last.fm. The same with `Sending` and with null.
- **`Coral.Api.Tests`:**
  - The worker: one play is sent once with its start time. Two reports at once send one play.
  - No answer, then found at Last.fm: not sent again. Then not found: sent. A stop between the mark and the answer.
  - Offline, then back: all waiting plays go, oldest first. The day's limit. Error 9.
  - Two users: each play goes with its own session key. Disconnect, then another account.
  - A Last.fm that never answers doesn't slow `POST /api/history/plays`.
  - The offer: nothing old is sent without a yes.
  - The artist: "Malaky & Satl" from the tag, for plays and now playing. The joined main artists without a tag.
  - The session key and the secret are in no API answer (`/api/Configuration` too) and no log line.
- **Code that uses it:** `HistoryServiceTests`, `HistoryListenedTests`, `HistoryControllerTests`, `ConfigMigrationTests`.
- **Web:** `e2e/last-fm.spec.ts` with the mocked API: connect, cancel, the offer, no longer connected, no key.
  `settings.spec.ts` and `gpu.spec.ts` again.
- **Desktop:** a view model test and a view test for each state. `Coral.Desktop.EmbeddedTests` for connecting inside the app.
- **Build:** `dotnet publish` with a made-up key: the state is `NotConnected`, and the log doesn't have the key. Without a
  key: `Unavailable`. This box has no Docker, so the image is first built on GitHub.
- The whole suite runs in the pull request's checks.
- **By hand, with a real account:** you, on your server, after the merge. A box has no key.

## Decided by the user

- The Docker tag `:release` is the newest release, and `:latest` stays main.
- The two secrets are repository secrets, given out only on `v*` tags. Both are set.
- The user wants to send their plays from 19 December on, so this must be on their server by 1 January.

## Next tasks

- iOS: the Last.fm row in Settings.
- After beta 3 is released: check that `docker pull ghcr.io/goats2k/coral:release` works, then change the command in
  `README.md` and `docs/hosting.md` from `:latest` to `:release`. Until then, people who follow it get main's image, without the card.

## Size

About 855 lines of new app code, without tests and generated files: server 525, web 110, desktop 220. About 1,150 lines of
app code go. Workflows and build: about 80 lines.
