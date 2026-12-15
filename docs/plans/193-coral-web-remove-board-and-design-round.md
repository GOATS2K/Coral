# 193: Coral.Web, remove board and design-round references

## Goal

The design boards and images left the repo in #190. Coral.Web's comments still cite them: rounds
(`Round W5`, `W8`, `iOS R84`), board names (`R9TrackMenu`, `WebMergeWizard3Grouped`), "rulings after W6",
`docs/design/web/boards`. They also cite design history by commit hash (`README 756c9de`, `spec 483eb5f`,
`(1779eef)`), by date and source (`user ruling 2026-12-04`), and by review labels (`Overseer finding`,
`Finding 39`). Take all of these out. Keep the facts that
explain a value or a why, said plainly.

## What was found

Scope: `src/clients/Coral.Web` (tracked files, without `bun.lock`) and `tests/clients/Coral.Web.Tests`.

Pattern used for the count:

```
[Bb]oards?|[RrWw][0-9]{1,3}[A-Za-z]*|docs/design|guardian|design session|[Rr]ulings?|final[0-9]+|[0-9a-f]{7}|20[0-9]{2}-[0-9]{2}-[0-9]{2}|README|spec's|[Ww]eb design
```

The first part finds boards and rounds. The second part finds design history: commit hashes, dates,
"ruling", "README" (the design README), "the spec's", "Web design". The last part finds review labels:
`Overseer`, `Finding <n>`, `BUG`, `QA`.

- 155 lines, 243 matches, in 47 files. All of them are comments. All of them are comments (JS/TS, JSX `{/* */}` and CSS).
  Biggest: `src/index.css` (22 lines), `src/lib/menus.tsx` (8), `src/pages/Settings.tsx` (7).
- Review labels: 5 matches on 5 lines in 4 files, all comments:
  - `src/App.tsx:129` `(Overseer finding)` on the AdminOnly comment.
  - `src/lib/folders.ts:17` `(Overseer finding: onboarding stayed at "0 tracks")` and `:33`
    `(Overseer finding: the count stayed put through scans this page didn't start)`.
  - `src/pages/Album.tsx:23` `Finding 39:` on the genre count comment.
  - `src/player/engine.ts:204` `Finding 42:` on the Previous restart rule.
  - `BUG` and `QA` (whole words) match nothing in Coral.Web or its tests. A looser search for `bug` only finds
    `npm-debug.log*` and similar lines in `.gitignore`; `\bBUG\b` does not match them, so nothing is kept there.
- With the review labels the totals are 160 lines, 248 matches, in 47 files (the 4 files above were already
  in the list).
- Three matches have nothing to do with design. They stay:
  - `r4` in `index.css:907` and `r16` in `ui/Dialog.tsx:4` are corner radii.
  - `b3c97a9` in `lib/tracks.ts:5` names the server commit that started sending `sortIndex`. It is a
    server version, so it stays. The `user ruling 2026-12-04` on the same line goes.
- `tests/clients/Coral.Web.Tests/mediaSession.test.ts` has three date matches (`'2026-12-14T12:00:00.000Z'`,
  twice on line 15 and once on line 43). They are test data, not design history. They stay, and the test
  file is not edited. The counts above (243, 155, 47) are for `src/clients/Coral.Web` only and leave these out.
- No other hash or date in Coral.Web matches (no library versions or bug links in comments).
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
   - `Player.tsx:94` "Expand (full-window Now playing) stays hidden on web until it has a board."
     → "Expand (full-window Now playing) is hidden on web."
   - `icons.tsx:3` "The board's icon set (docs/design/web/boards), 24-unit grid." → "Icon set, 24-unit grid."
   - `index.css:1` "Coral web: Round W1 (docs/design/web/README.md, docs/design/web/boards/*.html)." → `/* Coral web */`.
     The task bans `docs/design` in the code, and CLAUDE.md already points to the rules.
   - "as iOS R84", "(iOS R9TrackMenu)", "(R16NoCover)", "(iOS R32AlbumsList)", "iOS final46" → "as on iOS" or dropped.

4. **Design history** (commit hashes, `README …`, `spec …`, `user ruling <date>`, `copy final in …`,
   `(Web design, option b)`, `desktop rulings`) → remove the citation. Keep the rule or the reason in plain
   words when the code does not already show it. Delete the comment when nothing is left.
   - `/* One disabled opacity (shared ruling 77ee02c): anything disabled or greyed is drawn at .4. */`
     → `/* One disabled opacity: anything disabled or greyed is drawn at .4. */`
   - `/** Compilations read "Various Artists", title-cased (user ruling 2026-12-04). */`
     → `/** Compilations read "Various Artists", title-cased. */`
   - `// Spec 483eb5f: both links expand in place (Show → Hide, Show all N → Show fewer).`
     → `// Both links expand in place (Show → Hide, Show all N → Show fewer).`
   - `// One track (b8ba102): the same copy for every reason.` → `// One track: the same copy for every reason.`
   - `// Stays open; the footnote says so (README f6ca339).` → `// Stays open; the footnote says so.`
   - `/** Keep apart (Round W19, Undo added 2026-12-06): …` → `/** Keep apart: …`
   - `// Copy per 978b2c4 (the user's copy rule): brief, no reassurance lines; hidden while the name is empty.`
     → `// Hidden while the name is empty.` (the copy rule lives in CLAUDE.md).
5. **Review labels** (`Overseer finding`, `Finding <n>`) → remove the label. Keep the reason in plain words.
   - `App.tsx:129` → `/** Server settings pages are admin only: anyone else opening one directly goes back to Settings. */`
   - `folders.ts:17` → `… so watch() keeps refreshing for a few seconds to catch it. Without this, onboarding stayed at "0 tracks".`
   - `folders.ts:33` → `// Scans from anywhere (another client, the API, the file watcher) come in over /hubs/library, so the count
     also moves for scans this page didn't start. Progress reloads at most once a second.`
   - `Album.tsx:23` → `// Until every server splits multi-value tags, count the part before the first ';', '/' or ','.`
   - `engine.ts:204` → `* Previous restarts the track only once it has really played 3 s …` (rest unchanged).

## Files

The 47 files from the grep, all under `src/clients/Coral.Web`. The design-history pass adds
`src/lib/{fitYears,folders,format}.ts`, `src/ui/{Shell,TrackRow}.tsx` to this list:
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
  `\bR[0-9]{2,3}\b`, `\bW[0-9]{1,2}\b`, `board`, `docs/design`, the hash and date patterns on their own, and
  `Overseer`, `[Ff]inding [0-9]+`, `\bBUG\b`, `\bQA\b` on their own,
  return only the kept matches: `r4`, `r16`, `b3c97a9` in `src/clients/Coral.Web`, and the three test-data
  dates in `mediaSession.test.ts`. `board` shows only inside `keyboard`. The proof runs over both folders and
  lists the test dates as kept.
  The review-label patterns return nothing.
- Report the count of references removed (expected 245 matches: 248 minus the three kept),
  split into boards and rounds, design history, and review labels (5).

## Result

- 246 references removed on 162 lines in 47 files: 133 boards and rounds, 108 design history, 5 review labels.
  Two lines more than counted above: `index.css:843` (`README 756c9de, desktop rulings`) and `MenuHost.tsx:127`
  (`Web design, W15 review`). The first count filtered out lines with "keyboard" on them.
- Also kept: the all-zero GUID `noTransfer` in `remote/hub.ts:51` (code, matches the hash pattern) and
  `onboarding` / `Onboarding` (matches `board`).

## Open questions

- None. No round-coded test or screenshot names exist in Coral.Web, so nothing is renamed there.
