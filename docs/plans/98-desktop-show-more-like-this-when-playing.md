# 98: Desktop: More like this for playlists

QA note: "Desktop: Player doesn't show 'more like this' in playlists."

## What iOS does, and what Desktop is missing

- **Playlist page (iOS R19PlaylistRecs):** `PlaylistViews.swift` `recsSection` shows "More like this" under the
  playlist's tracks, from `GET /api/playlists/{id}/recommendations` (`Playlists.swift` `recommendations`). Each row
  plays on click and has a + that adds it to the playlist (a ✓ once added). A refresh circle asks again. With no
  results it reads "Coral hasn’t analysed these tracks yet." It is hidden for an empty playlist and while editing.
- **Player (Up next / More like this):** on iOS this does not use the playlist endpoint. `Player.swift` `reseed()`
  seeds from the last 10 queued tracks, whatever the queue was started from. Desktop's `Player.Reseed()` does the
  same, and the Now playing panel shows the result for any context, playlists included.
- **So Desktop is missing the playlist page section.** `PlaylistView.axaml` and `PlaylistPageViewModel` stop after
  the track list, and `ICoralApi` has no call for the playlist endpoint. The player side already works the same
  way as iOS. A test will pin that down (see Tests). If that test shows a real gap, I fix it in the player too.

## Goal

The desktop playlist page shows More like this under its tracks, as iOS does. It is built like the desktop's
other More like this list (Now playing panel): 10 rows, then a "Show more" pill.

## Board (needs approval)

- `docs/design/web/boards/AvaPlaylistMoreLikeThis.html` and `AvaPlaylistMoreLikeThisLight.html` (1440×900).
  Copied from `WebPlaylist`, with the W3 playlist page, the rows without ··· (rule "Track rows lose the ···").
- Listed in `docs/design/web/README.md` as Round W20 (proposed). It goes into `approved-boards.txt` once approved.
- Section: margin 48 above, header "More like this" 22/700 with a 36px glass refresh circle on the right
  ("New recommendations"). Rows are the playlist's 52px rows (40px art, title, artist, duration) plus a 32px glass
  + circle ("Add <title> to this playlist"). Once added it becomes an accent circle with ✓ ("<title> added").

## Behaviour

- Loads after the playlist itself (like the album page's similar albums), so the tracks show first.
- Shows 10 rows, then the "Show more" pill: +10 each time, up to the server's 50. Refresh resets it to 10.
- Click (or Enter) on a row: `Player.PlayRecommendation`. It plays now and never joins the queue (README rule
  "More like this"), the same as the Now playing panel.
- +: `AddToPlaylist(playlistId, [track])`. The row turns ✓ and the playlist's track list and details line update
  from the returned playlist. The ✓ rows stay until refresh. A failed add shows the error toast the menus use and
  keeps the +.
- Right-click on a row opens the normal W4 track menu (no "Remove from playlist").
- Empty result: one line, "Coral hasn’t analysed these tracks yet." (iOS copy, 15/20 secondary).
- Hidden for an empty playlist, and offline (W7) since it needs the server. A failed request hides the section.

## Files

- `src/clients/Coral.Desktop/Api/CoralApi.cs`: `RecommendationsForPlaylist(Guid id, ct)` on `ICoralApi` and
  `CoralApi` (`GET api/playlists/{id}/recommendations`).
- `src/clients/Coral.Desktop/ViewModels/LibraryPages.cs`: on `PlaylistPageViewModel`, add `MoreLikeThis` rows,
  `HasMoreLikeThis`, `NoMoreLikeThis`, `CanShowMore`, `ShowMoreCommand`, `RefreshRecommendationsCommand` and
  `Extras` (the album page's pattern). Add a small `PlaylistRecommendationViewModel` (the `TrackRowViewModel`,
  `Added`, `AddCommand`). The track-row building moves into one method, so Load and Add share it.
- `src/clients/Coral.Desktop/Views/PlaylistView.axaml`: the section under the track list (header, rows using
  `TrackCoverRow` plus the + circle, the empty line, Show more).
- Possibly `Theme/Icons.cs`: a refresh glyph and a plus glyph, if they are missing.
- `tests/clients/Coral.Desktop.Tests/PlaylistMoreLikeThisTests.cs`: new.
- Docs: the boards and the README entry (in this commit).

## Tests (tests/clients, NSubstitute `ICoralApi` from `Fakes.cs`)

- The page loads recommendations after its tracks; the first 10 show, and Show more adds 10 up to 50.
- An empty list sets the empty line; an empty playlist never calls the endpoint; offline hides it.
- + calls `AddToPlaylist` with that track, sets `Added`, and the page's `Tracks` and `Details` update.
  A failed add leaves `Added` false.
- Refresh calls the endpoint again, clears ✓ and resets to 10.
- Clicking a row plays it through `PlayRecommendation`: it is current, and the queue keeps its entries.
- Player: playing a playlist (context Playlist) seeds More like this from its tracks, so `Recommendations` is
  filled when the API returns tracks. This guards the QA note's player reading.
- Run with `dotnet test tests/clients/Coral.Desktop.Tests` (after the user approves the board).

## Open questions

- Click on a row: I use the More like this rule (plays now, not queued). iOS's playlist page instead replaces the
  queue with that one track. Say if you want the iOS behaviour.
- No toast after +; the ✓ is the feedback, as on iOS. A "Added to <playlist>" toast with Undo is possible.
- If the QA note meant the Now playing panel and it really is empty when playing a playlist, I need a repro
  (server, playlist). The code path is the same as for albums.
