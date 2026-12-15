# 227. App copy follows the copy rule: desktop

## Goal
Build the Coral.Desktop lines of the approved list in `docs/plans/226-app-copy-follows-the-copy-rule-the-list.md`,
word for word. Text only: no layout or behaviour change. No new texts. Texts that break the rule but are not in the
list go in the report.

## What changes (before → after, line numbers from plan 226)
- **2** `Views/MainWindow.axaml:166` offline card: the second run "What’s already loaded keeps playing, and Coral
  reconnects on its own." → cut. "Can’t reach {server}." and Try again stay.
- **3** `ViewModels/States.cs:33` Offline pill: "Coral can’t reach {server}. Downloaded music plays; the rest comes back
  when it reconnects." → "Coral can’t reach {server}. Only downloaded music plays until Coral reaches the server."
- **5** `Api/CoralApi.cs:199`: "This server hasn’t been set up yet. Use Coral’s web UI to complete setup." → "This
  server isn’t set up yet. Finish setting it up in a browser."
- **9** `Api/CoralApi.cs:213`: "Wrong username or password." → "Username or password is incorrect"
- **10** `Api/CoralApi.cs:480, :618`: "The server sent something this app doesn’t understand." → "Coral couldn’t read the
  server’s answer. Update the app and the server."
- **11** `Views/HomeView.axaml:28`: "Point Coral at the folder on the server where your music lives. It finds new files
  on its own after that." → "Add the folder on the server that has your music. Coral adds new files from it."
- **12** `ViewModels/Pages.cs:60`: "Play a few albums and music you haven’t heard yet that sounds like them will show up
  here." → "Play a few albums. New music like them appears here."
- **14** `Views/NowPlayingPanel.axaml:60`: "Coral hasn’t analysed how this track sounds yet. Similar tracks show up here
  once it has." → "Similar tracks appear here after Coral analyses this track."
- **16, 17** `ViewModels/Menus.cs:140, :286, :287`: "Go to Album" → "Go to album", "Go to Artist" → "Go to artist"
  (doc comments too).
- **18** `ViewModels/Menus.cs:359` toast: "Can’t start radio right now" → "Can’t start radio. Try again."
- **19** `Playback/RemoteControl.cs:344`: "Pick up where it stopped." → "Continue here from where it stopped."
- **21–23** `ViewModels/LibraryPages.cs:330–332`:
  - "Tracks you favourite show up here. Click ♡ in the player, on Now playing or in any track’s ··· menu." → "No
    favourite tracks yet. Click ♡ in the player, on Now playing or in any track’s ··· menu."
  - "Albums you favourite show up here. Click ♡ on any album." → "No favourite albums yet. Click ♡ on any album."
  - "Artists you favourite show up here. Click ♡ on any artist." → "No favourite artists yet. Click ♡ on any artist."
- **26** `ViewModels/Settings.cs:355`: "More is faster but uses more of the server’s processor. The server has {n} cores."
  → "More is faster. It uses more of the server’s processor. The server has {n} cores."
- **27** `Views/HiddenTracksView.axaml:15`: "Coral leaves these tracks out of More like this, radio and playlist
  suggestions." → "These tracks don’t appear in More like this, radio or playlist suggestions."
- **28** `ViewModels/ArtistNames.cs:34` (no suggestions): "Coral checks your library for artists you can merge." → "No
  artists to merge." ("Coral found artists you can merge." stays.)
- **30** `ViewModels/ArtistNames.cs:191` Merge dialog: "All {n} releases will be under {name}. Your music files aren’t
  changed, and you can unmerge in Settings." → "All {n} releases move to {name}. You can undo this in Manage artists."
  With 1 release: "1 release moves to {name}. You can undo this in Manage artists." (as the web, #231)
- **31–33** `ViewModels/ArtistNames.cs:240–249` Make one artist dialog:
  - no name typed: "Your music files aren’t changed." → cut (empty body; the box keeps its 44px min height, so the
    dialog does not jump).
  - name typed: "Tags reading “{name}” stay one artist on every rescan. Your music files aren’t changed." → "Tracks
    tagged “{name}” will show as one artist."
  - from a suggestion: "{n} tracks move to {name}, and tags reading “{tag}” stay one artist on every rescan. {artist}
    keeps their solo tracks. Your music files aren’t changed." → "{n} tracks move to {name}. {artist} keeps their solo
    tracks." (the 2+ artists form "A and B keep their solo tracks." stays the same shape).
    With 1 track: "1 track moves to {name}." (as the web, #231)
- **37** `Views/DownloadsView.axaml:217`: "Ask shows the quality choice each time. Downloads keep playing when Coral can’t
  reach the server." → "With Ask, you choose the quality each time. Downloads play when you’re offline."
- **39–43** `ViewModels/Dialogs.cs:75–91` Audio engine dialog:
  - Lead "libmpv is the library Coral plays audio with." → "Coral needs libmpv to play music."
  - Elsewhere "You can still browse and play on your other devices." → "You can browse and play on your other devices."
  - Load failed → "Coral needs libmpv to play music. It didn’t load, so music can’t play on this computer. You can
    browse and play on your other devices."
  - Start failed → "Coral needs libmpv to play music. It didn’t start, so music can’t play on this computer. You can
    browse and play on your other devices."
  - Not found → "Coral needs libmpv to play music on this computer. You can browse and play on your other devices."

Code comments that quote an old text (e.g. `States.cs:12`, the Menus doc comments) are updated to match. The design
READMEs already have the new words (#226); a grep found no old desktop text left in `docs/design`.

## Tests (`tests/clients/Coral.Desktop.Tests`)
- Update the assertions that quote old texts: `TrackRadioTests.cs:98, :99, :140`, `TrackRadioViewTests.cs:94`,
  `StateTests.cs:109, :218`, `MenuTests.cs` (Go to album/artist, lines 30–200), `ArtistNamesTests.cs:77, :113, :141`,
  `RemoteControlTests.cs:453`, `HiddenTracksViewTests.cs:48`, `DownloadTests.cs:496`.
- Add asserts for texts with no test yet: Audio engine dialog bodies (3 kinds), Make one artist body (empty name,
  typed name), Favourites tracks/artists empty lines.
- `dotnet test tests/clients/Coral.Desktop.Tests`, and a grep that no old line is left in `src/clients/Coral.Desktop`.
- New `CopyViewTests.cs` draws the changed screens and saves them to `CORAL_VIEW_OUT`.
- Screenshots with real music (`ViewShell.Create(await RealServer.SignIn())`, `CORAL_VIEW_OUT`): Home, a track menu
  (Go to album/artist), Now playing with More like this, Settings › Sound analysis, Hidden tracks, Manage artists,
  the merge dialog, Downloads. Fake data (`Make.Api()`) for states the server can't show: offline card and pill,
  empty Home, empty Favourites tabs, radio toast, device offline banner, Audio engine dialog, Make one artist.

## Coral test server checks (first desktop task with it)
- `KIRUNA_SERVICE_CORAL_URL` is set in the box: `http://coral:5000`.
- `bun .kiruna/check-coral-service.ts` passes: health 200, sign-in as `kiruna`, 31 albums, recommendations 200.
- `RealServerViewTests` saves `real-home.png` and `real-album.png` with real covers. Sign-in through the `coral` host
  name works from the test.

## Open questions
- Line 31 cuts the Make one artist body when no name is typed, so the dialog shows an empty line there. Keep it empty
  (as listed), or hide the text box?
- "Coral found artists you can merge." (Manage artists with suggestions) is not in the list and stays.
