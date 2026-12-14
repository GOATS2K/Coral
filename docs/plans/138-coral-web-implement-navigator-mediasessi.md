# #138 Coral Web: navigator.mediaSession support

## Goal

When Coral.Web plays in a browser, the OS media controls (media keys, macOS Now Playing, Windows media flyout,
Chrome's global media controls, Android/iOS lock screen) show the right track, artwork, play/pause state and
progress, and their buttons (play, pause, next, previous, seek) drive Coral's player like the desktop players do.

## What's there today

`src/clients/Coral.Web/src/player/engine.ts` (bottom, "media keys and the OS media controls") already has a first cut:

- `updateMediaSession()` sets `MediaMetadata` (title, main artists, album, one `medium` artwork URL). It is called
  only from `load()`.
- Action handlers: `play` and `pause` both call `toggle()`, plus `nexttrack`, `previoustrack`, `seekto`.

Gaps found while reading the code:

1. **Play/pause can invert.** Both handlers call `toggle()`. If the OS sends `play` while Coral thinks it's already
   playing (or the state is out of sync), it pauses instead. Each needs to do its own thing.
2. **No `playbackState`.** The OS guesses play/pause from the `<audio>` element; while buffering, after
   `stop()`, or after a skip it can show the wrong button.
3. **No `setPositionState`.** The OS scrubber has no duration/position (or a wrong one: the HLS playlists are EVENT
   playlists that grow, so the element's duration is what's been made so far, not the track length).
4. **Metadata goes stale or never clears.** `load()` returns through `stop()` before `updateMediaSession()` when the
   queue is empty, so the last track stays in the OS controls after sign-out (`reset()`), Stop/`release()` (another
   device took over) or the end of the queue.
5. **Artwork can be missing.** For tracks whose album only comes from `albumsAtom`, the cover is looked up once at
   load time; if the albums haven't loaded yet, no artwork, and it's never filled in. Only the `medium` link is
   passed, with no `sizes` or `type`.
6. **No `seekbackward` / `seekforward` / `stop`** handlers (some OS surfaces and headsets use them).

## What changes

All in the web client; no server, API or UI changes (there is no new screen, so no board is needed).

1. Move the media session code out of `engine.ts` into a new `src/player/mediaSession.ts`, so the engine stays about
   the audio element. The engine calls into it; it subscribes to the player atoms on the default Jotai store
   (`store.sub`), like the rest of the engine uses `getDefaultStore()`.
2. **Metadata** follows `currentAtom` (and `albumsAtom`, for late artwork): set on change, `null` when there's no
   current track.
   **Artwork** uses the cover links straight from the API. They come back relative (`/api/artwork/{artworkId}?size=…`,
   see `src/clients/Coral.Web/src/api/client.ts:71`), and `ArtworkController` has no `[Authorize]` (and the server has
   no fallback auth policy), so the OS media controls can load them without a token or cookie. Each link is made
   absolute with `new URL(link, location.origin).href` and passed with the sizes the endpoint offers (from
   `ArtworkService.Thumbnails` and `RenderSizes`):
   - `small`: `sizes: '100x100'`, `type: 'image/jpeg'` (square JPEG thumbnail)
   - `medium`: `sizes: '300x300'`, `type: 'image/jpeg'` (square JPEG thumbnail)
   - `original`: no `sizes` or `type`, since it's the source file as found (any size, JPEG or PNG)
   A size whose link is `""` (the artwork doesn't have it) is left out; no artwork means `artwork: []`. The images are
   not proxied, fetched or embedded (no blob or data URLs).
3. **playbackState** follows `pausedAtom`: `'playing'` / `'paused'`, `'none'` when nothing is loaded. When the queue
   runs out the last track stays in the OS controls, paused, like the player bar still shows it and Play resumes it;
   it clears when the queue empties, on sign-out (`reset()`) and when another device takes over (`release()`).
4. **Position state**: `setPositionState({ duration, position, playbackRate: 1 })` from `durationAtom` (the track's
   length) and the audio position, sent on load, seek and the audio's `play`, `pause`, `playing`, `seeked`, `ratechange` and `loadedmetadata`; not on every `timeupdate`
   (the OS extrapolates). Position is clamped to the duration, and it's skipped when the duration is 0, since
   `setPositionState` throws on bad values (wrapped in try/catch anyway).
5. **Action handlers**:
   - `play` → a new `play()` in the engine (starts or resumes; no-op if already playing).
   - `pause` → a new `pause()` (pauses; no-op if paused).
   - `stop` → `pause()` (Coral has no Stop control; keeping the queue is the least surprising).
   - `nexttrack` → `next()`, `previoustrack` → `previous()` (already uses the 3 s restart rule).
   - `seekto` → `seek()`; `seekbackward` / `seekforward` → `seek()` by `seekOffset` or 10 s, clamped.
   `toggle()` gets split into the new `play()`/`pause()` internally so the play button and the OS controls share one
   path. Each handler is registered in try/catch: browsers throw for actions they don't know.
6. **Only the tab that plays owns the session.** With Play on, a tab that mirrors another device (or controls it)
   has no audio, so it clears its metadata and sets `'none'`; `release()` and `reset()` clear it. The tab that claims
   playback sets it again. (A mirror tab that kept metadata would show controls for a device it isn't playing on.)
   `remote/hub.ts` writes the same atoms on a mirror tab (`queueAtom`, `indexAtom`, `interludeAtom`, `pausedAtom`,
   `durationAtom`, around `hub.ts:325-335`), so the subscriptions alone would fill the OS controls back in. So
   `mediaSession.ts` has one guard, `owns() = isLocalPlayer() && !isRemote()`, and:
   - every `store.sub` callback (current track, albums, paused) and every position update checks `owns()` first;
     when it's false it clears (`metadata = null`, `playbackState = 'none'`) and sets nothing else;
   - it also subscribes to `remoteAtom`, so turning into a mirror clears at once;
   - the engine calls a `sync()` from `claim()`, `release()` and `reset()` (where `localPlayer` changes, since
     that's a plain variable, not an atom), which sets everything from the atoms when `owns()` and clears otherwise.
   The action handlers stay registered either way; with no metadata and no audio the OS doesn't show them.

## Files

- `src/clients/Coral.Web/src/player/mediaSession.ts` (new): metadata (with the absolute artwork links), playback
  state, position state, handlers.
- `src/clients/Coral.Web/src/player/engine.ts`: remove the inline media session code; add exported `play()` and
  `pause()`; call the media session's position update from `load()`, `seek()`, `play`/`pause`/`seeked` events;
  call the media session's `sync()` from `claim()`, `release()` and `reset()`.
  The engine imports `mediaSession.ts`, so its subscriptions start with the engine; no other file needs touching.

Nothing in `src/api` changes.

## Testing

Coral.Web has no unit test runner, and this box can't start the API (the notes say `/.dockerenv` points Coral at
`/config`), so:

- `bunx eslint .` and `bun run build` in `src/clients/Coral.Web` must pass.
- A DEV-only check: `window.__coral` (already exposed in development) gets a `mediaSession()` that returns the
  current metadata, `playbackState` and last position state, so an automated check (or a person in DevTools) can
  read them. If a scratch API can run, drive the dev server with `kiruna-render --wait-for` and assert on it.
- The DEV check also covers Play on: after the hub pushes another device's state to this tab, metadata stays `null`
  and `playbackState` stays `'none'`.
- The DEV check also asserts every artwork `src` is absolute on this origin and points at `/api/artwork/`, and that
  fetching it without credentials (`fetch(src, { credentials: 'omit' })`) returns 200 when a scratch API is up.
- Manual, by the reviewer on a real machine: Chrome/Edge global media controls and the keyboard media keys, macOS
  Now Playing (Safari and Chrome), Windows media flyout; check title/artist/album/cover, play/pause state while
  buffering, scrubber length and seeking, next/previous, and that a Play on mirror tab shows nothing.

## Open questions

- ~~Artwork and auth~~: settled. The user says covers come from an unauthenticated endpoint
  (`/api/artwork/{artworkId}`), so they're used directly as absolute URLs, with no proxying or embedding.
- **Original's size and type**: the API doesn't say, so the original is passed without `sizes`/`type`. Assumed fine:
  OSes that need a big image can still pick it.
- **OS `stop`**: assumed it pauses and keeps the queue (no Stop control exists in Coral's UI).
- **Seek step** for `seekbackward`/`seekforward` when the OS sends no offset: assumed 10 s.
- **Mirror tabs** (Play on): assumed they show no OS controls, rather than offering remote controls for the
  playing device (a browser won't show controls for a tab with no audio anyway).
