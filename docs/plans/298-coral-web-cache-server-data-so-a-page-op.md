# 298. Coral.Web: cache server data, so a page opened again shows at once

## Goal
Today `useLoad` (`src/clients/Coral.Web/src/lib/hooks.ts`) loads on every mount and keeps nothing. Artist,
discography, back, discography again: each visit asks `GET /api/artists/{id}` again and shows an empty page for
about 1.3 s. The result to reach:
- A page opened before shows its data at once, then refreshes in the background. No flicker, no scroll jump.
- The discography opened from the artist page needs no wait: both use one query (`['library', 'artist', id]`).
  The album page's "More by" uses the same query, so artist → album → discography is one request.
- A change made in the app shows everywhere at once (table below).
- Signing out clears the cache. Nothing of one user shows for the next.
- No visible change other than speed: no new screens, no new copy.

## What React Query does (read in its source, 5.108.7, `@tanstack/query-core`)
Checked in `/tmp`, not assumed:
- `query.ts` `fetchState()`: a fetch on a query **with no data** sets `error: null, status: 'pending'`. So a page that
  failed and is retried loses its error while it retries: "Trying…" under the message would become the skeleton.
  The wrapper below keeps the last error for its key while the retry runs.
- A query **with data** keeps its data (and status) while it refetches. `structuralSharing` (default on) keeps the same
  object references when the answer did not change, so a background refresh with equal data re-renders nothing.
- A new key has no data until its own answer comes (we use no `placeholderData`), so data never belongs to another key.
- `retryer.ts`: `retry` defaults to 3 with 1 s, 2 s, 4 s waits. A failed page would show its error only after ~7 s.
- `networkMode` defaults to `'online'`: with `navigator.onLine` false, fetches pause with no error, so the page would
  never show its error and the offline card would not get its answer. `'always'` lets every fetch run and fail as today.
- `focusManager.ts`: focus refetch listens to `visibilitychange` and refetches every stale, mounted query.
- `removable.ts`: `gcTime` defaults to 5 min. `queryClient.clear()` removes every query; `Query.destroy()` cancels its
  fetch first, so an answer for the old user can't land after the clear.

## Choices
| Option | Value | Why |
|---|---|---|
| `staleTime` | 30 s | Back and forth within 30 s (artist ↔ discography ↔ album) asks nothing. A page opened later shows its cached data at once and refreshes in the background. In-app changes do not rely on it: they invalidate (table below). |
| `gcTime` | 30 min | A page from earlier in the session still opens at once. 5 min is short for browsing a library. |
| `retry` | `false` | Today a failure shows at once with Try again; the offline card pings every 5 s. React Query's own retries would delay the message by ~7 s and run next to the ping. |
| `refetchOnWindowFocus` | `false` | Every tab switch would refetch every mounted query (the slow artist endpoint, `/api/tracks`, the 100 000-row artist list), and would retry a failed page with no click, so "Trying…" would flash on its own. Changes from other devices show on the next open after 30 s. |
| `refetchOnReconnect` | `false` | The browser's online event is not the server's. `net.ts` (offline card, ping) stays the one judge of "can't reach". |
| `networkMode` | `'always'` | See above: no paused fetches, errors come as today. |
| `refetchOnMount` | default (`true` when stale) | This is the background refresh of a page opened again. |

## What changes

### 1. The client and one hook
- Add `@tanstack/react-query` `^5.108.7` (`bun add`; `package.json`, `bun.lock`). No devtools, no eslint plugin.
- New `src/api/queries.ts`:
  - `queryClient` (module level, the options above), so non-React code (menus, favourites, recommendations, the
    hub, sign-out) can invalidate.
  - `keys`: every query key in one place (list below).
  - `refresh` helpers named after the change, so each mutation calls one function: `favouritesChanged()`,
    `playlistChanged(id?)` (the name #303 gives it), `libraryChanged()`, `playLogged()`, `devicesChanged()`, `excludedChanged()`,
    `clearUserData()`.
- `src/main.tsx`: wrap `<App />` in `<QueryClientProvider client={queryClient}>`.
- `src/lib/hooks.ts`: `useLoad` is replaced by `useServer(key, load, { enabled?, refetchInterval?, gcTime? })`, a thin
  wrapper on `useQuery` that returns the same `{ data, error, loading, reload }` shape, so `PageState`, `LoadError` and
  the pages' checks do not change:
  - `data`: `query.data`.
  - `error`: only when the key has no data. A background refresh that fails on a key with data returns no error:
    the page keeps showing that data, and `PageState` and the pages do not switch to the message. The offline card
    covers an unreachable server. First run (`AddMusic` in `Auth.tsx`) has no offline card, so `useServer` also
    returns `lastError` (the last fetch's error, also with data) and that step shows Can't reach from it. With no data: the error's message; while a retry runs on a key with no data, the last error of **this key** (kept in
    `useState` with its key), so "Trying…" shows under the message.
  - `loading`: `query.isFetching` or no answer yet (same meaning as today: true while a load or a reload runs).
  - `reload`: `query.refetch()`.
  - The delayed loading state is unchanged: `useDelayed` and the skeletons show only with no data after 300 ms. With
    cached data they never show.
  - `useLoad` is removed once nothing uses it.

### 2. Query keys and every `useLoad` that moves
Library data lives under `['library', …]`, so a merge or a finished scan refreshes it with one call.

| Key | Endpoint | Used by |
|---|---|---|
| `['library','artist',id]` | `GET /api/artists/{id}` | `Artist.tsx`, `Discography` (`Library.tsx`), Album "More by" (`Album.tsx`) |
| `['library','artist',id,'most-played']` | `GET /api/history/artists/{id}/tracks` | `Artist.tsx` |
| `['library','album',id]` | `GET /api/albums/{id}` | `Album.tsx` |
| `['library','album',id,'similar']` | `GET /api/albums/{id}/recommendations` | `Album.tsx` |
| `['library','albums','all']` | `GET /api/albums/all` | `Shell` (fills `albumsAtom`, replaces `loadAlbums()`) |
| `['library','albums','recently-added']` | `GET /api/albums/recently-added` | `Home.tsx` |
| `['library','history','most-played-albums']` | `GET /api/history/albums/most-played` | `Home.tsx` |
| `['library','history','new-to-you']` | `GET /api/history/recommendations/albums` | `Home.tsx` |
| `['library','history','recent']` | `GET /api/history/recent` | `Recent` (`Library.tsx`) |
| `['library','artists',sort]` | `GET /api/artists` | `Artists` (`Library.tsx`) |
| `['library','tracks']` | `GET /api/tracks` | `Tracks` (`Library.tsx`) |
| `['library','search',q,filter]` | `GET /api/search` | `Search.tsx` (one call only, see "Other tasks") |
| `['library','favorites','tracks' \| 'albums' \| 'artists' \| 'summary']` | `GET /api/favorites/*` | `Favourites` (`Library.tsx`), `Playlists.tsx` |
| `['playlists']` | `GET /api/playlists` | `Shell` sidebar, `Home`, `Playlists`, `Player`, menus (replaces `playlistsAtom`) |
| `['playlist',id]` | `GET /api/playlists/{id}` | `Playlist` (`Library.tsx`) |
| `['excluded-tracks']` | `GET /api/recommendations/excluded-tracks` | `Shell`, `HiddenTracks`, `Settings` count, menus (replaces `excludedTrackIdsAtom`, `excludedVersionAtom`) |
| `['artist-names']` | `GET /api/artists/name-suggestions` + `/merges` | `useArtistNames` (`Settings.tsx`) |
| `['merge-preview',keep,…merge]` | `POST /api/artists/merge/preview` | `MergePreview` (`ArtistMerge.tsx`), `gcTime: 0` |
| `['devices']` | `GET /api/Devices` | `Settings`, `Sessions` |
| `['music-folders']` | `GET /api/music-folders` | `useMusicFolders` (`folders.ts`), `Settings` (admin, `enabled`) |
| `['sound-analysis']` | `GET /api/sound-analysis` | `Settings` (admin, `enabled`), `SoundAnalysis` |
| `['system-info']` | `GET /api/Onboarding/system-info` | `useFolderPlaceholder` (`folders.ts`) |

Polling moves to `refetchInterval`: music folders every 2 s while a scan runs or `watch()` is on; sound analysis
every 3 s while it analyses. `rememberAlbums()` stays inside the loaders, as today.

### 3. Atoms
| Atom | Decision | Why |
|---|---|---|
| `playlistsAtom` | **moves** to `['playlists']` | Pure mirror of `/api/playlists`; `refreshPlaylists()` goes into #303's `playlistChanged()`. Menus read it with `queryClient.getQueryData`. |
| `playlistsVersionAtom` (from #303) | **removed** | A reload counter for the open playlist page; `playlistChanged()` invalidates `['playlist']` in its place. |
| `excludedTrackIdsAtom`, `excludedVersionAtom` | **move** to `['excluded-tracks']` | A mirror plus a reload counter. `isExcluded()` reads the cache; hide / recommend again set it at once (`setQueryData`), then invalidate. |
| `artistNamesVersionAtom` | **removed** | Only a reload counter; merges call `libraryChanged()`. |
| `albumsAtom` | **stays** | A cover lookup built from many answers (all albums, search, pages) and read outside React (`mediaSession.ts`, menus). The `['library','albums','all']` query fills it, so a scan refreshes it. Cleared on sign-out. |
| `favouritesAtom` | **stays** | The optimistic heart overlay over DTO values, also for queue tracks (Jotai). Cleared on sign-out (today it is not). |
| `moreLikeThisAtom`, `moreLikeThisForAtom` | **stay** | Player state. |
| `userAtom`, `mergeRequestAtom`, `offlineAtom`, `pageErrorAtom`, view/sort atoms | **stay** | Session, UI and device settings. |
| Player, queue, Play on | **stay** | As the task says. |

### 4. Every place that changes data, and what it refreshes
"Invalidate" refetches the mounted queries now and marks the others stale (they refresh in the background on their
next open). Hearts flip at once through `favouritesAtom`, as today.

| Change (file) | Refreshes |
|---|---|
| Favourite on/off for track, album, artist (`favourite.ts` `setFavourite`) | `['library','favorites']` (lists and summary); on failure, the same after the flip back |
| New playlist (`PlaylistDialogs.tsx`) | `['playlists']` (#303's toast with artwork kept) |
| Rename playlist (`PlaylistDialogs.tsx`) | `['playlists']`, `['playlist',id]`, `['library','history','recent']` |
| Delete playlist (`PlaylistDialogs.tsx`) | `['playlists']`, `['library','history','recent']`; removes `['playlist',id]` |
| Add to playlist and its Undo (`menus.tsx` `addToPlaylist`, from #303) | `['playlists']`, `['playlist',id]`: the sidebar count and the open playlist page update at once, as #303 makes them |
| Remove from playlist (`menus.tsx`) | `['playlists']`, `['playlist',id]` (#303 already drops `onRemoved`) |
| Merge artists, Make one artist / no-split (`ArtistMerge.tsx`), undo merge, undo rule, keep apart, undo keep apart (`lib/artistNames.ts`) | `['library']` (artists, artist pages, albums, tracks, search, favourites, history), `['artist-names']`; removes `['library','artist',id]` of each merged-away artist, so its old page is not shown from cache |
| Scan finished (`LibraryScanComplete` on `/hubs/library`) | `['library']`, `['music-folders']`, `['sound-analysis']` |
| Music folder added (`Settings.tsx` `MusicFolders`, `Auth.tsx` setup) | `['music-folders']` |
| Scan now (`Settings.tsx`) | `['music-folders']` (polling, as today) |
| Hide from / recommend again (`recommendations.ts`) | `['excluded-tracks']` (set at once, then invalidated) |
| Sound analysis concurrency (`Settings.tsx`) | `['sound-analysis']` (`setQueryData`) |
| Rename this browser, sign out one session, sign out others (`Settings.tsx`) | `['devices']` |
| Play logged (`engine.ts` `POST /api/history/plays`) | `['library','history']`, `['library','artist',*,'most-played']` with `refetchType: 'none'`: stale only, so Home does not reorder under the user; fresh on next open |
| Sign out (`Settings.tsx` `signOut`), any 401 (`setUnauthorizedHandler`) | `clearUserData()`: `queryClient.clear()`, `albumsAtom`, `favouritesAtom` reset |
| Change password, theme, stream quality | nothing (no cached data changes) |

Scan finished, app-wide: today only `useMusicFolders` listens to `/hubs/library`. A new `src/lib/libraryHub.ts`
holds one connection while signed in (started next to `startHub()` in `App.tsx`): `LibraryScanComplete` calls
`libraryChanged()`; `useMusicFolders` subscribes to it for progress, so there is still one connection.

The library hub's connection lives as long as the shell, so it must come back after any outage (as `remote/hub.ts`):
- `withAutomaticReconnect` with a policy that never gives up: 1, 2, 4 … s, capped at 30 s. (The default stops after
  0, 2, 10 and 30 s; a server update can take over a minute.)
- A first `start()` that fails tries again on the same delays. A waiting try does nothing once the last listener has
  left or the connection was replaced (`conn === c` and `Disconnected`).
- Back after being down (`onreconnected`, or a first start that worked only after a failure): listeners get
  `reconnected`. The shell runs `scanFinished()` once, so a scan that finished meanwhile is not missed; Add music
  reloads its folders.

Hot updates (`bun dev`), as #304 does for `hub.ts` and `engine.ts`: `queries.ts` and `libraryHub.ts` call
`import.meta.hot.accept(() => location.reload())`. The old connection, its waiting retry and the old cache go with the
old page, so no timer or second connection is left behind.

### 5. Sign-out
`clearUserData()` runs in one place: an effect in `App.tsx` when `userAtom` becomes `null` (sign out and 401 both go
there), plus directly in `signOut()` before `setUser(null)`. The sign-in screen shows only with `user === null`, so the
cache is empty before the next user's `Shell` mounts. Query keys do not need the user id.

### 6. Scroll and flicker
`Page` sets `scrollTop = 0` when its `title` changes. Today the title goes "Artist" → name after the load, which also
scrolls. With cached data the first render already has the name, and a background refresh keeps it, so nothing
moves. No scroll restoration on Back is added (that would be new behaviour).

## Files
- `src/clients/Coral.Web/package.json`, `bun.lock`: the package.
- New: `src/api/queries.ts`, `src/lib/libraryHub.ts`, `e2e/cache.spec.ts`.
- `src/main.tsx`, `src/App.tsx`: provider, sign-out clear, library hub, `Shell` queries in place of `loadAlbums`,
  playlists and `loadExcludedTracks`.
- `src/lib/hooks.ts`: `useServer`, `useLoad` removed.
- Pages: `Artist.tsx`, `Album.tsx`, `Library.tsx`, `Home.tsx`, `Playlists.tsx`, `Settings.tsx`, `Search.tsx` (one line),
  `Auth.tsx`.
- `src/ui`: `ArtistMerge.tsx`, `PlaylistDialogs.tsx`, `Shell.tsx`, `Player.tsx`, `States.tsx` (no change expected).
- `src/lib`: `albums.ts`, `favourite.ts`, `menus.tsx`, `recommendations.ts`, `artistNames.ts`, `folders.ts`.
- `src/state`: `atoms.ts` (`playlistsAtom` and #303's `playlistsVersionAtom` out), `artistNames.ts` (version atom out).
- `src/player/engine.ts`: `playLogged()` after the play POST.
- `e2e/mock-api.ts`: a way to hold an answer, favourites and sign-out routes.

## Steps (one PR, one commit each)
0. Rebase onto #303 (see Other tasks). Done: #303 merged to main, so the branch is on main.
1. Package, `queries.ts`, `useServer`, provider; artist, discography and album pages on it. This alone fixes the
   reported wait.
2. All other `useLoad` users; remove `useLoad`.
3. Atoms: `playlistsAtom`, excluded tracks, artist-names version.
4. Invalidations from the table (with #303's `playlistChanged()` on the query cache), library hub, sign-out clear.
5. Playwright tests.
If the review finds it too large, steps 1 and 5's first test can go as their own PR, then 2–5.

## How I will test it
Playwright, `e2e/cache.spec.ts`, mocked API, phone and desktop sizes, no sleeps (assertions that retry). Mock
additions in `mock-api.ts`: a `hold(path)` fixture that keeps a matching answer back until released and counts
requests; favourites state (`POST`/`DELETE /api/favorites/albums/{id}`, `GET /api/favorites/*` from it);
`POST /api/Auth/logout` that makes `Auth/status` answer signed out, and `POST /api/Auth/login` that signs in again.
1. **Cached discography**: open the artist, See discography (cards show), Back, hold `GET /api/artists/{id}`, open
   See discography again. The release cards are visible while the answer is held, and `expect.poll` sees the held
   request (the background refresh). Release it; the cards stay. Within 30 s a page asks nothing, so the test first
   marks `['library']` stale through the app's own `queries.ts` module (no clock, no sleep).
2. **Favourite shows on another page**: open Favourites › Albums (empty line), open an album, press the heart, open
   Favourites › Albums again: the album is there. Unfavourite on the album page: it is gone from Favourites.
3. **Sign-out clears**: open the artist (cached), Settings › Sign out, sign in, hold `GET /api/artists/{id}`, open
   the artist: the skeleton shows and the artist name does not until the answer is released.
4. **Trying… kept**: the artist answers 500 once; the page shows the message and Try again. Hold the next answer,
   click Try again: "Trying…" shows under the same message (the `fetchState` case above). Release: the page shows.
5. **Failed refresh keeps the page**: open the artist, the discography, Back; mark `['library']` stale, make the next
   `GET /api/artists/{id}` answer 500, open the discography again. After the 500 the cards still show and no alert does.
6. **First run, server gone during a scan** (`e2e/setup.spec.ts`): Add your music shows a scanning folder, then its
   polling gets 502: the step shows Can't reach.
7. **Library hub** (`e2e/libraryHub.spec.ts`, a fake hub with `routeWebSocket` and `page.clock`): the first start fails
   and a later one works, then `LibraryScanComplete` refreshes the open artist page; a connection dropped and down
   for 60 s keeps trying, and when it is back the library refreshes once. A hot update of `libraryHub.ts` and of
   `queries.ts` loads the page again (Vite's own dev server, as `playOn.spec.ts`).

Also: `bunx eslint .`, `bun run build`, `bun run e2e` (all specs), `CORAL_E2E=coral bun run e2e` for the existing
specs against real music (the new spec runs mocked only, it needs held answers). By hand with `playwright-cli` against
the coral service (`bun dev`): artist → discography → back → discography shows at once; count the
`/api/artists/{id}` requests with `playwright-cli eval` over `performance.getEntriesByType('resource')`.

## Other tasks
#294 (search field and its URL) and #295 (search context) touch `Search.tsx`. This task changes only its one
`useLoad` call (to `useServer` with the same key and loader). If one of them lands first, I rebase onto it.

#303 (toast over Play; Add to playlist shows at once with Undo) has code on
`kiruna/303-coral-web-toast-centred-over-the-play-bu` and changes the same playlist path: `menus.tsx`
(`playlistChanged()`, `addToPlaylist` with Undo, Remove from playlist), `PlaylistDialogs.tsx`, `Library.tsx`
`Playlist()` (reload on `playlistsVersionAtom`) and `e2e/mock-api.ts`. This task builds on it: I rebase onto #303
before step 1 (onto main once it merges, else onto its branch). Then:
- `playlistChanged()` keeps its name and callers. Its body becomes: invalidate `['playlists']` and `['playlist']`
  (or `['playlist',id]` when given). The `playlistsVersionAtom` and the `seen`/`reload()` lines in `Playlist()` go;
  the query refetch keeps the old playlist on screen until the answer comes, so the page keeps its scroll, as #303 wants.
- The Undo toast, `removeEntries` and the artwork in toasts stay as #303 wrote them.
- #303's `e2e/playlist.spec.ts` must pass unchanged: after Add to playlist and after Undo, the playlist page and the
  sidebar count update at once.

## Open questions
- `refetchOnWindowFocus: false`: changes from another device (iOS, desktop) then show on the next page open after
  30 s, not on tab focus. I chose this to keep slow endpoints and failed pages quiet. Say if you want focus refetch.
- `gcTime` 30 min keeps big lists (`/api/tracks`) in memory for that long after leaving the page. Fine for the
  libraries I know of; say if a smaller value fits better.
- Back does not restore the scroll position of a long page (it never did). A separate task if wanted.
