# 430 · Coral.Web: the production build loses the blur behind glass

## Goal

Every surface that sets a blur in `src/clients/Coral.Web/src/index.css` keeps it in a production build
(`bun run build`) in Chrome, Edge, Firefox and Safari. A CI check fails when it doesn't.

## Cause (checked on this branch)

- Vite 8.4.1 minifies CSS with lightningcss 1.33.0 (`build.cssMinify` defaults to lightningcss). Its targets come
  from `build.cssTarget`, which is Vite's `baseline-widely-available`: chrome111, edge111, firefox114, safari16.4,
  ios16.4 (`node_modules/vite/dist/node/chunks/node.js`, `convertTargets`).
- lightningcss handles `backdrop-filter` in its `FallbackHandler` (`src/properties/prefix_handler.rs`,
  `define_fallbacks! { … BackdropFilter(prefix) … }`, tag v1.33.0). When a rule has the property twice, the second
  declaration replaces the first one, prefix included. The prefix merge that `PrefixHandler` does for other
  properties is not done here. So `backdrop-filter: X; -webkit-backdrop-filter: X` becomes
  `-webkit-backdrop-filter: X` only. Chrome and Edge ignore that name, and the blur is gone.
- Measured with lightningcss's `transform` and Vite's targets:

  | Source | Built |
  | --- | --- |
  | `backdrop-filter:X; -webkit-backdrop-filter:X` (13 rules today) | `-webkit-backdrop-filter:X` |
  | `-webkit-backdrop-filter:X; backdrop-filter:X` (`.art-tile`) | both |
  | `backdrop-filter:X` alone | both (the prefix is added for Safari 16.4) |
  | `backdrop-filter:var(--glass-filter)` alone | both |

- `bun dev` serves the CSS without lightningcss, so dev is fine.
- Other declarations: I compared the property names of each source rule with the built rule. The only other
  differences are shorthands lightningcss writes on purpose (`overflow-x/-y` → `overflow`, `row-gap/column-gap` →
  `gap`, `top/right/bottom/left` → `inset`, `container-name/-type` → `container`). All are supported by the targets.
  Nothing else is dropped.

## Change

1. `src/index.css`: write only the standard `backdrop-filter` in all 14 rules and drop every
   `-webkit-backdrop-filter`. The build adds the prefix for Safari 16.4 to 17 from its targets. This is one rule for
   the whole file: write the standard property, the build adds prefixes. A short comment at the top of the glass
   tokens says so.
2. A check script, `src/clients/Coral.Web/scripts/check-built-css.ts` (run with `bun run check-css` after
   `bun run build`):
   - Reads `src/index.css` and the built CSS in `dist/assets/`, splits both into rules (selector, the @media or
     @supports it sits in, declarations).
   - For each source rule that sets `backdrop-filter` (or `-webkit-backdrop-filter`), finds the same rule in the
     built file and fails unless it has both `backdrop-filter` and `-webkit-backdrop-filter`.
   - Fails when a source rule with a blur has no matching built rule, so a selector the minifier rewrites shows up
     as a failure to look at.
   - Fails when the source writes `-webkit-backdrop-filter`, so the trap can't come back.
   - Prints each failing selector and its built declarations.
3. CI: `.github/workflows/dotnet.yml`, job `web`, gets a step "Built CSS keeps the blur" (`bun run check-css`)
   after Build. That job already builds the app on every pull request.
4. `package.json`: the `check-css` script. No new packages.

## Overlap with task 422 (Quick search, PR open)

422 adds the Quick search panel (`dialog.qs` in `src/index.css`) with
`backdrop-filter: blur(30px) saturate(1.6); -webkit-backdrop-filter: blur(30px) saturate(1.6)`. That rule has the
same bug, and the new check fails on it.

- If 422 merges first: rebase this branch on main, convert the `dialog.qs` rule to `backdrop-filter` only, and run
  the check.
- If this task merges first: 422 must drop its `-webkit-backdrop-filter` line when it rebases. The check names the
  rule and says what to write, so 422's CI shows the fix. I also leave a note for 422 (suggest_note) to write only
  `backdrop-filter`.
- Either way, the Quick search panel is one of the surfaces checked. The check covers every source rule with a blur,
  so `dialog.qs` is checked once it is in `index.css`. The computed-style check and the screenshots add the open
  panel when it is on main.

## Files

- `src/clients/Coral.Web/src/index.css`
- `src/clients/Coral.Web/scripts/check-built-css.ts` (new)
- `src/clients/Coral.Web/package.json` (script only)
- `src/clients/Coral.Web/tsconfig.node.json` and `eslint.config.js`: `scripts/` is linted as Node code.
- `.github/workflows/dotnet.yml`
- `src/clients/Coral.Web/README.md`: one line on `check-css` and the CSS prefix rule.

## Copy

No user-facing copy changes. CI log lines of the new check (developer text):

- — → "Built CSS keeps the blur in N rules."
- — → "No blur in the build: <selector>. Built: <declarations>."
- — → "No built rule for <selector>."
- — → "Write backdrop-filter only. The build adds -webkit-backdrop-filter: <selector>."

## Testing

- Run the check on main's CSS first: it must fail on the 13 rules. Then on the branch: it must pass.
- `bun run build`, then `bun run preview` against the coral service. In Chromium (playwright-cli), read
  `getComputedStyle(el).backdropFilter` of the open context menu, the player bar and a toast: `none` before,
  the blur after.
- Firefox and Safari: the built CSS has `backdrop-filter` (Firefox 103+, Safari 18+) and `-webkit-backdrop-filter`
  (Safari 16.4 to 17). The box has only Chromium, so this is checked in the CSS.
- Before and after screenshots from the production build (preview), a menu, the player bar and a toast, in dark and
  light, at 1280×800, added to the task.
- `bunx eslint .` and `bun run e2e` pass.

## Open questions

- Should `bun dev` also add the prefix, by setting `css.transformer: 'lightningcss'` in `vite.config.ts`? Without it,
  Safari 16.4 to 17 shows no blur in `bun dev` only. I assume no: it changes how dev handles all CSS for an old
  Safari in development. Production is the target here.
- Fix upstream: lightningcss could merge the prefix in `FallbackHandler` as `PrefixHandler` does. Out of scope. The
  check catches it if a later version changes the output.
