# 568: A bubble on your avatar shows when an update for the app or the server is available

## In the app now

- **Web** (the branch's `bun dev` on the coral server, 1280, 900 and iPhone 14 wide): the avatar never shows a sign. At
  1280 it is a picture and only the gear opens Settings. At 900 and on the phone's Home the avatar opens Settings. With
  a newer release in the server's answer, "Server update available: 2.2.0" shows only far down in Settings, under About.
- **Desktop** (the real window, drawn headless on the coral server, with an update found): a coral dot sits on the
  Settings gear at 1280 and on the avatar at 900. A click on the gear opens Settings at its top, and the Updates card is
  far below. At 900 the avatar opens the More menu, which says nothing about an update.
- The dot goes away while the update downloads and after a failed download, though the update is still there
  (`UpdatesViewModel.HasNotice`).

## Goal

One sign in one place: a bubble on the user's avatar when the app or the server has an update. It says "Update available"
on hover and leads to where Settings names the update. Web and desktop match.

## Design (in this commit, waiting for approval)

- **Bubble:** 12px, in the brand text colour, with a 10px up arrow in the avatar's text colour. It sits 4 outside the
  avatar's top right. A 2px gap is cut out of the avatar, so it fits every background (sidebar, phone wash, Mica). The
  arrow gives it a meaning on phones, where nothing hovers.
- It belongs to the avatar, so it moves with it. The avatar's place is unchanged.
- **Hover:** "Update available", above the avatar, left edges aligned, 8 clear. In the narrow sidebar it moves to the
  avatar's right with task 566, as that task's other tooltips.

| Where | A click with an update | Without an update |
|---|---|---|
| Full sidebar, both apps | Avatar: Settings, scrolled to About. The gear opens Settings at its top | The avatar is a picture, as now |
| Narrow sidebar, both apps | Settings, scrolled to About | Settings. On desktop the More menu goes, as in task 566 |
| Phone Home, web | Settings, scrolled to About | Settings, as now |

About names the server's update. On desktop the Updates card, with Download, is right under it.

## Task 566 lands first

Its branch (`kiruna/566-the-narrow-sidebar-has-the-same-items-as`) puts Favourites, Recently played and Downloads in the
rail, removes the desktop's More menu and makes the circle open Settings. Here the circle opens Settings too, so
those pages need 566's rail items: this task merges after 566. The build starts by merging main with 566 in it.

- `MainWindow.axaml`, `Shell.tsx` and `index.css` conflict. Keep 566's rail, its circle item (60 × 44) and its place. Put
  this task's bubble, command and names on that circle.
- 566 removes `RailMenu` and `RailMenuLit`. This branch no longer uses them and leaves the removal to 566.
- 566's web rail tooltip shows an item's `aria-label`. The circle's tooltip must say "Update available", so it gets its
  own tooltip text there.

## What is left to build

1. **Web:** `Avatar.tsx` reads `GET /api/Version` (the query Settings uses, shared key) when the app opens and every hour,
   and compares with `serverAbout`. It replaces `serverUpdateAtom`, a stand-in that is always false now. A failed read
   shows no bubble.
2. **Desktop:** the shell reads the server's version after sign-in and every hour, and Settings passes on what it reads.
   It sets `Updates.ServerHasUpdate` on the UI thread. It is false with the built-in server (`OnThisComputer`), after
   sign-out, after a switch of library and after a failed read. A late answer from the library before is dropped. No locks.
3. **Desktop:** the bubble stays while a found update is downloading, or after its download or install failed.
4. **Desktop:** Settings scrolls to About again when its rows have loaded (Last.fm above it can appear late), unless the
   user has scrolled.
5. **Admins only for the server's update**, if approved (see Open questions).
6. **`docs/design/web/README.md`:** "Update notice" moves from Desktop to the parts for both apps, with the rules above.
   The rail's initial circle gets its line for both apps. Task 566 removes the lines about the desktop's menu.

## Copy

| Where | Before → after |
|---|---|
| Hover, full sidebar's avatar | — → "Update available" |
| Hover, narrow sidebar's avatar, desktop | "More" → "Settings", or "Update available" with an update |
| Hover, narrow sidebar's avatar, web | "Settings" → "Update available" with an update |
| Screen readers: full sidebar's avatar | — → "Update available" |
| Screen readers: gear, desktop | "Settings, update available" → "Settings" |
| Screen readers: narrow avatar, desktop | "More" → "Settings", or "Settings, update available" with an update |
| Screen readers: narrow and phone avatar, web | "Settings" → "Settings, update available" |

## Files

- Web: `src/ui/Avatar.tsx` (new), `src/ui/Shell.tsx`, `src/ui/icons.tsx`, `src/index.css`, `src/pages/Settings.tsx`,
  `src/lib/version.ts` or `src/api/queries.ts` (the shared query), `src/state/atoms.ts` (the stand-in goes away).
- Desktop: `Views/MainWindow.axaml(.cs)`, `Views/Styles.axaml`, `Views/SettingsView.axaml(.cs)`, `ViewModels/Updates.cs`,
  `ViewModels/ShellViewModel.cs`, `ViewModels/Settings.cs`, `Theme/Icons.cs`.
- `docs/design/web/README.md`.

## Tests

- Web, one new test in `e2e/settings.spec.ts`, on phone and desktop: a newer release shows the bubble, and a click opens
  Settings with the server's line in view. The existing "no update notice" tests also check that there is no bubble.
- Desktop: one test that a newer server sets the bubble, and that the built-in server and (if approved) a user who isn't
  an admin don't. In 566's `ResizableBarsTests` check that the circle opens Settings, an update makes it open at About.
  `UpdateTests` checks the bubble through a download. `UpdatesViewTests` draws it in both sidebars.
- Code that uses it: `UpdateTests`, `UpdatesViewTests`, `SettingsVersionTests`, `SettingsAboutViewTests`,
  `ButtonNameTests`, `TabletLayoutTests`, `ResizableBarsTests`; `settings.spec.ts`, `resizable-bars.spec.ts`,
  `app.spec.ts` (Firefox too for the look). PRs have checks, so the whole suite runs there.
- By hand: both apps against the coral server again, with a newer release in the answer.

With the design code of this commit, those desktop tests pass (127), and so do `settings.spec.ts` and
`resizable-bars.spec.ts`. One line of `UpdatesViewTests` changed, because the dot is now a bubble.

## Open questions

1. **Do people who aren't admins see the server's update?** Suggestion: no bubble for them, as they can't install it and
   the bubble would stay until someone else acts. The line under About stays for everyone. The desktop app's own update
   shows to everyone, as each person installs it.
2. While the server has an update, the web's narrow and phone avatars open Settings at About each time, as they are the
   only way to Settings there. Suggestion: keep it, since About is far down the page.

## Size

About 190 lines of app code: about 120 in this commit, about 70 for the logic.
