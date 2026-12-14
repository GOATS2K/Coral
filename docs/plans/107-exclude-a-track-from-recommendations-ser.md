# 107. Exclude a track from recommendations (server + web)

## Goal
QA note from the user: users want to exclude a track from recommendations, and manage the excluded tracks in
Settings. Each user has their own list. An excluded track never shows up in that user's recommendations.
This task covers the server and Coral.Web. Desktop and iOS come later.

## What changes

### Database (`src/lib/Coral.Database.Models`, `src/lib/Coral.Database`)
- New entity `ExcludedTrack : BaseTable` with `TrackId`/`Track` and `UserId`/`User`, like `FavoriteAlbum`.
  `CreatedAt` (from `BaseTable`) orders the Settings list, newest first.
- `CoralDbContext`: `DbSet<ExcludedTrack> ExcludedTracks`, a unique index on `(UserId, TrackId)`, cascade delete
  from `Track` and `User`, and the same per-user query filter favourites use
  (`HasQueryFilter(e => e.UserId == CurrentUserId)`).
- EF migration `ExcludedTracks` (`dotnet ef migrations add ExcludedTracks --project src/lib/Coral.Database`).

### Services (`src/lib/Coral.Services`)
- New `IRecommendationExclusionService` / `RecommendationExclusionService` (registered in
  `ServiceCollectionExtensions`), for the signed-in user (`CurrentUserId`, as `FavoritesService` does):
  - `Task<ExclusionResult> Add(Guid trackId)`: `NotFound` when no track has that id; adding twice is fine.
  - `Task<ExclusionResult> Remove(Guid trackId)`: `NotFound` when the track isn't on the list.
  - `Task<List<ExcludedTrackDto>> List()`: newest first, with artworks mapped.
  - `ExclusionResult` is an enum (`Done`, `NotFound`), like `FavoriteResult`.
- **The one filter:** `LibraryService.GetRecommendationsForTrack` drops excluded track ids before it maps the
  result (one query on `ExcludedTracks`, the query filter makes it the signed-in user's). Everything that
  recommends tracks goes through it, so they all get the filter:
  - `GET /api/tracks/{id}/recommendations` (More like this, and web autoplay, which uses that list),
  - `GET /api/playlists/{id}/recommendations` (`UserPlaylistService.GetRecommendations`),
  - track radio from PR #131 / task 97 (`GetRadioForTrack` calls `GetRecommendationsForTrack`). **#131 has not
    merged** (checked `origin/main` on 2026-12-14). If it merges first, I rebase and add a radio test; if not,
    its radio inherits the filter when it lands, and the radio test goes into whichever PR lands second.
  - The seed track itself is not filtered: playing or starting radio from a track you excluded still plays it.
- Album recommendations (`/api/albums/{id}/recommendations`, `/api/history/recommendations/albums`) list
  albums, not tracks, and are cached per album for all users. They stay as they are (see open questions).

### DTOs (`src/lib/Coral.Dto`)
- `ExcludedTrackDto`: `SimpleTrackDto Track`, `ArtworkDto? Artworks` (the shape the playlist entries use),
  `DateTime ExcludedAt`. The service builds it from `ProjectToSimpleTrackDto` and `PlaylistArtwork.ByAlbum`, so it
  needs no new Mapperly mapping.

### API (`src/server/Coral.Api`)
- New `RecommendationExclusionsController`, `[Authorize]`, route `api/recommendations/excluded-tracks`:
  - `GET` → `200 List<ExcludedTrackDto>`.
  - `PUT {trackId}` → `200`, or `404 ApiError("No track has that id.")`.
  - `DELETE {trackId}` → `200`, or `404 ApiError("This track isn’t excluded.")`.
- `openapi.json` regenerated (or edited by hand to the generated shape if the swagger step can't run here, as
  #131 did), then `bun generate-client` writes `src/clients/Coral.Web/src/api/schema.d.ts`.

### Web (`src/clients/Coral.Web`), Round W22 in `docs/design/web/README.md`
- `src/state/atoms.ts`: `excludedTrackIdsAtom` (a `Set<string>`), loaded once after sign-in from the GET.
- `src/lib/recommendations.ts` (new): `hideFromRecommendations(track)` / `recommendAgain(track)`: call the API,
  update the atom, show the toast with Undo (the W4 toast, 8 s), and on hide drop the track from
  `moreLikeThisAtom` and drop its not-yet-played autoplay items from the queue.
- `src/lib/menus.tsx`: `trackMenu` gets a last group (before "Remove from playlist") with "Don’t recommend this
  track" or, for an excluded track, "Recommend this track again". The track menu becomes 272px wide.
  The queue menu and player bar ··· are unchanged (no board for them).
- **Overlap with #97 (track radio):** #97 adds "Start radio" after Add to queue in the same `trackMenu`, and its
  boards don't show this plan's item (nor these boards its item). #97 has not merged (checked 2026-12-14). If it
  merges before this PR, I rebase, keep "Start radio" in `trackMenu`, and redraw `WebTrackMenuDontRecommend` and
  `WebTrackMenuRecommendAgain` (with Light) from the combined menu, 272px wide. If this PR lands first, #97 updates
  its `WebTrackMenuRadio` boards to show both items and keeps the 272px width.
- `src/pages/Settings.tsx` + `src/App.tsx`: a "Hidden from recommendations" row (count) under Sessions, and a page
  at `/settings/hidden-tracks` with the list, a "Recommend again" pill per row, and the empty state.
- `src/ui/icons.tsx`: a circle-slash glyph.

## Boards (web, `docs/design/web/boards`, plain `.html` loading images from `../art/`, each with a Light variant)
- `WebTrackMenuDontRecommend.html`: the track menu with "Don’t recommend this track".
- `WebTrackMenuRecommendAgain.html`: the same menu on an excluded track.
- `WebDontRecommendToast.html`: "Hidden from recommendations" toast with Undo.
- `WebSettingsHiddenRow.html`: Settings with the new row.
- `WebHiddenTracks.html`: the Settings page listing hidden tracks.
- `WebHiddenTracksEmpty.html`: the same page with nothing hidden.

## Tests
- `tests/lib/Coral.Services.Tests/RecommendationExclusionTests.cs` (in-memory SQLite, `TransactionTestBase`):
  - add, list (newest first), remove; adding twice keeps one row; unknown track → `NotFound`; removing a track
    that isn't excluded → `NotFound`.
  - lists are per user: Bob's exclusions don't hide anything for Alice (`SignIn`, as `FavoritesPerUserTests`).
  - deleting a track removes its exclusion (cascade).
- Filter tests (`LibraryServiceTests` style, `IEmbeddingService` substituted): an excluded track is left out of
  `GetRecommendationsForTrack`; the seed still works when it is itself excluded; `UserPlaylistService.GetRecommendations`
  leaves it out (real `LibraryService`, not a substitute); radio too once #131 is in.
- Endpoint tests: the controller is new-ed up directly with a `ClaimsPrincipal` and the real service, checking
  200/404 and the `ApiError` body. They stay in tests/lib: a new `tests/lib/Coral.Api.Tests` project that references
  `Coral.Api` and `Coral.TestProviders` (added to the solution), so `Coral.Services.Tests` keeps its references.
- `dotnet test tests/lib/Coral.Services.Tests` and `dotnet test tests/lib/Coral.Api.Tests` (the endpoint tests), then
  `dotnet test` for the whole solution; `bunx eslint .` in Coral.Web.
- Web check: run the API on a free port with its own data folder and `bun dev` against it, then screenshot the
  menu, toast and Settings page with `kiruna-render` and compare with the boards. Before rendering a board, inline
  its `../art/` images as data URIs (the renderer gets only the HTML, so covers come out blank otherwise).

## Open questions (my assumptions)
1. Album recommendations stay unfiltered: they list albums, and their cache is shared by all users. Should an
   album be left out when the user has excluded all of its tracks? Assumed no.
2. Copy: "Hidden from recommendations" for the toast, Settings row and page; "Recommend again" for the pill.
   The menu label is the one from the task.
3. The Settings row sits in the account card under Sessions, because the list belongs to the user. The App group
   holds this browser's own settings.
4. Excluding is per user only. There is no admin-wide exclusion.
