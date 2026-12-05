# Frontend Codebase Cleanup — Phased Plan

## Context

The coral-app frontend has grown organically and suffers from three compounding problems:
1. **Can't find things** – related code for a feature is scattered across `components/`, `lib/hooks/`, and `app/`
2. **Files are too big** – `mse-audio-loader.ts` (817 lines) is hard to read and modify safely
3. **Inconsistent patterns** – three near-identical `use-toggle-favorite-*.ts` hooks, orphaned `hooks/` directory

The fix is to introduce a `features/` directory that co-locates all code belonging to the same feature (components, hooks), while shrinking `components/` and `lib/` to only truly global/shared code.

**Risk mitigation strategy**:
- **For logic changes** (hook consolidation, mse-audio-loader split): write jest-expo tests *before* touching code, verify tests pass after.
- **For pure file moves** (component reorganization): the primary risk is broken imports, caught immediately by ESLint (`bunx eslint .`). Smoke tests written before the move confirm component render behavior is unchanged after.
- Each phase is independently verifiable and can be stopped without leaving things in a broken state.

---

## Target Directory Structure (end state)

```
src/coral-app/
├── app/                          # Expo Router pages — UNCHANGED
├── features/
│   ├── library/
│   │   ├── components/           # album-card, track-listing, track-menu, etc.
│   │   ├── menu-items/           # album-menu-items, track-menu-items
│   │   └── hooks/
│   │       └── use-toggle-favorite.ts   # unified (replaces 3 separate files)
│   ├── player/
│   │   ├── components/           # from components/player/
│   │   └── engine/               # from lib/player/
│   │       └── mse-audio-loader/ # split from single 817-line file
│   ├── settings/
│   │   └── components/           # from components/settings/
│   └── auth/
│       └── hooks/
│           └── use-auth.ts
├── components/                   # Global UI only (ui/, shells/, title-bar, toast)
└── lib/                          # Global utilities only
    └── hooks/                    # consolidated (adds use-debounced-loading)
```

---

## Phase 0 — Test Suite Setup

**Goal**: Install and configure jest-expo (Expo's official testing toolchain) and write the first tests against the current codebase. No source code changes — tests are written against existing file locations.

### 0a: Install testing packages

```bash
cd src/coral-app
bun add -d jest jest-expo @testing-library/react-native @testing-library/jest-native react-test-renderer @types/react-test-renderer
```

| Package | Purpose |
|---------|---------|
| `jest` | Test runner |
| `jest-expo@~54.0.0` | Expo preset — handles platform-specific transforms, native module mocking, and multi-platform test environments |
| `@testing-library/react-native` | Component rendering + `renderHook` for hooks |
| `@testing-library/jest-native` | Additional matchers (`toBeVisible`, `toHaveTextContent`, etc.) |
| `react-test-renderer` | Required peer dep; must match React version (19.1.0) |

### 0b: Create `jest.config.js`

```js
module.exports = {
  preset: 'jest-expo',
  setupFilesAfterFramework: ['@testing-library/jest-native/extend-expect'],
  moduleNameMapper: {
    '^@/(.*)$': '<rootDir>/$1',
  },
};
```

`jest-expo` handles `transformIgnorePatterns` automatically for all Expo/React Native packages.

### 0c: Add test script to `package.json`

```json
"scripts": {
  "test": "jest",
  "test:watch": "jest --watch"
}
```

Run tests with: `bun run test` (runs Jest via the script).

### 0d: Test scope

- **Pure utility tests**: directly callable, no mocking needed
- **Hook tests**: use `renderHook` from `@testing-library/react-native` with React Query + Jotai providers
- **Component smoke tests**: use `render` from `@testing-library/react-native` to verify components mount without crashing
- **What we skip**: complex player engine tests (web audio APIs, MSE — too low-level for Jest's jsdom environment)

### 0e: Initial test files (written against current file locations)

**`lib/__tests__/utils.test.ts`** — `cn()` from `lib/utils.ts`:
```typescript
import { cn } from '../utils'
// cn('px-2', 'px-4')                → 'px-4'  (tailwind-merge: later wins)
// cn('text-red', undefined, 'bold') → 'text-red bold'
// cn()                              → ''
```

**`lib/player/__tests__/player-format-utils.test.ts`** — `formatTime()` and `getArtistNames()` from `lib/player/player-format-utils.ts`:
```typescript
import { formatTime, getArtistNames } from '../player-format-utils'
// formatTime(0)    → '0:00'
// formatTime(59)   → '0:59'
// formatTime(90)   → '1:30'
// formatTime(3661) → '1:01:01'
// getArtistNames({ artists: [{ name: 'A', role: 'Main' }, { name: 'B', role: 'Featured' }] }) → 'A'
// getArtistNames({ artists: [] }) → 'Unknown Artist'
// getArtistNames({ artists: null }) → 'Unknown Artist'
```

These establish the testing pattern and validate the jest-expo setup works before we touch any structure.

### 0f: Baseline verification

```bash
bun run test      # initial tests pass
bunx eslint .     # zero errors
bun web           # app runs, all pages load
```

If ESLint or the app has existing failures, fix them before Phase 1.

---

## Phase 1 — Library Feature Move

**Scope**: Move library-related components and hooks into `features/library/`.
**Risk**: Broken imports in app pages — caught immediately by ESLint.

### Step 1a: Write smoke tests (before moving)

Using `@testing-library/react-native` and jest-expo, write component smoke tests at their *current* locations so we have a before/after baseline:

- `components/__tests__/album-card.test.tsx` — `render(<AlbumCard .../>)` does not throw; title text is visible
- `components/__tests__/track-listing.test.tsx` — renders 3 mock `SimpleTrackDto` objects without error
- `lib/hooks/__tests__/use-toggle-favorite-track.test.ts` — `renderHook(() => useToggleFavoriteTrack())` inside a React Query `QueryClientProvider`; mock `useFavoriteTrack`/`useRemoveFavoriteTrack`; verify correct mutation is called for favorited vs. unfavorited

### Step 1b: Files to move

**To `features/library/components/`:**
- `components/album-card.tsx`
- `components/compact-album-card.tsx`
- `components/universal-album-card.tsx`
- `components/artist-card.tsx`
- `components/similar-albums.tsx`
- `components/track-listing.tsx`
- `components/reorderable-track-listing.tsx`
- `components/track-menu.tsx`

**To `features/library/menu-items/`:**
- `components/menu-items/album-menu-items.tsx`
- `components/menu-items/track-menu-items.tsx`

**To `features/library/hooks/` (temporarily as individual files):**
- `lib/hooks/use-recommendation-preload.ts`
- `lib/hooks/use-toggle-favorite-track.ts`
- `lib/hooks/use-toggle-favorite-album.ts`
- `lib/hooks/use-toggle-favorite-artist.ts`

### Step 1c: Import updates required in

- `app/(tabs)/library/albums.tsx`
- `app/(tabs)/index.tsx`
- `app/(tabs)/search.tsx`
- `app/albums/[albumId].tsx`
- `app/artists/[artistId].tsx`
- `app/playlists/favorite-tracks.tsx`
- `app/queue.tsx`
- Any cross-component imports discovered during the move

### Verification

```bash
bun run test           # smoke tests still pass (update import paths in test files too)
bunx eslint .          # zero errors
bun web                # open app, check: home, albums list, album detail, artist page, search, queue
```

---

## Phase 2 — Settings Feature Move

**Scope**: Move settings components into `features/settings/`.

### Files to move

**To `features/settings/components/`:**
- `components/settings/` — entire directory (all files and `integrations/lastfm/` subdirectory)

### Import updates required in

- `app/settings/account.tsx`
- `app/settings/appearance.tsx`
- `app/settings/libraries.tsx`
- `app/settings/integrations/index.tsx`

### Verification

```bash
bunx eslint .
bun web   # check all settings pages
```

---

## Phase 3 — Player Components Move

**Scope**: Move player UI components into `features/player/components/`.

### Files to move

**To `features/player/components/`:**
- `components/player/` — entire directory

### Import updates required in

- `app/(tabs)/index.tsx`
- `app/queue.tsx`
- `components/shells/authenticated-shell.tsx`

### Verification

```bash
bunx eslint .
bun web   # play a track, check player bar renders, open queue screen
```

---

## Phase 4 — Player Engine Move

**Scope**: Move `lib/player/` (the entire audio engine) into `features/player/engine/`. No logic changes.

### Files to move

- `lib/player/` → `features/player/engine/`
- `lib/vendor/hls.js/` → `features/player/engine/vendor/hls.js/`

### Import updates required in

- `app/_layout.tsx` (player provider import)
- `features/player/components/*.tsx` (any that import from `lib/player/`)
- `lib/state.ts` (imports `EQSettings`, `EQFrequency`, `EQ_FREQUENCIES`, `DEFAULT_EQ_SETTINGS` from `./player/equalizer-types`)

### Verification

```bash
bunx eslint .
bun web   # play a track, skip, shuffle, adjust EQ, test volume
```

---

## Phase 5 — Auth Hook + Hooks Consolidation

**Scope**: Move auth hook; consolidate the orphaned `hooks/` directory.

### Step 5a: Auth hook

- Move `lib/hooks/use-auth.ts` → `features/auth/hooks/use-auth.ts`
- Update import in `app/_layout.tsx`

### Step 5b: Orphaned hooks directory

- Move `hooks/use-debounced-loading.ts` → `lib/hooks/use-debounced-loading.ts`
- Update import in `components/debounced-loader.tsx`
- Delete now-empty `hooks/` directory

### Verification

```bash
bunx eslint .
bun web   # login flow, verify authenticated shell loads
```

---

## Phase 6 — Hook Consolidation (use-toggle-favorite)

**Scope**: Consolidate three near-identical hooks into one implementation. This is a logic change — write tests first.

### Write tests first

The existing hook tests from Phase 1 cover `useToggleFavoriteTrack`. Extend coverage before consolidating:

Create `features/library/hooks/__tests__/use-toggle-favorite.test.ts` using `renderHook` + `QueryClientProvider`:
```
// useToggleFavoriteTrack: favorited=true  → calls removeFavoriteTrack, shows "Removed" toast
// useToggleFavoriteTrack: favorited=false → calls favoriteTrack, shows "Liked" toast
// useToggleFavoriteAlbum: favorited=false → calls favoriteAlbum
// useToggleFavoriteArtist: favorited=false → calls favoriteArtist
// showToast=false option suppresses toast calls
// error case: mutation throws → shows error toast
// invalidateQueries is called after every successful toggle
```

### Implement the consolidation

Create `features/library/hooks/use-toggle-favorite.ts` with shared internal logic, exporting three named functions for callsite compatibility:

```typescript
export function useToggleFavoriteTrack(options?) { ... }
export function useToggleFavoriteAlbum(options?) { ... }
export function useToggleFavoriteArtist(options?) { ... }
```

Delete the three individual files.

### Verification

```bash
bun run test                # all tests pass (update import paths in test files)
bunx eslint .               # clean
bun web                     # like/unlike a track, album, artist
```

---

## Phase 7 — Light Player Cleanup (mse-audio-loader split)

**Scope**: Split `features/player/engine/mse-audio-loader.ts` (817 lines) into logical units. **No behavior changes.**

### Write tests first

Read the file fully to identify natural split points and any pure functions (e.g. cache lookup, queue ordering). Write tests for those pure functions in `features/player/engine/__tests__/` using plain Jest (`describe`/`test`/`expect`) — no React or native module mocking needed for pure data logic.

### Create `features/player/engine/mse-audio-loader/`

- `hls-segment-cache.ts` — segment caching and retrieval
- `hls-fragment-queue.ts` — buffering/queue management
- `mse-audio-loader.ts` — orchestration / public API only
- `index.ts` — re-exports the public API (so external imports are unchanged)

### Verification

```bash
bun run test
bunx eslint .
bun web   # play a track, seek, skip tracks, verify no audio glitches or stuttering
```

---

## Files NOT Touched (explicitly deferred)

| File | Reason |
|------|--------|
| `title-bar.tsx` | Kitchen-sink of functionality — its own refactoring task |
| `reorderable-track-listing.tsx` | Complex drag/drop — risk without proper component tests |
| `lib/state.ts` | Global atoms; moving player atoms creates wide import churn for low gain |
| Error handling standardization | Separate task |
| State persistence unification | Separate task |
