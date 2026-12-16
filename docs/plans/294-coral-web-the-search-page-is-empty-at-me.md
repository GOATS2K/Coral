# 294: Coral.Web: the search page is empty at medium widths, and fast typing loses letters

## Goal

1. At every width there is exactly one search field on the Search page: the sidebar's at 1024 px and wider, the
   page's own below 1024 px. Today, from 768 px to 1023 px, there is none.
2. Typing fast keeps every letter, in both fields.

## What I found

- **Bug 1.** `index.css` hides `.sidebar` and shows `.rail` in `@media (max-width: 1023px)`. The page field in
  `src/pages/Search.tsx` has the class `narrow-only`, shown only in `@media (max-width: 767px)`. `narrow-only` is used
  nowhere else. The field also sets `autoFocus={window.innerWidth < 768}`: a second copy of the width rule, in JS.
- **Bug 2.** Both fields are controlled by the URL (`value={params.get('q')}`) and navigate on every key.
  React Router 7.18.7's `BrowserRouter` runs every location update inside `React.startTransition` (`useTransitions`
  is unset, see `node_modules/react-router/dist/development/chunk-Z7SQORRT.mjs:7114`). So after a key the input
  renders again with the old URL value, the browser puts the old text back, and the next key is added to that.
- The sidebar field is mounted at all widths (CSS hides it), and so is the page field. Both can be in the DOM at once.

## What changes

### One rule for which field shows (bug 1)

- `index.css`: the page field gets the class `page-search`. Its base rule is `display: none`. In the
  `max-width: 1023px` block it becomes `display: flex`, on the line after `.sidebar { display: none; }` and
  `.rail { display: flex; }`, with a comment that the three go together. `.narrow-only` is removed.
  (Done on this branch, as the design.)
- Focus: the page field takes the focus on open when it is visible (`input.checkVisibility()` in an effect). JS no
  longer has its own width. Below 768 this gives the same result as today's `autoFocus`. From 768 to 1023 the field
  now gets the focus too. At 1024 and wider the page field is hidden and does not take the focus.

### One field component, with its own text (bug 2)

- New `src/ui/SearchField.tsx`: the field markup used by both places (magnifier, input, clear button), with a
  `className` prop (`page-search` for the page).
- New `searchTextAtom` (Jotai, in `src/state/atoms.ts`) holds the text while the user types. Both fields read and
  write it, so the two never disagree, also after a resize across 1024.
- On a key: set the atom (synchronous, so the input keeps the letter), then navigate to `/search?q=…`
  (replace when already on `/search`) with `state: { typed: true }`, keeping the `type` filter.
- When the location changes (`location.key`), the field takes the text from the URL (or empty off `/search`), unless
  the change came from typing: navigation type is not `POP` and `state.typed` is set. So Back and Forward, a link to
  `/search?q=…`, and leaving Search all set the field. The lagging URL updates from typing are ignored.
- Clear button: sets the text to empty and navigates like a key. Enter in the sidebar field off `/search` opens
  Search as today.
- `Search.tsx` keeps reading the query for results from the URL (debounced, as today). Its own `onChange` and the
  sidebar's `search()` go away.

### Design (for approval)

- Board: the Search page at 834 px in four shots, on the kiruna task: empty light, empty dark, with results light,
  with results dark. They are drawn from the real styles on this branch (the `page-search` CSS rule) with `bun dev`
  and the coral service's music. The user approves them before the rest is built. They do not go in the repo.

- Below 1024 the Search page shows the existing search field (36 tall, r8, Field fill, focus ring) above the scope
  pills, full width of the content column, 16 below. Same as the phone today.
- The page field gets the clear button the sidebar field already has (on the phone too).
- No copy changes. The field keeps the placeholder "Search" and the label "Clear search".
- Design README, Breakpoints, Tablet line: "a 76px icon rail replaces the sidebar, and the player bar drops volume."
  → "A 76px icon rail replaces the sidebar, and the player bar drops volume. The Search page shows its own search
  field."

### Empty search at 1024 and wider (left as it is)

After the clear button, the page is empty next to the sidebar field. My suggestion: keep the page empty and keep
the focus in the sidebar field, so the user can type again. That needs no new UI. (Clearing already leaves the focus
there, since the clear button sits in the field.) Not part of this task.

## Files

- `src/clients/Coral.Web/src/index.css`: the `page-search` rules (done), remove `narrow-only` (done).
- `src/clients/Coral.Web/src/ui/SearchField.tsx`: new.
- `src/clients/Coral.Web/src/state/atoms.ts`: `searchTextAtom`.
- `src/clients/Coral.Web/src/ui/Shell.tsx`: Sidebar uses `SearchField`.
- `src/clients/Coral.Web/src/pages/Search.tsx`: uses `SearchField`, drops its own field and the width check.
- `src/clients/Coral.Web/e2e/search.spec.ts`: new tests. `e2e/mock-api.ts`: a mock for `GET /api/search`.
- `docs/design/web/README.md`: the Tablet line above.

## Tests

- `e2e/mock-api.ts`: `GET /api/search` answers from the fake library (albums, tracks and the artist whose names
  contain the query, top result the first match). The real mode uses the coral service's music.
- `e2e/search.spec.ts`:
  1. **One field at each width.** For 390, 834, 1023, 1024 and 1280: set the viewport, open `/search`, expect exactly
     one visible `searchbox` named "Search", type a term, expect results (the "Top result" heading).
     Below 1024 the field has the focus. Runs once per
     project; the widths are set inside the test.
  2. **Fast typing.** Type "hybrid minds" with `pressSequentially` and no delay. The field depends on the project's
     size, so the two projects cover both fields:
     - desktop (1280): open Home and type into the sidebar's field. This is the user's case.
     - phone (390): Home has no field below 1024, so tap the search circle and type into the page's field.
     Expect the field to have the value "hybrid minds" and the URL to have `q=hybrid+minds` (or `%20`).
     Then Back to Home (the sidebar's field empties, the page's field goes) and Forward (the text comes back).
  3. **Clear and links.** Open `/search?q=…`: the field has the text. The clear button empties it, the URL and keeps
     the focus in the field.
- Both must fail on main: (1) at 834 and 1023 there is no visible field; (2) letters are lost. I'll run them on main
  first (with the new mock) to see them fail, then on the branch. No `waitForTimeout`.
- `bun run e2e` (mocked) and `CORAL_E2E=coral bun run e2e` (real music), `bunx eslint .`.
- Manual check in the box with `playwright-cli` (as CLAUDE.md says) at 834 and 1280: Back/Forward, clear button, a
  link to `/search?q=…`.

## Open questions

- None that block. I assumed the page field should also get the clear button, since it is now the same component
  as the sidebar's. The screenshots show it.
