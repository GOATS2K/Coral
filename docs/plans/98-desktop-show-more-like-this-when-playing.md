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

## Players stay consistent (the user, 2026-12-14)

"I need the iOS and desktop players to behave consistently." The players do not all match yet. This task covers
More like this; Up next belongs to task #99.
- **More like this in the player:** both seed from the last 10 tracks the user queued (any context, playlists
  included), rank shared tracks first, drop queued and played tracks, show 10 then Show more (+10, up to 90), and
  autoplay from it. Already the same; tests pin it for a playlist start.
- **A tapped More like this row in the player:** both use PlayRecommendation (plays now, never joins Up next).
  Already the same.
- **Up next while playing from a playlist: different today, owned by #99.** Desktop's Up next
  (`NowPlayingViewModel`) lists the tracks after the playing one. iOS shows the start of the playlist. Task #99
  fixes iOS. Desktop already behaves the way #99 will make iOS behave, so this task does not touch Up next.
- **A row in the playlist page's More like this:** iOS replaces the queue with that one track
  (`player.play(tracks: [t], from: p.name)`). It has no playback context and isn't logged against the playlist.
  Its hub context is `Other` with the playlist name (`RemoteControl.hubContext`). Desktop does the same:
  `Player.Play([track])` with a new `PlaybackContextKind.Other` that carries only the playlist name. `Player.Hub`
  maps it to `HubContextKind.Other` with that name, and `FromHub` maps it back, so other devices see the same
  context from both apps. Like iOS, the playlist page's Play does not turn into Pause for it.
  - **"Playing from"** (`PlayingFromPlace` in `Menus.cs`): returns null for `Other`, as for every other unknown
    kind today. The player bar title shows no "Playing from" tooltip, and clicking it opens the track's album.
    iOS matches this: it keeps the source name only for the hub (`hubContext`) and shows it on no screen. The
    context has no id, so there is no page to open.
  - **`FromHub`:** `Other` with a non-empty name becomes `PlaybackContextKind.Other` with that name. `Other`
    with no name stays null, as today. That covers what Desktop's Queue context already sends: `Other` with an
    id and no name.
  - More like this in the player then reseeds from that track on both.

## Board (approved)

- `docs/design/web/boards/AvaPlaylistMoreLikeThis.html` and `AvaPlaylistMoreLikeThisLight.html` (1440×900).
  Copied from `WebPlaylist`, with the W3 playlist page, the rows without ··· (rule "Track rows lose the ···").
- Listed in `docs/design/web/README.md` as Round W20. **Approval is not pending:** the user approved the designs
  on 2026-12-14 ("The designs are approved"). The W20 header now says so, and the boards stay as drawn.
- The click behaviour is the one open point (see Open questions). It doesn't change the boards: they show no
  click result. The W20 line about the click is updated once the user answers.
- Section: margin 48 above, header "More like this" 22/700 with a 36px glass refresh circle on the right
  ("New recommendations"). Rows are the playlist's 52px rows (40px art, title, artist, duration) plus a 32px glass
  + circle ("Add <title> to this playlist"). Once added it becomes an accent circle with ✓ ("<title> added").

## Behaviour

- Loads after the playlist itself (like the album page's similar albums), so the tracks show first.
- Shows 10 rows, then the "Show more" pill: +10 each time, up to the server's 50. Refresh resets it to 10.
- Click (or Enter) on a row: by default, plays that one track as a new queue, with the `Other` context named after
  the playlist, as iOS does (see "Players stay consistent"). This replaces the user's queue, so it is an open
  question; the build uses this default unless the user picks otherwise. The player's More like this then reseeds from it.
- +: `AddToPlaylist(playlistId, [track])`. The row turns ✓ and the playlist's track list and details line update
  from the returned playlist. The ✓ rows stay until refresh. A failed add goes through `Shell.Guarded`, as the menus' Add to
  playlist does (logged, or the offline state when the server is unreachable), and the row keeps its +.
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
- `src/clients/Coral.Desktop/Playback/Player.cs`: `PlaybackContextKind.Other` (name only), mapped to and from
  `HubContextKind.Other` in `Hub` and `FromHub`.
- `src/clients/Coral.Desktop/Views/PlaylistView.axaml`: the section under the track list (header, rows using
  `TrackCoverRow` plus the + circle, the empty line, Show more).
- `src/clients/Coral.Desktop/Views/TrackCoverRow.axaml(.cs)`: a `Trailing` slot after the duration, for the + circle.
- `src/clients/Coral.Desktop/Views/Styles.axaml`: the accent ✓ style (`Button.plain.addRec.added`).
- `src/clients/Coral.Desktop/Theme/Icons.cs`: a `Refresh` glyph (Plus and Check already exist).
- `tests/clients/Coral.Desktop.Tests/PlaylistMoreLikeThisTests.cs` and `PlaylistMoreLikeThisViewTests.cs`: new.
- Docs: the boards and the README entry (in this commit).

## Tests (tests/clients, NSubstitute `ICoralApi` from `Fakes.cs`)

- The page loads recommendations after its tracks; the first 10 show, and Show more adds 10 up to 50.
- An empty list sets the empty line; an empty playlist never calls the endpoint; offline hides it.
- + calls `AddToPlaylist` with that track, sets `Added`, and the page's `Tracks` and `Details` update.
  A failed add leaves `Added` false.
- Refresh calls the endpoint again, clears ✓ and resets to 10.
- Clicking a row makes a one-track queue with that track. Its context is `Other` with the playlist name, and the
  hub command carries `HubContextKind.Other` with that name (as iOS). `FromHub` turns it back into the same context; a
  nameless `Other` (the Queue context) still gives null. `PlayingFromPlace` returns null for it.
- Player parity with iOS, on the desktop `Player` with a fake API:
  - playing a playlist (context Playlist) seeds More like this from its last 10 tracks, and `Recommendations`
    is filled, without queued or played tracks;
  - 10 shown, Show more adds 10 up to 90;
  - PlayRecommendation plays the track next and leaves Up next as it was;
  - after a playlist-page row starts a one-track queue, More like this reseeds from that track.
- The real view, headless (`PlaylistMoreLikeThisViewTests`): the header, 10 + circles with their names,
  refresh and Show more; + turns into the ✓. `CORAL_VIEW_OUT=<dir>` also saves a PNG of it.
- Run with `dotnet test tests/clients/Coral.Desktop.Tests` during the build, on the default click behaviour. If the user picks the other option, the click test changes to `PlayRecommendation` (current track, queue kept) and runs again.

## Open questions

- **Click on a playlist-page More like this row.** Default (iOS, and what the build does unless you say
  otherwise): it replaces your queue with that one track. The other option is the W20 README text as drawn: it
  plays now and your queue carries on after it (`PlayRecommendation`, as in the Now playing panel). If you pick
  that one, iOS would need the same change to stay consistent.
- If the player's More like this is still empty while a playlist plays on your machine, I need a repro (server,
  playlist): the code path is the same as for albums, on both apps.
