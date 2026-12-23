# 466: Shuffle all on Home

## Goal

One click on Home plays the whole library in a random order, in the web and desktop apps.

- It starts at once, also with 30,000 tracks.
- Tracks over 20 minutes and the user's hidden tracks stay out.
- Each start gives a new order. Nothing repeats before every track has played.
- Home opens as fast as before.

## Why not the Tracks page's Shuffle

Tracks > Shuffle loads `GET /api/tracks` (every `TrackDto`, about 1.1 KB each: 34 MB for 30,000 tracks), then shuffles
in the client and puts all of it in the queue. The queue then goes to the Play on hub in full on every change. That
is slow to start and heavy for the hub. Shuffle all keeps the order on the server and the queue short.

## Design

The order is a keyed hash: each track's place is `hash(seed, trackId)`, sorted. The server keeps no state.

- A start makes a new random seed, so each start has a new order.
- The client asks for pages: "the next 50 after this track". The server sorts by key and returns the tracks whose key
  is above the cursor's key. Paging by key, a track can't come twice in one run.
- Tracks added during a run take their place in the order: ones that land after the cursor still play. A deleted
  cursor track still has a key, so paging goes on.

Each page reads only ids from SQLite (`Id`, `DurationInSeconds`, not in `ExcludedTracks`), hashes them in memory and
loads full `SimpleTrackDto`s for the 50 it returns. For 30,000 tracks that is a few ms. A test checks it stays under
100 ms.

### API (Coral.Api, Coral.Services, Coral.Dto)

`GET /api/tracks/shuffle?seed=<guid>&after=<trackId>&limit=50` (new action on `TracksController`)

- No `seed`: the server picks a new one. The answer always holds it.
- No `after`: the first page.
- Answer `ShuffleDto { Guid Seed; List<SimpleTrackDto> Tracks }`. An empty list means every track has played.
- Leaves out tracks over 1,200 s (`DurationInSeconds > 1200`) and the user's hidden tracks (`ExcludedTracks`, its
  query filter makes them the signed-in user's).
- `limit` 1 to 200, default 50.

New code in `LibraryService` (`GetShuffle(Guid seed, Guid? after, int limit)`), with the key in a small static
`ShuffleOrder` class (`XxHash64` of the seed and id bytes, ties by id) so tests can call it directly.

Adds an endpoint: minor version bump in `VERSION`, `openapi.json` from the build, `bun generate-client`, and
`generate-models.py` for Desktop.

### Playback context

No new enum value (Desktop and iOS decode `PlaybackContextKind` strictly). Shuffle all uses the existing `Tracks`
context with `Id` = the seed. "Playing from Tracks" stays the label and link. A `Tracks` context with an id means
"Shuffle all, top up from the server".

### Web (Coral.Web)

- `pages/Home.tsx`: the "Shuffle all" accent pill under the h1, shown once Home knows there is music
  (`recent.data.length > 0`). It makes no request of its own when Home opens.
- `player/shuffleAll.ts` (new): `shuffleAll()` gets the first page, then `engine.playTracks(tracks, 0, { kind:
  'tracks', id: seed }, false)`. Shuffle stays off: the order already is random.
- `player/engine.ts`: keeps the cursor (seed and last served track id) in a module value. When the playing entry is
  5 or fewer from the end and the context is a Shuffle all, it asks for the next page and appends it. Any other play
  clears the cursor. Autoplay runs only after the server's list is empty.
- Play on, as remote: sends `PlayTracks` with the first page's ids and the context. The web or desktop player tops up
  from the context's seed. A player that takes over without a cursor uses the last queued track as the cursor.

### Desktop (Coral.Desktop)

- `Views/HomeView.axaml`: the same pill, above the rows, hidden with no music.
- `HomePageViewModel`: `ShuffleAllCommand`, through the API client's new `Shuffle(seed, after, limit)`.
- `Playback/Player.cs`: the same top-up as the web, next to `LineUpAuto`. The queue stays one item list.
- Offline: the pill plays the downloaded tracks in a random order, with the same rules as the server: tracks over
  1,200 s and the user's hidden tracks stay out (the hidden list the app already loads with `ExcludedTracks()`,
  cached for offline). With nothing left to play it dims, as other Play pills do.

### Design rules

`docs/design/web/README.md`, Home section, gets a line for the pill:

- **Shuffle all:** a 40 px accent pill (the page header's Play pill, with the 18 px shuffle glyph), left-aligned
  under the h1. 32 below it to the first row (24 at narrow widths, where it is the first thing under the title bar).
  The missing-folder card and the scan card sit above it, in that order. Hidden with no music, so it never shows
  beside "Add your music". It shows no count.

### Copy

- — → "Shuffle all" (Home pill, web and desktop)

No other new lines. The empty library keeps "Add your music" and shows no pill.

## Designs (screenshots on the task)

Data used:

- Populated shots: the coral service (`$KIRUNA_SERVICE_CORAL_URL`, its real test library), web through `bun dev`
  and desktop through `RealServer.SignIn()`.
- Empty shots on the task so far: web with only `/api/albums/recently-added` answered `[]` in the browser, desktop
  with the view tests' fake API. In the build these are shot again on a scratch Coral.Api with an empty data folder
  (first user and no music folder, as CLAUDE.md says), web and desktop.
- Very large library: in the build, a scratch Coral.Api on a folder that links the test library about 50 times
  (about 30,000 tracks, symlinks in /job/work, no copies). Home is shot there on web and desktop, and the same
  server times Home's load and a Shuffle all start.

- Web desktop size and phone, dark and light: the accent pill under the h1, 32 above Recently added (24 on phones).
- Desktop app, dark and light: the same place.
- Empty library, web and desktop: no pill, "Add your music" as before.
- A very large library: the pill shows no count and the rows are capped, so it should look the same. The shot from
  the 30,000-track scratch server (above) shows it.

## Files

- `src/lib/Coral.Dto`: `ShuffleDto`.
- `src/lib/Coral.Services`: `LibraryService.GetShuffle`, `ShuffleOrder`.
- `src/server/Coral.Api`: `TracksController` action, `openapi.json` (build output), `VERSION`.
- `src/clients/Coral.Web`: `pages/Home.tsx`, `index.css`, `player/shuffleAll.ts`, `player/engine.ts`,
  `api/schema.d.ts`, `e2e/mock-api.ts`, `e2e/shuffle-all.spec.ts`.
- `src/clients/Coral.Desktop`: `Views/HomeView.axaml`, `ViewModels/Pages.cs`, `Playback/Player.cs`, the API client,
  `Api/Models.g.cs`.
- `docs/design/web/README.md`: the Home line above.
- Tests in `tests/lib/Coral.Services.Tests` and `tests/clients/Coral.Desktop.Tests`.

## Tests

- `tests/lib/Coral.Services.Tests`: `ShuffleTests` on in-memory SQLite.
  - Pages through a library: every eligible track comes once, none twice.
  - Tracks over 20 minutes and hidden tracks stay out. Another user's hidden tracks do not.
  - Two seeds give two orders. The same seed and cursor give the same page.
  - A track added mid-run after the cursor still plays. A deleted cursor still pages.
  - 30,000 tracks: a page takes under 100 ms.
- Coral.Web e2e (`e2e/shuffle-all.spec.ts`, mock API gets the route): the pill is on Home, a click plays a track and
  Up next fills, the next page loads near the end. No pill on an empty library.
- Coral.Desktop.Tests: a view test for the pill (shown, hidden with no music), a Player test for the top-up, and an
  offline test: downloaded tracks over 20 minutes and hidden tracks stay out.
- By hand on the coral service: start Shuffle all twice, check two orders, and that Home load time is unchanged
  (`NotPlayedYetViewTests.HomeLoadTime` before and after).

## Open questions (my picks, unless you say otherwise)

1. When every track has played: the queue ends (autoplay then goes on if it is on). Starting a new order by itself
   is the other choice.
2. Shuffle off on start, since the server already gives a random order. The shuffle button then shows off.
3. Offline on desktop: shuffle the downloaded tracks, with the same rules (no long or hidden tracks). The web has no offline music, so there it shows the
   "Can't reach the server" card as other Play buttons do.
4. iOS is out of scope. An iPhone that takes over a Shuffle all plays the queued 50 and stops.
