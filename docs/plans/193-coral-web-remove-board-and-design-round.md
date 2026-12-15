# 193: Coral.Web, remove board and design-round references

## Goal

The design boards and images left the repo in #190. Coral.Web's comments still cite them: rounds
(`Round W5`, `W8`, `iOS R84`), board names (`R9TrackMenu`, `WebMergeWizard3Grouped`), "rulings after W6",
`docs/design/web/boards`. Take them out. Keep the facts that explain a value or a why, said plainly.

## What was found

Scope: `src/clients/Coral.Web` (tracked files, without `bun.lock`) and `tests/clients/Coral.Web.Tests`.

Pattern used for the count:

```
\b[Bb]oards?\b|\b[RrWw][0-9]{1,3}[A-Za-z]*\b|docs/design|guardian|design session|[Rr]ulings? after|final[0-9]+
```

- 111 lines, 139 matches, in 42 files. All of them are comments (JS/TS, JSX `{/* */}` and CSS).
  Biggest: `src/index.css` (22 lines), `src/lib/menus.tsx` (8), `src/pages/Settings.tsx` (7).
- Two matches are radii, not rounds: `r4` in `index.css:907` and `r16` in `ui/Dialog.tsx:4`. They stay.
- No identifiers, class names, test names or screenshot names use round codes. Coral.Web has no UI
  screenshot tests (`tests/clients/Coral.Web.Tests` holds only `mediaSession.test.ts`, which has none).
  So step 3 of the task has nothing to rename here.
- `README.md` of Coral.Web has none.
- No user-facing string changes.

## What changes

Comments only. Per comment, one of:

1. **Label only** → delete the label, or the whole comment when the rest restates the code.
   - `/* MARK: Library pages (Round W3) */` → `/* MARK: Library pages */`
   - `{/* Round W18: "Disc N" only when the album has more than one disc. */}` → kept as
     `{/* "Disc N" only when the album has more than one disc. */}` (the code shows a condition, the comment says the rule).
   - `// Round W19: admins only, last.` → deleted if the code next to it already checks admin.
2. **Fact plus label** → keep the fact.
   - `/** Settings and its pages (Round W5): a 640px column of cards under the h1. */` → keep
     "a 640px column of cards" only if the CSS does not already say 640px next to it; else
     `/** Settings and its pages. */`.
   - `// W22: 272 wide so 'Don’t recommend this track' fits` → `// 272 wide so 'Don’t recommend this track' fits`.
   - `/* iOS R84: on the cover, the pill is 44px glass … */` → `/* On the cover, the pill is 44px glass … */`.
   - `(iOS R78): cover crossfade 240 ms, …` → `Track change: cover crossfade 240 ms, …` (timings kept).
3. **Points at a board or a design that is gone** → reword.
   - `App.tsx:44` "A route whose screen has no board yet: kept blank until the design session draws it."
     → "A route whose screen is not built yet: it stays blank."
   - `Player.tsx:94` "stays hidden on web until it has a board" → "stays hidden on web for now" is banned wording
     in copy but this is a code comment; written as "Expand (full-window Now playing) is hidden on web."
   - `icons.tsx:3` "The board's icon set (docs/design/web/boards), 24-unit grid." → "Icon set, 24-unit grid."
   - `index.css:1` header → `/* Coral web. Design rules: docs/design/web/README.md */`? No: the task bans
     `docs/design` in the code too, so → `/* Coral web */` (CLAUDE.md already points to the rules).
   - "as iOS R84", "(iOS R9TrackMenu)", "(R16NoCover)", "(iOS R32AlbumsList)", "iOS final46" → "as on iOS" or dropped.

Mentions of the design README and its commits (`README 756c9de`, `spec 05aabd0`, `(1779eef)`) and dated
"user ruling 2026-12-04" are not boards or rounds. They stay, except where the same parenthesis also holds a
round (then only the round goes). See open questions.

## Files

The 42 files from the grep, all under `src/clients/Coral.Web`:
`vite.config.ts`, `src/App.tsx`, `src/env.d.ts`, `src/index.css`, `src/lib/{artistNames,color,device,hooks,menus,playingFrom,recommendations,tracks}`,
`src/pages/{Album,Auth,Library,NowPlaying,Settings}.tsx`, `src/player/engine.ts`, `src/remote/{hub.ts,toasts.tsx}`,
`src/state/{artistNames,atoms,dialog,menu,net,remote,toast}.ts`,
`src/ui/{ArtistChooser,ArtistMerge,Cards,Cover,Dialog,Library,MenuHost,NowPlaying,PlayOn,Player,PlaylistDialogs,States,Toast,TrackChange,icons}.tsx`.

No other part of the repo changes. Commit in a few commits by folder (css, lib/state, pages, ui).

## How it is tested

- **No behaviour change, proved by the build:** run `bun run build` on main and on the branch and compare
  the `dist/` files byte for byte (`diff -r`). The minifier strips comments, so the output must be identical.
  If a hash differs, find the change that is not a comment and undo it.
- `bunx eslint .` passes, as on main.
- `bun run test` passes, as on main.
- `git diff main --stat` touches only `src/clients/Coral.Web` (and this plan).
- **Grep proof** in the report: the pattern above, plus the task's
  `\bR[0-9]{2,3}\b`, `\bW[0-9]{1,2}\b`, `board`, `docs/design`, returns nothing except the two radii (`r4`, `r16`),
  and `board` only inside `keyboard`.
- Report the count of references removed (expected 137 matches: 139 minus the two radii).

## Open questions

- Commit-hash citations (`README 756c9de`, `spec 483eb5f`, `(1779eef)`, about 40) point at design history,
  not at boards. Assumed out of scope: they stay. Say if they should go in the same pass.
- No round-coded test or screenshot names exist in Coral.Web, so nothing is renamed there.
