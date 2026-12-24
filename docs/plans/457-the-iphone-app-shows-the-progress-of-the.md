# 457: The iPhone app shows the progress of the sound analysis on Home, and how long it will take

## In the app now

I built the app on main, signed in as the admin on the `coral` service (585 tracks), and sent every album to
`POST /api/albums/{id}/analyse` so a full analysis ran (585 waiting, 4 at once). That was the wrong server for a fresh
analysis run (CLAUDE.md: use `.kiruna/scratch-api.sh`). Every later run uses the script's copy.

- **Home** showed the usual rows. Nothing says that an analysis runs.
- **Settings › Sound analysis** showed "Analysing new tracks · 39 of 585" and the bar. No time left showed. The page
  works out its own time from the rate since the page opened ("About 40 min left", "About 3 h left"), so it shows
  nothing at first, and different words from web and desktop.
- **Settings › Music folders**, Scan all folders now: the row went "Scanning", then "Checked now". The scan found
  nothing new and ended in about 2 s, so I didn't catch the "Scanning · 0 of 0" frame from #447's QA. The code shows
  it: `FolderScanState.reading` writes "Scanning · \(done) of \(total)" also when `expectedTracks` is 0. Coral.Web
  writes "Scanning" then (`folderStatus` in `src/lib/folders.ts`).

The `coral` service runs main's server, which doesn't send `secondsLeft` yet.

## Goal

The iPhone app gets what task 454 built for web and desktop, with the same words and rules:

1. Settings › Sound analysis shows the server's time left: "About 2 h 45 min left".
2. Home shows the first analysis in a card. It says the music is ready to play, and how far the analysis is.
3. A Music folders scan with no total yet reads "Scanning", as on web.

## Builds on #454

#454 (PR #351) is in main now, and main is merged into this branch. `secondsLeft` (`int?`) is in `openapi.json`, and
`scripts/generate-client.sh` adds it to the iOS client. The field is optional, so the app keeps working with a server
without it: no time left shows, and Home's card shows the count.

## Rules (the same as web and desktop, from #454)

- **Admins only.** `GET /api/sound-analysis` is admin-only (`app.role == .admin`).
- **Appears** when analysis runs, at least 100 tracks wait, and fewer tracks are analysed than wait
  (`analysing && remaining >= 100 && analysed < remaining`).
- **Once shown** it stays while tracks remain, also through the short pauses of a first scan. The phone keeps the
  "shown" flag per server, so a relaunch past the halfway point still shows it.
- **Goes** when no track waits (that also clears the "shown" flag), after 1 minute of `analysing: false`, or on Hide.
- **Hide** closes it for good on this phone, per server.
- **Time**: "About 2 h 45 min left" from `secondsLeft`, written with `durationText` ("24 sec", "39 min", "2 h"). Until
  the server sends it, the card shows the count ("6,200 of 27,000") and Settings shows no line.
- Offline, the card doesn't show.

## What changes

### Home card (designed, see the screenshots)

Under the large title, 16pt above, 28pt to Recently added (Home's section spacing), on the 16pt margin. Only with
albums on Home: the empty library and loading states are unchanged.

- Glass surface (radius 16), at least 64pt tall, padding 16 on the left and 4 on the right.
- A 22pt progress ring, 2.5pt line: analysed of all tracks, in the text colour over the track token.
- "Your music is ready to play." (subheadline semibold), then "Coral is finding music that sounds alike ·
  About 2 h 45 min left" (subheadline, dim, monospaced digits). The time never breaks across lines.
- A 44pt ✕ button, VoiceOver "Hide". The text reads as one VoiceOver element.

### Model and polling

- `AnalysisNotice` (new, `Coral/App/AnalysisNotice.swift`): `@MainActor @Observable`. It holds the last status,
  the shown and closed flags (UserDefaults, keyed by server URL: small settings), and when analysis went idle.
  `notice` (fraction and progress text, or nil) is worked out when a status comes in, so `body` only reads it.
  The rule itself is a plain function, `AnalysisNoticeRule.decide(status:shown:closed:idleFor:)`, like web's
  `analysisNotice`, for unit tests.
- Reads `GET /api/sound-analysis` while Home is on screen: at once on appear, on coming back to the foreground and
  after a library load, then every 10 s while tracks remain or analysis runs, and every minute while idle. iOS has no
  library hub, so the minute reads are how an idle Home learns that an analysis started. It stops when Home is off
  screen or the app is in the background (code rules: polling only serves the screen). Not for non-admins, not once
  closed. (Changed in the build: the plan stopped the reads on an idle answer. The UI test showed that a Home opened
  just before an analysis starts never showed the card.)
- `HomePage` reads the model in place of the design's `homeAnalysisNotice` environment value, which goes.

### Settings › Sound analysis

- `SoundAnalysisPage` shows "About \(durationText(secondsLeft)) left" in the existing line under the bar (footnote,
  accessoryDim), only while `secondsLeft` is set.
- The app's own estimate (`timeLeft(done:total:)` and `start`) goes.
- The progress card is now its own view, `SoundAnalysisProgress(status:timeLeft:)`, so a preview can draw it.

### Music folders

- `FolderScanState.text`: `.reading` with a total of 0 reads "Scanning".

### Docs

- `docs/design/ios/README.md`: the analysis card under Notices and Home, the time-left line under Settings.

## Files

- `Coral/API/Generated/*` (from `scripts/generate-client.sh`)
- `Coral/App/AnalysisNotice.swift` (new), `Coral/App/AppModel.swift` (holds it; `-uitest-reset` clears its flags)
- `Coral/UI/AnalysisNoticeCard.swift` (new, designed), `Coral/UI/HubView.swift` (`HomePage`)
- `Coral/UI/AnalysisNoticeDesign.swift` (new, previews), `CoralTests/Shots/ShotCases.swift`
- `Coral/UI/Settings/SoundAnalysisPage.swift`, `Coral/UI/Settings/MusicFoldersPage.swift` (the `SoundAnalysis`
  alias moves to the model), `Coral/App/FolderScan.swift`
- `CoralTests/AnalysisNoticeTests.swift` (new), `CoralTests/FolderScanTests.swift`
- `CoralUITests/AnalysisNoticeUITests.swift` (new)
- `docs/design/ios/README.md`

## Tests

- **Unit** (`AnalysisNoticeTests`, fake statuses and a fake clock): appears for a first analysis; not for 40 new
  tracks; not for a new folder on a big library (analysed ≥ remaining); not while `analysing` is false with every
  track waiting; once shown it stays past the halfway point and through a short pause; goes after 1 minute idle; goes
  and clears the flag when nothing remains; closed stays closed; the text with and without `secondsLeft`; flags per
  server.
- **Unit** (`FolderScanTests`): `.reading(done: 0, total: 0)` reads "Scanning".
- **Real server**: the branch's own API from `.kiruna/scratch-api.sh` (after the merge it has #454's `secondsLeft`),
  on its own copy of the test library. Fresh analysis runs happen only there: set 1 track at once, send every album
  to `POST /api/albums/{id}/analyse`, and wait until `secondsLeft` comes (about 2 minutes). The shared `coral` service
  runs main's server, never sends `secondsLeft`, and gets no more analysis runs from this task. In the Mac task's
  sandbox the server crashes (exit 139) when CoreML starts, so the scratch server runs with
  `CORAL_Inference__Device=Cpu` there. (Since #512 Coral uses the CPU there by itself: see that plan.)
- **UI test** (`AnalysisNoticeUITests`) against the script's URL and token (`CORAL_TEST_SERVER`,
  `CORAL_TEST_DEBUG_TOKEN`): Home shows the card during the run, Hide closes it, a relaunch keeps it closed.
  Settings › Sound analysis shows "About … left" once the server sends it. The test starts the analysis with the
  API, so it runs only against a scratch server; it skips without `CORAL_TEST_ANALYSE=1`.
- **Shots**: `analysis-home`, `analysis-home-count`, `analysis-settings` in `ViewShots`, light and dark; and the real
  app on the script's server during an analysis.

## Copy (before → after)

Home:
- — → "Your music is ready to play."
- — → "Coral is finding music that sounds alike · About 2 h 45 min left"
- — → "Coral is finding music that sounds alike · 6,200 of 27,000" (until the time is known)
- — → "Hide" (the ✕ button's VoiceOver label)

Settings › Sound analysis:
- "About 40 min left", "About 3 h left", "About a minute left" (the app's own guess) → "About 2 h 45 min left"
  ("About 39 min left", "About 2 h left", "About 24 sec left"), from the server

Settings › Music folders:
- "Scanning · 0 of 0" → "Scanning"

## Design

Designed in code on this branch, rendered with `ViewShots` (fake data: task 385's design library and a 27,000-track
first analysis). `AnalysisNoticeCard` is the real view. `HomePage` draws it only when the design's
`homeAnalysisNotice` environment value is set, so the app doesn't show it yet. (Built: the value is gone, and the
previews set the model with `AnalysisNotice.design`.) The Settings change is only the line's
text: the design shot draws the real `SoundAnalysisProgress`.

## Open questions

- The card uses the glass surface of Home (the web card uses its card fill). Is that right for iOS?
