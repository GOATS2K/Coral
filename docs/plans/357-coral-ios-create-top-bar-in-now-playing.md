# 357: Coral.iOS top bar on Now playing and the album page

## Goal

The buttons over the top of the cover (back, ···, close, Play on) hide part of the art on the album page and in Now
playing. Move them into a 44pt top bar under the status bar, and put the art under the bar, so the whole cover shows.
The bar is the artist page's bar (`PageBar`).

## What changes

### Album page (`AlbumView`)
- The artist page's `PageBar` is always shown: "‹ <previous page>" on the left, ··· (the album menu) on the right,
  the Offline pill in the middle while offline.
- The art starts under the bar (status bar + 44pt), full width and square. No top scrim and no dark circles over it.
- At rest the bar sits on the Wash with no fill. When the panel reaches the bar, the bar turns frosted with a hairline
  and the album title shows in the middle (as today's scrolled bar).
- The bar's title is centred on the screen. Today it is centred in the space between the back button and the
  trailing controls, so it sits off centre. The fix is in `PageBar`, so the artist, Discography, playlist and
  collection pages get a centred title too. The title keeps clear of the wider side (the back label is as wide as
  its text, up to 110pt).
- The status bar follows the theme (the art is no longer under it).

### Now playing (`NowPlayingView`)
- A 44pt bar above the art: Close (chevron down) on the left, the title of what is playing in the middle
  (`player.source`: the album, playlist or artist name, or "<track> radio"), Play on and ··· on the right.
- Plain glyphs in the page's text colour, as on the artist page. Play on keeps its dark pill with the device name
  while music plays elsewhere.
- The title is centred on the screen, clear of the wider side (the measured width of Play on and ···). When a long
  device name leaves less than 100pt for a centred title, the title sits between Close and the pill and is cut at its
  end. It never runs under a control.
- The art starts under the bar. No top scrim. The status bar follows the theme.
- Scrolled: the compact bar (cover, title, pause, progress) stays as it is.
- The More options and Play on menus draw their copy of the bar's buttons where the bar has them (plain glyphs over
  the dark scrim).

### Copy
- — → "Untrue" (the playing source's title, as tagged; no new words)
- VoiceOver: — → "Playing from <title>" on the bar's title.
- No other copy changes.

### Design rules (`docs/design/ios/README.md`)
- Album page: "Full-bleed square cover at the top with the top scrim, a back circle and a ··· circle over it." →
  "A 44pt top bar (the artist page's): ‹ back and ···. The square cover sits under it."
- Page bars: — → "The inline title is centred on the screen."
- Now playing: "Full-bleed cover with the top scrim. Over it: Close (chevron down) on the left; Play on and More
  options on the right, all on dark .55 circles." → "A 44pt top bar: Close (chevron down) on the left, the playing
  source's title in the middle, Play on and More options on the right, as plain glyphs. The square cover sits under
  it."
- Circles over cover art: drop "close, Play on, ···, back, the album" from the list (playlist and queue keep theirs).

## Files
- `src/clients/Coral.iOS/Coral/UI/LibraryPages.swift`: `AlbumView` layout, `PageBar.height`, `PageBar`'s centred
  title.
- `src/clients/Coral.iOS/Coral/UI/NowPlayingView.swift`: `topBar`, `art`, scroll spacer and threshold, status bar
  scheme, `PlayOnButton(plain:)`, the menus' button copies.
- `src/clients/Coral.iOS/CoralUITests/CoralUITests.swift`: `testShotsTopBars` (screenshots of both screens and the
  two menus, from the real server).
- `docs/design/ios/README.md`: the lines above.

## Tests
- `testShotsTopBars` against the coral service (`scripts/test-server.sh`), dark and light: album at rest and
  scrolled, Now playing at rest, with ··· open, with Play on open, and scrolled.
- Run the existing UI tests that touch these screens (Now playing add to playlist, Play on, More like this tap,
  next in place, album hero) and the unit tests.
- Check by hand: swipe back on the album page, pull down to close Now playing, the More like this cover flight to the
  compact bar, VoiceOver labels of the new bar.

## Open questions
- The playlist page has the same cover with circles over it. I left it as it is, since the task names the album page.
  Should it get the bar too?
- Should a tap on the Now playing title open what is playing (the album, playlist or artist)? I left it as plain text.
- The first attached image is an invoice, so I did not use it.
