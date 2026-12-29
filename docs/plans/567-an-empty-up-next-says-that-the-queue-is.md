# 567: An empty Up next says that the queue is empty, and what More like this plays from

## In the app now

I used main with the test server's real music: the web app in a browser, and the desktop app as a headless render.
In both I played the last track of an album and opened the panel and the Queue page. On web I also opened Now playing
at phone size.

| Where | More like this on | More like this off |
|---|---|---|
| Web, panel | Nothing up next. | Nothing up next. |
| Web, Queue page | Nothing up next. More like this plays after this track. | Nothing up next. |
| Web, Now playing (narrow) | Nothing up next. More like this plays after this track. | (code) Nothing up next. |
| Desktop, panel and Queue page | Nothing up next. | Nothing up next. |

Also seen:

- Web with Repeat All on still says "More like this plays after this track." The queue starts again there, so the line
  is wrong. In the code, Repeat One has the same fault.
- Desktop: play a More like this track, then press Clear. The queue then has none of the user's tracks, and the line
  still shows. This is the case where no track may be named.
- Web, Now playing: a long title wraps. A very long title without spaces runs out of the page.

## Goal

The line says the same thing in every place, on web and desktop. With More like this on, it names the last track in the
queue.

## Copy

| Before | After |
|---|---|
| Nothing up next. | The queue is empty. |
| Nothing up next. More like this plays after this track. | The queue is empty, playing more like {title}. |

The words are the user's own.

## What changes

The title shows when all of these are true. Otherwise the line is "The queue is empty."

- More like this (∞) is on.
- Repeat is off. With Repeat All or Repeat One, More like this doesn't play.
- The queue has a track. The title is the last one's.

**Web**

- One small component, `UpNextEmpty`, has the line. The panel, Now playing and the Queue page use it.
- `queueAtom` never holds a clicked More like this track, so its last entry is the right one. The queue can become empty
  while such a track plays: then no title.
- When ∞ has added its tracks to the queue, they are in the list on web, so the last of them is named.
- `.empty-line` gets `overflow-wrap: anywhere`, so a long title without spaces wraps too.

**Desktop**

- `NowPlayingViewModel.UpNextEmpty` makes the line from the last queue entry that isn't `Auto`. The lists hide `Auto`
  entries, so they are never named.
- The line updates when the queue, ∞ or Repeat changes. The Queue page listens for ∞ and Repeat too: today it only
  updates with the queue.
- Both text blocks already wrap. No XAML changes.

When the line shows stays as it is.

## Files

- `src/clients/Coral.Web/src/ui/NowPlaying.tsx`: `UpNextEmpty`, used in the panel
- `src/clients/Coral.Web/src/pages/NowPlaying.tsx`, `src/clients/Coral.Web/src/pages/Queue.tsx`: use it
- `src/clients/Coral.Web/src/index.css`: the wrap, and a comment that quotes the old line
- `src/clients/Coral.Desktop/ViewModels/NowPlayingViewModel.cs`, `src/clients/Coral.Desktop/ViewModels/Pages.cs`
- `docs/design/web/README.md`: the line under "Empty lines", with the rule for the title
- Tests: `tests/clients/Coral.Desktop.Tests/StateTests.cs`, one new `src/clients/Coral.Web/e2e/up-next-empty.spec.ts`

## Tests

- **Desktop:** `UpNextLineIsTheSameWithAutoplayOnOrOff` is replaced by one test of the new line: the last track's title
  with ∞ on, the short line with ∞ off or Repeat on, and no title after Clear while a More like this track plays.
  Run `StateTests`, `PlayerTests`, `PlayerBarTests`, `MixTests`, `ButtonNameTests` and `QuickSearchTests`.
- **Web:** one e2e test at phone and desktop size: play an album's last track, see the title in the panel or Now playing
  and on the Queue page, turn ∞ off, see the short line. Run it with `seeds.spec.ts` and `playOn.spec.ts`. ESLint on the
  changed files.
- **By eye:** both apps with real music, light and dark, with a long title: the narrowest panel, the Queue page and
  Now playing on a phone.
- The other tests run in the pull request's checks.

The web packages are not installed in this box. The web tests run in a copy outside the repo with its own install.

## Open questions

None block the work. Assumed:

- With Repeat on, the short line shows.
- A track with no analysis has no similar tracks. The line still follows the ∞ button, and "Similar tracks appear here
  after Coral analyses this track." shows below it as today.
- iOS keeps its own line, "This is the last track." The task names desktop and web only.

## Size

About 30 lines of app code: 15 web, 15 desktop.
