# 413: Desktop: "Not played yet" on Home

## Goal

Desktop's Home gets the "Not played yet" card row that iOS has: a random set of albums the user hasn't played.
Plays come from the server's history, so plays on the user's other devices count.

## What iOS does

`HubView.swift` `pickSample()`: from all albums, drop the first 24 of Recently added, drop albums in the phone's play
history, keep albums with a cover, shuffle, take 20. Desktop reads plays from the server.

## Where "played" comes from (the user chose, 2026-12-22)

No endpoint returns every album the user played:
- `GET /api/history/recent` (`HistoryController.RecentlyPlayed`, `HistoryService.GetRecentlyPlayed`): limit 1-100.
  Every play counts, also short ones. A play logged with a `playlistId` is grouped under the playlist, so its album
  is not listed.
- `GET /api/history/albums/most-played`: limit 1-100, and only plays that count (`PlayCounting.Counted`: half the
  track or 4 minutes).
- `GET /api/history/recommendations/albums` leaves out played albums, but it is ranked by sound, needs embeddings
  and is empty without history.
- `SimpleAlbumDto` has no play count or last played date.

Asked the user. Answer: **use `/api/history/recent?limit=100` only.** Played albums = its `Album` entries.
Known limits, accepted:
- With more than 100 albums and playlists in the history, older played albums can show in the row.
- An album played only from a playlist can show in the row.

A server endpoint with all played album ids would remove both limits. That is a separate server task.

## What changes

`HomePageViewModel.Load()` (`ViewModels/Pages.cs`):
- Two more calls, `Api.AllAlbums()` (`/api/albums/all`) and `Api.RecentlyPlayed(100)`, started together with the
  four Home makes today. They stay out of Home's `Task.WhenAll`: they are awaited after it in their own
  `try`/`catch (CoralApiException)`. A failure of either hides only this row, as the Library page does with
  `RecentlyPlayed` (`Pages.cs` `LibraryPageViewModel`). The other rows load as today.
- Candidates: albums with a cover (`Artworks` not null, as iOS), not played (not an `Album` entry in recent), and not
  shown in Recently added, Most played or New to you (the 6 cards of each). Most played is left out by its cards:
  an album whose plays are older than the 100 recent entries is still in Most played, and must not show twice.
- Order: by a random key per album, from a seed the shell picks once per app run (`ShellViewModel.SampleSeed`, set
  in its constructor from `Random.Shared`). Take 6, as the other rows.
  - The same seed gives the same order, so going to another page and back shows the same row. A new app run picks a
    new seed and a new set.
  - A key per album (a hash of seed and id) keeps the order when the pool changes. Play one of the 6 elsewhere and
    the next one moves up. The other 5 stay.
- The row goes through `Add(...)`, which hides an empty row. Every album played (or all of them on Home already):
  the row is hidden. No "See all".
- Cards are `Shell.AlbumCard(a)`, as Recently added, so click, menus and offline dimming are the same.
- Its place: after "New to you", before "Playlists" (approved, see Design).

`ShellViewModel.cs`: the `SampleSeed` property.

Offline: `CoralApi.Get` serves a cached answer when the server can't be reached, so offline Home draws its rows from
the cache. The two new calls are cached the same way, so offline the row shows the set from the cached album list and
history, as the other rows do. When a cache file is missing (the first offline start after the upgrade), only this
row hides, because its calls are optional (see above). Nothing offline-only is added.

Found while building: Home's `Me()` (`api/Auth/me`) is never cached (`CoralApi.CacheFile` skips `api/Auth`), so a
Home page made while the server can't be reached shows "Couldn’t reach the server." on main too. This task leaves
that as it is. The offline test keeps `api/Auth/me` answering and takes the rest from the cache, so it checks the
rows' cached answers.

### Speed

The two calls run in parallel with the four Home already makes. On the coral server `albums/all` takes about 5 ms
(34 albums, 16 KB) and `history/recent?limit=100` about 5 ms, close to `albums/recently-added`. I measure Home's
load (navigate to Home until `IsLoading` is false, median of 10) on main and on the branch against the coral server,
with a live test, and put both numbers in the PR. If `albums/all` turns out to be the slowest call, the shell keeps
the album list for the app run (the played set is read again each visit).

Measured (`NotPlayedYetViewTests.HomeLoadTime`, coral server, 34 albums, median of 10 loads, 3 runs each, alternated):
main 29.5, 29.6, 29.3 ms; branch 28.8, 29.5, 28.9 ms. No change, so the shell keeps no album list.

## Design (approved: after New to you)

The row is the existing card row (`CardSection` / `CardRow`), title "Not played yet", 6 cards. Copy:
- — → "Not played yet" (section header)

The user chose the place after New to you: Recently added, Most played, New to you, Not played yet, Playlists. The
two discovery rows sit together. Playlists stays last.

During the build, `docs/design/web/README.md` "Home" gets the rule:
- — → "Not played yet: 6 albums with a cover the user hasn't played on any device, in a random order picked once
  per app run. Albums in Recently added, Most played or New to you are left out. The row sits after New to you. It is hidden
  when every album was played."

The design shots come from `tests/clients/Coral.Desktop.Tests/NotPlayedYetViewTests.cs`, which puts the row in
from the test. During the build it renders the real row from the view model.

## Files

- `src/clients/Coral.Desktop/ViewModels/Pages.cs`: Home's row.
- `src/clients/Coral.Desktop/ViewModels/ShellViewModel.cs`: `SampleSeed`.
- `tests/clients/Coral.Desktop.Tests/NotPlayedYetTests.cs` (new): unit tests on the fake API.
- `tests/clients/Coral.Desktop.Tests/NotPlayedYetViewTests.cs`: screenshots on the coral server.
- `docs/design/web/README.md`: the Home rule.

## Tests

`NotPlayedYetTests` (fake API from `Make.Api()`, `ViewShell.Create`):
- Played and unplayed: albums in `RecentlyPlayed` don't show, unplayed ones with a cover do; a playlist entry
  doesn't hide anything; albums without a cover don't show.
- No repeats: an album in Recently added's 6, Most played's 6 or New to you's 6 doesn't show; with more than 6
  recent albums, the 7th can show. A Most played album that is not in `RecentlyPlayed` (its plays are older than the
  100 entries) still doesn't show.
- Every album played: no "Not played yet" section.
- Going away and back: Home, then Albums, then Home again gives the same 6 cards in the same order. A second shell
  (a new app run) with a different seed gives another order.
- 6 cards at most, and the row sits after New to you.
- Offline from the cache: a real `CoralApi` with a cache folder and an unreachable server (all but `api/Auth/me`), where the cache has the
  answers of Home's four existing calls but not `api/albums/all` or `api/history/recent?limit=100`. Home loads with no
  error, its other rows show, and there is no "Not played yet". With those two answers in the cache too, the row
  shows from them.
- A failure of `AllAlbums` or `RecentlyPlayed` on the fake API hides only this row.

`NotPlayedYetViewTests` (coral server, `CORAL_VIEW_OUT`): Home in dark and light with the real row, which sits after
New to you.
A live timing test (skipped without `KIRUNA_SERVICE_CORAL_URL`) for the before/after numbers.

## Assumptions

- "Not in Recently added" (and Most played, New to you) means the 6 cards Home shows (iOS skips 24, but Desktop's row shows 6).
- Albums without a cover are left out, as on iOS.
- 6 cards, as the other Home rows at desktop width.

## Open questions

None.
