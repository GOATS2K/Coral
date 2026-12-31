# 582: A single click plays a track everywhere on the web

## In the app now

`bun dev` on the `coral` server, 1280×800 in Chromium and Firefox, and an iPhone 14 size:

- **Album:** a click on a title does nothing. A double-click plays. The panel's Up next and the Tracks page do the same.
- **Phone, Tracks:** a tap on a title does nothing.
- **Artist page:** one click plays. A double-click starts the track two times (the queue is built again on the second click).
- **Up next, double-click on a cover:** the first click plays and the list moves up. The second click lands on what is
  then under the pointer.
- **Phone, artist page, with a row's menu open:** a tap on a row closes the menu and also plays that row.

Both browsers count the second click of a double-click as 2 (`event.detail`), also when another row is under the pointer by then.

The only mix on the test server has no tracklist, so the start time field was read in code. A press in a field that ends
beside it was tried on a small test page: in Chromium the click goes to the row around the field.

## Goal

One click or tap anywhere on a track row plays it, in every list, as on Desktop.

## What changes

`TrackRow` gets one click handler for all lists. `clickToPlay` and the row's double-click handler go.

| On a row | Does |
| --- | --- |
| Click or tap on the title, number, cover, length or empty space | Plays |
| Second click of a double-click | Nothing, also when the list has moved or a dialog has closed under it |
| Plain click with rows picked | Clears the pick and plays |
| Ctrl/⌘-click, Shift-click | Picks where the list has picking. Never plays, at every width |
| ···, a link, "Maybe · 3 matches", +, "Make a tracklist" | Their own action |
| Start time in a tracklist | Edits the time |
| A click on a row while a start time is edited | Saves the time |
| The Queue's drag handle | Nothing |
| Drag, long press | As now |
| Enter on a row | Plays, as now |

- **Double-click:** the row ignores a click with `event.detail` above 1. It stops before `onPlay`, so Play on sends one
  command as well. The rule sits in the row, so the engine stays as it is.
- **Number and cover buttons:** they lose their own `onClick`. Their click reaches the row, so there is one way to play.
  Tab, Enter and Space on them still work: the browser makes a click with `detail` 0.
- **A press in the start time field that ends on the row** (selecting the text with the mouse) doesn't play. The row looks at
  where the press began. A click from the keyboard has no press, so it skips this check.
- **A click on a row while a start time is edited** only saves the time. The field saves and closes on blur, before the row
  gets its click, so the press (`pointerdown`) notes that a time was being edited.
- **A tap that closes a menu** only closes the menu. Without this, every such tap on a phone would start a track.
  `MenuHost` uses `swallowNextClick` from `state/menu.ts`, which long press already has. Touch only: with a mouse the click
  goes on to what is under it, as on Desktop.
- **A greyed row** is `GoneRow`, a component of its own. It stays as it is.
- **"Choose track" dialog:** a click on a row still picks it. The second click of a double-click no longer reaches the
  tracklist behind the dialog.

No text in the app changes.

## From #581 (pull request 553, merged)

Checked again after the merge: the code is as below.

- `src/pages/SharedAlbum.tsx` is new and passes `clickToPlay`. The switch goes there too.
- `src/pages/NowPlaying.tsx` passes `clickToPlay={!!shared}` in the phone player's queue. That goes too.
- Its design rule "One click on a track plays it, also in Up next of the phone player." is then true everywhere, so the
  line is cut.
- `e2e/share.spec.ts` clicks a title one time and expects it to play. It stays as it is.

## Files

In `src/clients/Coral.Web`:

- `src/ui/TrackRow.tsx`: the click handler; `clickToPlay`, `onDoubleClick` and the two buttons' `onClick` go.
- `src/ui/Tracklist.tsx`: `clickToPlay` and the two `stopPropagation` handlers for double-clicks go.
- `src/ui/ReleaseTracks.tsx`, `src/pages/Library.tsx`, `src/pages/SharedAlbum.tsx`, `src/pages/NowPlaying.tsx`: `clickToPlay` goes.
- `src/state/trackDrag.ts`: it already keeps where the button went down. It also notes that the press ended an edit. The row reads both.
- `src/index.css`: the start time keeps its width without the span around it.
- `src/state/menu.ts`, `src/ui/MenuHost.tsx`: a tap outside a menu only closes it.

`docs/design/web/README.md`:

- Track rows, new: — → "**Click:** one click or tap anywhere on a row plays it, in every list. The second click of a
  double-click does nothing. The ···, links, a tracklist's start time and the Queue's handle keep their own action."
- Track rows, new: — → "On touch, a tap outside an open menu only closes it."
- Picked rows: "Picking never plays; a plain click clears the pick." → "Picking never plays. A plain click clears the pick and plays the row."
- More like this: "Other track rows on the web play on a double-click or a click on the cover." → cut
- Play here: "a track double-click" → "a click on a track"
- A mix's rows: "Enter saves" → "Enter or a click elsewhere saves"
- Shared album: "One click on a track plays it, also in Up next of the phone player." → cut

## Tests

New `e2e/row-click.spec.ts`, on both sizes, with `@firefox`:

1. One click on a title plays: album, playlist, Tracks, Search, Queue, Up next.
2. A double-click in Up next plays the clicked track, and the next row doesn't start. On an album it starts the track one time.
3. In a tracklist, a click in the start time field, a text selection that ends beside it, and the click that ends the edit
   don't play. The Queue's handle doesn't play. No fixed waits.
4. Phone: a tap that closes a menu plays nothing.

Changed:

- `picking.spec.ts`: a plain click clears the pick and plays. Ctrl and Shift still don't play.
- `playOn.spec.ts`: with another device playing, a double-click on a row sends one `PlayTracks`.
- `search-pages.spec.ts`: the double-click test becomes a single click. `track-drag.spec.ts`: its three `dblclick` calls become `click`.

Run in the box, on both sizes: the files above, and those that use rows: `artist`, `artist-keys`, `mixes`, `mixes-page`, `playlist`,
`playlist-more-like-this`, `playlist-reorder`, `remove-folder` (greyed rows), `seeds`, `share`, `tracks`, `up-next-empty`.
Then `bunx eslint .`. CI runs the whole suite on the pull request.

By hand, on the `coral` server in Chromium, Firefox and a phone size: every list, a drag to a playlist, a long press, and a tracklist
made with Import. Safari on a real iPhone can't be tested in the box.

## Answers (2026-12-31)

The user said yes to both choices:

1. A tap that closes a menu plays nothing (touch only).
2. A click on a row while a start time is edited only saves the time.

## Size

About 30 lines of app code added and 20 removed.
