# 228. App copy follows the copy rule: iOS

## Goal
Coral.iOS shows the approved texts from `docs/plans/226-app-copy-follows-the-copy-rule-the-list.md`, word for word.
Text only: no layout or behaviour change. No new texts. The iOS design README already has the new texts (#226).

## What changes (line numbers from the #226 list)
All files are in `src/clients/Coral.iOS/Coral`.

| # | File | Before → after |
|---|------|----------------|
| 4 | `UI/SignInView.swift:183` | "Please enter a valid server address" → "Enter a valid server address" |
| 5 | `UI/SignInView.swift:193` | "This server hasn’t been set up yet. Use Coral’s web UI to complete setup." → "This server isn’t set up yet. Finish setting it up in a browser." |
| 7 | `UI/SignInView.swift:196` | "Something went wrong signing you in. Check your server logs for details." → "Couldn’t sign in. Check the server log." |
| 6 | `API/CoralAPI.swift:27` | "This server hasn’t been set up yet. Finish setup in Coral on the web first." → "This server isn’t set up yet. Finish setting it up in a browser." |
| 9 | `API/CoralAPI.swift:25` | "Wrong username or password." → "Username or password is incorrect" |
| 10 | `API/CoralAPI.swift:157` | "The server sent something this app doesn’t understand." → "Coral couldn’t read the server’s answer. Update the app and the server." |
| 8 | `App/AppModel.swift:362` | "The server didn’t return a token." → "Couldn’t sign in. Try again." |
| 14 | `UI/NowPlayingView.swift:369` | "Coral hasn’t analysed how this track sounds yet. Similar tracks show up here once it has." → "Similar tracks appear here after Coral analyses this track." |
| 15 | `UI/LibraryPages.swift:199` | "Coral hasn’t analysed how this album sounds yet. Similar albums show up here once it has." → "Similar albums appear here after Coral analyses this album." |
| 16 | `UI/LibraryPages.swift:934` | "Go to Album" → "Go to album" |
| 17 | `UI/LibraryPages.swift:940, :945` | "Go to Artist" → "Go to artist" |
| 18 | `UI/LibraryPages.swift:972` | "Can’t start radio right now" → "Can’t start radio. Try again." |
| 19 | `App/RemoteControl.swift:243` | "Pick up where it stopped." → "Continue here from where it stopped." |
| 20 | `UI/PlaylistViews.swift:336` | "You can also add tracks with Add to playlist in any track’s ··· menu." → "Or use Add to playlist in any track’s ··· menu." |
| 21 | `UI/CollectionPages.swift:158` | "Tracks you favourite show up here. Tap ♡ on Now playing or in any track’s ··· menu." → "No favourite tracks yet. Tap ♡ on Now playing or in any track’s ··· menu." |
| 22 | `UI/CollectionPages.swift:165` | "Albums you favourite show up here. Tap ♡ on any album." → "No favourite albums yet. Tap ♡ on any album." |
| 23 | `UI/CollectionPages.swift:172` | "Artists you favourite show up here. Tap ♡ on any artist." → "No favourite artists yet. Tap ♡ on any artist." |
| 25 | `UI/SettingsView.swift:880` | "Folders on the server that Coral watches for music. New files show up on their own." → "Folders on the server with your music. Coral adds new files from them." |
| 26 | `UI/SettingsView.swift:986` | "More is faster but uses more of the server’s processor. The server has {n} cores." → "More is faster. It uses more of the server’s processor. The server has {n} cores." |
| 27 | `UI/SettingsView.swift:545` | "Coral leaves these tracks out of More like this, radio and playlist suggestions." → "These tracks don’t appear in More like this, radio or playlist suggestions." |
| 34 | `UI/SettingsView.swift:301` | "Mobile data is also used in Low Data Mode." → "Low Data Mode uses the Mobile data quality." |
| 35 | `UI/SettingsView.swift:319` | "Original quality plays your files as they are. AAC uses less data. Choose its bitrate below." → "Original quality plays your files as they are. AAC uses less data." |
| 36 | `UI/DownloadsView.swift:284` | "Ask lets you choose Original quality or AAC each time. Downloads keep playing when you’re offline." → "With Ask, you choose the quality each time. Downloads play when you’re offline." |
| 38 | `UI/DownloadsView.swift:103` | "This {track\|album} is already compressed, so Coral downloads it as it is." → "This {track\|album} downloads in its original quality." |

- Code comments that quote "Go to Album" / "Go to Artist" (`SearchView.swift:37`, `NowPlayingView.swift:401`,
  `LibraryPages.swift:929–930`) get the new case, so a grep for the old text finds nothing.
- Server messages (44–54) were built in #226. The app shows them as the server sends them: nothing to change here.
- Widgets, the Live Activity (`Shared/DownloadActivity.swift`, `CoralWidgets`), the intent (`CoralIntents`) and the
  accessibility labels have no line from the list. Checked by grep: no change.

## UI tests
`CoralUITests/CoralUITests.swift` looks for "Go to Album" and "Go to Artist" at :435, :1000–1001, :1114, :1123–1126.
They get "Go to album" / "Go to artist". :1593 already matches `BEGINSWITH "Go to album"` on the player menu; with the
track menu now using the same words, it still finds the player menu item (only that menu is open). Line :435 is in
`testTrackRadioOffline`, not in CI's smoke list. CI's smoke tests (`testWrongPasswordShowsError` and the rest in
`.github/workflows/ios.yml`) look for "Username or password is incorrect", which stays. No unit test checks a changed text.

## How I test it
- Run `.kiruna/setup-ios.sh`, build with `kiruna-xcodebuild build-for-testing`.
- Grep: no old line is left in `src/clients/Coral.iOS`.
- Start CI's fixture server (`scripts/ci-server.sh` on a free port, its own work dir). Run the changed UI tests
  (`testGoToAlbumFromSearch`, `testGoToAlbumFromPlayer`, `testTrackRadioOffline`) and CI's smoke list against it.
- Screenshots: a throwaway UI test (not committed) with `CORAL_TEST_SHOTS` against that server shoots sign-in
  (invalid address), track menu, More like this empty, album More like this empty, empty playlist, the three empty
  Favourites tabs, Settings (Playback, Music folders, Sound analysis, Hidden from recommendations) and the Downloads
  sheet. The repo has no `#Preview`s, so the real app against the fixture server is the screenshot source.
- Play on "saturn went offline" (line 19): `testPlayOn` (CoralUITests.swift:218–323) already reaches this banner and
  saves `play-on-went-offline`. It needs the fake "saturn" device (`CORAL_TEST_FAKE_DIR`: a SignalR client steered
  through a `cmd` file, logging to `log`), and that fake is not in the repo. I write a small stand-in in the task folder,
  outside the repo and not committed. It joins as "saturn", takes over playback and quits on `quit`.
  Built: the SignalR client package was not in the offline NuGet cache, so the stand-in is a Bun script that speaks
  SignalR's JSON protocol over a WebSocket. It answers only `quit`, so the throwaway shot test does testPlayOn's last
  steps (Play on saturn, quit, wait for the banner) in place of the whole `testPlayOn`.
- Radio failure toast (line 18): `testTrackRadioOffline` can't show it. Offline, `startRadio` shows "You’re offline"
  and sends no request. The toast needs a failed radio request while the app is online. To force it with no app change,
  the throwaway shot test points `CORAL_DEBUG_SERVER` at a small proxy in the task folder (bun, a free port). It
  forwards every request to the fixture server and answers 500 for `/api/…/radio`. Then Start radio shows
  "Can’t start radio. Try again." and I shoot it.
- No-token (line 8) and the bad-answer error (line 10) need a broken server. I check them by reading the code.
- Stop the fixture server, the proxy and the stand-in by PID at the end.

## Found, not in the list (report only, not changed)
- `UI/HubView.swift:269` "Play a few albums. Artists you play often show up here." · idiom ("show up").
- `UI/CollectionPages.swift:373` "Albums and playlists you play show up here." · idiom ("show up").

## Open questions
- None. The list's iOS form of line 21 says "Tap ♡ on Now playing or in any track’s ··· menu.", which is the build.
