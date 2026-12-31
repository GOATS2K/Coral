# Coral iOS design rules

iOS sets Coral's design language. The web and desktop apps take it and adapt it to their platform.

These rules and the code are the design of the Coral iPhone app (`src/clients/Coral.iOS`). Read them before you
change any UI. The tokens live in `Coral/UI/Theme.swift` and the shared parts in `Coral/UI/Components.swift`. When
this text and the code differ, ask which one is right before you build on either.

A screen, state, sheet or menu these rules do not cover is designed first in code on its kiruna task (requireDesigns).
Build it with the real styles and fake data, show screenshots in dark and light, and wait for the user's approval
before you build the rest. Never invent UI.

## Copy

The user's rule, for every screen of every Coral app: "Keep your copy brief, accessible to non-English native
speakers and do not use negative contradictions like "this, not that" or "Nothing is lost; they continue when the
folder is back"."

- Short sentences. Common words. One idea per sentence. Labels and buttons are 1 to 3 words.
- Say what happens or what to pick. Cut any sentence that can go. Do not explain how the system works inside.
- Never write contrasts ("X, not Y", "instead of", "rather than"), reassurance ("Nothing is lost", "Don't worry"),
  filler ("simply", "just", "easily", "right away"), idioms, em dashes or dash asides, or questions to the user.
- Contractions are fine. Use curly apostrophes and quotes in the app (’ “ ”).
- Say "tracks" in copy and VoiceOver. Never "songs".
- Titles, artists and albums show exactly as tagged. Do not add a "with" line or rewrite "(feat. …)".
- Counts use the plural helper: "1 track", "2 tracks", "1 release".
- Durations in album, playlist and queue headers: "1 h 15 min", a whole hour "2 h", under an hour whole
  minutes rounded down ("59 min"), under a minute seconds ("24 sec"). VoiceOver reads the words in full
  ("1 hour 15 minutes"). Show no length when there is nothing to time: the line keeps only the track count, never
  "0 sec". Track times are "3:12", or "1:02:03" past an hour.

## Apple HIG

The user's rule: follow Apple's Human Interface Guidelines. In this app that means:
- Every tap target is at least 44 × 44pt, even when the drawn shape is smaller (chips draw 34pt, pills 32pt).
- Use the system parts: the native tab bar with its bottom accessory, system `Menu` for every ··· and sort menu,
  sheets with a grabber, swipe actions on rows, the system route picker for AirPlay, Live Activities for downloads.
- Text uses Dynamic Type styles (`.largeTitle`, `.title2`, `.headline`, `.body`, `.callout`, `.subheadline`,
  `.footnote`, `.caption`). Fixed sizes are only for glyphs and the few places listed below.
- Respect safe areas. Content never sits under the status bar or the home indicator unless it is full-bleed art.
- Icons are SF Symbols. The only drawn icons are the tab bar's outline set, the Tracks two-note glyph and
  the Play on devices glyph.
- Reduce Motion: every move or fade becomes a 200 ms crossfade.
- VoiceOver: every control has a label in plain words. Greyed items say why ("Not downloaded"). Notices are announced.
- A system `Menu` cannot draw a greyed item that still taps. When a menu item works only online, keep it as drawn
  online and show the offline notice on tap.

## Layout

- The screen is the iPhone grid of 390 × 844pt (393 × 852 and 402 × 874 on newer phones). Scale nothing: margins
  stay fixed and content widths grow.
- Page margin: 16pt on both sides, everywhere. Cards, rows, hairlines and headers line up on it.
- Spacing steps: 4, 6, 8, 12, 14, 16, 20, 24, 28, 32pt.
- Tab pages (Home, Library, Playlists) and the Library tab’s pages: a 44pt top bar, then the large title (34/41 bold, tracking −0.7),
  then 16pt to the content.
- Section headers on Home: Title 2 (22/28 bold), 12pt to the content. Library page sections: Title 3 semibold,
  16pt to the content. No grey subtext under or beside a section title anywhere ("by sound", "from your library" are
  gone). "See all" sits on the title's baseline, in the accent text colour.
- Sections on the artist page sit 32pt apart. The first section under Play and Shuffle is 13pt down.
- Lists under the mini player and tab bar get a 190pt bottom inset so the last row rests above the bottom scrim.
- Notices and banners sit with their bottom edge 180pt up the screen, above the mini player.
- Search field top: 8pt under the safe area on every device.
- Settings pages: cards 16pt from the edges and 24pt apart.

## Type

All text is SF Pro through Dynamic Type. Sizes below are at the default size.

| Role | Style | Size / line | Weight |
| --- | --- | --- | --- |
| Large title (library pages, Settings) | largeTitle | 34/41 | bold, tracking −0.7 |
| Now playing and album title | title | 28/34 | bold |
| Home section header | title2 | 22/28 | bold |
| Page section header | title3 | 20/25 | semibold |
| Row title (artist rows, buttons, pills) | headline | 17/22 | semibold |
| Track title on artwork rows | callout | 16/21 | semibold |
| Numbered track title | callout | 16/21 | regular, semibold when playing |
| Body and settings rows | body | 17/22 | regular |
| Subtitles, notices, release kind and year | subheadline | 15/20 | regular |
| Card captions, durations, row subtitles | footnote | 13/18 | regular |
| Track numbers | caption | 12/16 | regular, monospaced digits |

- Durations and numbers use monospaced digits.
- A card caption "Artist · Year" keeps the year whole and truncates the artist. The same holds for
  "EP · 2022" and "Main Artist · 2023".
- One line for titles in rows and cards. Notices and footnotes wrap.

### Larger Text

At the accessibility text sizes (AX1 to AX5), on an iPhone SE too, everything can be read and reached (`Coral/UI/LargeText.swift`):
- What stands beside each other goes under each other: a row's value under its title, a button under its text, Shuffle
  under Play, a sheet's title under its buttons.
- A Settings row with an icon has the icon and the chevron on a line of their own, and the title across the row. Words stay
  whole. "Hidden from recommendations" stops growing at AX3.
- Text wraps. A row has a minimum height, never a fixed one.
- A menu or sheet higher than the screen scrolls. It is never higher than its content, so a tap below it closes it. The
  download sheet's button stays in view, and so do the buttons of New playlist and Add folder above the keyboard.
- With a title in the page bar, back is only its chevron, in a 44pt target.
- These keep a fixed size, because their place does: the account circle's initial (15pt), the A to Z letters (11pt), the mini
  player's text (it stops at xxLarge). Touch and hold shows the circle and the mini player's title large.
- Shoot a changed screen with the largest text: `<name>-largest` in `ShotCases`, with `CORAL_SHOT_SIZE=375x667`.

## Colour

Every colour follows light and dark on its own. Values are hex, or white/ink with an opacity. "Ink" is #111821.

### Fixed tokens

| Token | Dark | Light | Use |
| --- | --- | --- | --- |
| ground | #0F1318 | #E3E9EF | the page behind everything |
| fg | #EEF2F6 | #111821 | primary text and glyphs |
| dim | #B8C1CC | #4F5A67 | secondary text |
| accessoryDim | #C9D0D8 | #4F5A67 | secondary text in the mini player and empty states |
| dot1 / dot2 | #46505C / #3A434E | #9AA6B3 / #AAB4C0 | the dot grid |
| glass | #1E242C at .36 | white at .34 | frosted surfaces, over the system thin material |
| edge | white .10 | white .75 | glass hairline edge |
| sheen | white .14 | white .90 | glass top edge, fading out by 8% of the height |
| track | white .16 | ink .14 | slider and progress tracks |
| sticky | #14191F at .86 | #ECF1F6 at .86 | sticky headers |
| press | white .08 | ink .07 | row highlight while pressed |
| line | white .08 | ink .08 | row hairlines (1pt) |
| onCoral | #10141A | white | glyphs on the accent fill |
| onArt | #F4F6F8 | #F4F6F8 | glyphs over cover art |

- Library list separators (Artists, Albums list, Playlists) are 0.5pt: white .14 on dark, ink .14 on light.
- Error text: #FF8A80 on dark, #A3352E on light. Field errors draw a 1.5pt edge in that colour.
- Destructive: system red for swipe blocks (#B8333D on light). The action sheet's destructive text is #7C403C on light.
- Disabled and greyed: the whole item at .4 opacity. This includes text, art, glyphs and the row's hairline.
- The pressed state of a row is the press token. Cards and pills shrink to .97 when pressed. Round icon buttons
  shrink to .9.

### The cover colours

The cover that lights the screen sets the hue. On Now playing it is the playing track's cover. On an album, artist
or discography page it is that page's cover. On Home and the tabs it is the playing cover.

- Accent (Play, seek fill, active controls): HSL with the cover's hue.
  - Dark: saturation from the cover (its saturation × 1.6, between 35% and 85%; 85% on album, artist and
    discography pages), lightness at least 66%, raised until ink #10141A on it reaches 4.5:1.
  - Light: a flat 35% saturation, lightness at most 36%, lowered until white on it reaches 4.5:1.
- The loaded part of the seek bar: the accent at .50 over the track token, in dark and light.
- Accent text over washes and glass ("See all", the playing title, Cancel): hsl(h 85% 85%) on dark; the
  accent on light.
- Playing title, bars and ··· on artwork lists, light: hsl(h 35% 36%), 2 points darker at a time until it reaches
  4.5:1, floor 24%. Dark: hsl(h 85% 85%) for text, hsl(h 85% 66%) for the bars.
- Active shuffle, repeat and ∞: hsl(h 85% 70%) on dark, the accent on light, on a 44pt glass circle (white .14 on
  dark, ink .091 on light).
- Cover-tinted secondary text (Now playing artist, notices, card captions on album pages): hsl(h 16% 82%) on dark,
  hsl(h 18% 30%) on light.
- The Wash behind Now playing and the album pages: the cover's colour runs down from the art and fades into the
  ground. Stops at 0, 390 and 600pt of an 844pt screen, then the ground at 844. Dark: relative luminance at most
  .075, .055 and .032. Light: at least .52, .58 and .66. Album, artist and discography pages in light use fixed
  80/83/86% lightness. The colour settles over 600 ms on library pages and 400 ms on Now playing.
- With no cover (nothing playing), the hue is 5° (coral).

### Surfaces

- **Glass**: the system thin material, the glass token over it, a 1pt edge, and a 1pt sheen on the top edge.
- **Neutral glass capsule** (`.lg`, used by the grid/list switch and the search pill): dark rgba(28,33,40,.42) with a
  white .12 ring, white .28 top light and .06 bottom light; light white .55 with an ink .08 ring and a white .9 top
  light. Shadow: 0 8 24, black .35 on dark, ink .14 on light. It does not take the Wash's colour.
- **Dark glass everywhere**: white .13 over an rgba(10,12,16,.20) layer, so text passes over a bright Wash.
  Light stays ink .07.
- **Circles over cover art** (the playlist and queue hero circles): rgba(10,12,16,.55) in both modes and every
  state, over the thin material. The Play on device pill uses .82 in both modes.
- **Card shadow** on album covers: 0 8 20, black .3 on dark, ink .18 on light. Covers with no art have none.
- **Top scrim over full-bleed art**: 170pt, rgba(8,10,14) at .66, .46, .18 and 0, so the status bar reads.
- **Bottom scrim**: content fades into the ground behind the mini player and the tab bar.
- **Dot grid** ("Starlight Dynamics"): two offset 20pt lattices of 1pt dots in dot1 and dot2, breathing to 23pt and
  back over 60 s, opacity .85 down to .30. It sits on the ground of every page.
  Reduce Motion: the grid rests still at 20pt and .85. It follows the setting while the app is open.
- **Cover glow** behind the tabs and the Library pages: the playing cover, blurred, upside down, 560pt wide, in the top left, at
  .35 on dark and .22 on light. It crossfades over 1.2 s when the cover changes.

## Components

### Tab bar and mini player
- The native tab bar with three tabs: Home, Library, Playlists. Outline icons, a touch heavier when selected.
  Search is its own glass circle beside the bar (the search tab role).
- Sideways swipe on the content moves between tabs. The tab bar stays native.
- The mini player is the tab bar's bottom accessory. 34pt cover (radius 8), title (subheadline semibold) and
  artist line (caption, accessoryDim), then Pause and Next as 40pt buttons. A 2pt progress line runs along the
  pill's top edge, 24pt in from each end: #FF8A7F on dark, the light accent on light, on a white .2 / ink .2 track.
- Mini player states: playing, paused, loading (a 15.6pt ring with a 2.2pt line in place of Pause, a glow sweeps the
  track, no progress line), can't play ("Can’t play this track · skipping" as the subtitle).
- While another device plays, the mini player is unchanged: title and artist line. The device shows only
  in Now playing. VoiceOver reads "<title>, playing on <device>".
- Tap opens Now playing.

### Album card
- Cover with radius 12 and the card shadow, 8pt to the title (subheadline semibold, one line), then the caption
  (footnote, dim; on album pages the cover-tinted secondary).
- Caption: "Artist · Year". A compilation, or an album with more than 3 main artists, reads "Various Artists" as plain
  text.
- Home rails: 171pt cards, 12pt apart, running to the screen edges, snapping to cards. Album page rails: 168pt
  (132pt small), 18pt apart.
- No cover: a frosted tile (the glass token over the thin material) with a hairline edge, a brighter top edge
  and an outline music note. The same tile without the note is the placeholder while a cover loads.
- Albums page grid: two columns of cards. List view: 72pt rows with artist and year.

### Rows
- **Numbered track row** (album page, Up next): 20pt number column (caption, dim, right-aligned), title (callout),
  optional artist line (footnote, dim) only when it differs from the album's, duration (footnote, dim), then a 44pt ···
  in the secondary colour with its dots on the margin. 46pt, or 56pt with the second line. 1pt hairline under.
  The playing row shows three equaliser bars in place of the number and the title in the accent text colour.
- **Artwork track row** (playlists, Tracks, Favourites, search): 44pt cover (radius 10), title (callout semibold)
  over artist (footnote, dim), optional duration, ···. 60 to 62pt with a hairline. Tracks shows the key over the BPM before
  the ··· while it filters or sorts by them (see Tracks). The playing row darkens its cover
  by .5 and shows three white bars (3pt wide, up to 7/13/10pt), so playing never rests on colour alone.
- **Artist row**: 48 to 52pt round picture, name (headline), "N releases" (footnote) from the server's count.
  64pt rows under letter headers on the Artists page, with an A to Z and # rail on the right. A letter with no artists
  jumps to the next one that has some.
- **Release row** (artist page, Discography): cover 64pt on the artist page and 72pt in Discography, with the card
  shadow, title (17pt), "EP · 2022" (15pt), 8pt above and below the cover, no separator.
- **More like this row**: 64pt, 48pt cover (radius 8), title (17pt), artist (15pt), ···, an inset hairline.
- **Label or genre row**: 64pt, a 48pt mosaic (radius 8), the name (body), "4 albums" (subheadline), a chevron, a hairline.
- **Label release row**: 72pt, a 56pt cover (radius 8), the name (body) over the artist (subheadline), and the catalogue
  number at the right edge (footnote, monospaced digits). At the accessibility sizes the number goes under the artist.
- **Settings row**: 52pt, an optional 30pt icon tile, title, value in dim, chevron. Hairline under every row but the
  last.
- **Device and hidden-track rows**: 64pt with a 40pt tile or cover.
- Played queue rows show at .45.
- Swipe left on a row: a red block. Up next "Remove" is 96pt with the word in 15 semibold. The Queue page and
  Playlists show a 104pt block with a trash glyph over "Remove" or "Delete" in 13 semibold, running to the screen
  edge; the row slides 88pt. A long swipe removes at once. Sessions reuses the block as "Sign out".

### Buttons and pills
- **Play and Shuffle** on album, playlist and artist pages: two equal 44pt pills across the page, 17pt semibold.
  Play is in the accent with onCoral text. Shuffle is glass. On the page the queue was started from, Play shows Pause
  while playing and resumes while paused. The Queue page's Play pill follows the same rule.
- **Queue page**: Play is the accent pill, as wide as its label. Shuffle is a 44pt glass circle beside it with a 17pt medium
  glyph. Clear is a text button at the right end of the title's line: subheadline in the playing title's accent, with
  a 44pt target.
- **Big play button** (Now playing): a 60pt accent circle with a 24pt onCoral glyph and the accent glow centred on it
  (radius 10). Previous and Next are 30pt glyphs in 48pt targets, shuffle and repeat 21pt medium in 44pt targets, all
  in the text colour (lit when on). The row looks level only when the glow is centred and the side glyphs are smaller
  than Previous and Next.
- **Pill button** (Try again, Skip, Recommend again, empty-state actions): 32pt high in a 44pt target, 15pt semibold,
  14pt side padding, glass fill with a light top edge.
- **Glass pill** (See discography, Show more): 40 to 44pt, 15 to 17pt semibold. "Show more" is centred, at least
  132pt wide, white .12 on dark and ink .084 on light; while it loads it shows a 20pt arc spinner and "Loading".
- **Icon button**: a 44pt round target. Over art it sits on the dark .55 circle.
- **Back button**: the previous page's title in the accent with a chevron, or a 44pt circle over art.
- **Page bar** (album, artist, Discography, collection pages): 44pt, ‹ back on the left, ··· or page controls on
  the right. The inline title is centred on the screen. Frosted with a hairline once content is under it.
- **Done** in Settings and while editing a playlist: a text button in the top bar, 17pt semibold in the text colour with a
  44pt target. Over art it sits on the dark .55 backing, like the back button.
- **Chips** (search scopes, Discography filters): 34pt capsules in a 44pt target. The chosen chip is the accent fill
  with onCoral text.
- **Segmented control** on Favourites: accent on glass.
- **Steppers** ("− | +"): a 32pt capsule, white .12 with a top highlight.

### Menus
- Every ··· and sort menu is a system `Menu` with SF Symbols in the text colour.
- **Track menu**, in this order:
  1. Play next (`text.line.first.and.arrowtriangle.forward`), Add to queue
     (`text.line.last.and.arrowtriangle.forward`), Start radio (`dot.radiowaves.left.and.right`), Add to playlist
     (`text.badge.plus`), Download (`arrow.down.to.line`) or Remove download (the slashed glyph), Add to favourites.
  2. Go to album, Go to tracklist (`waveform`, a mix that has one) or Make a tracklist (`sparkles`, another track over 15
     minutes), then Go to artist. These labels are fixed in every track menu. Several artists open an Artists
     submenu with every credited artist (main, then guests, then remixers), each with their role under the name. No Go to album on the track's own album page. Never offer Various Artists.
  3. Track details (`pianokeys`), in its own group. It opens the Track details sheet. Under it Remove from Mixes
     (`minus.circle`) for a track in Mixes, or Add to Mixes (`plus.circle`) for another one over 15 minutes.
  4. Don't recommend this track (`circle.slash`), or Recommend this track again (`sparkles`).
  5. On a playlist page: Remove from playlist, in its own group.
  - Queue and Up next rows have no Start radio.
  - On the playlist page's More like this rows, the ··· sits between the title and the +.
  - Stop download (cancel in progress) keeps `xmark.circle`.
- **Now playing More options**: Add to queue, Start radio, Add to playlist, Download or Remove
  download, then Track details, then Go to album with the album name as the value, then Equalizer with
  "AirPods Pro · Custom" as the value,
  then an Artists group with each artist and their role ("Main"). No Play next. Groups are split by an 8pt gap
  (black .22 on dark, ink .06 on light). It opens under the button over a dimmed blur.
- **Album menu**: Add to queue, Download (Stop download while it downloads, Remove download when it is on the phone),
  then "Go to <artist name>". A compilation has no Go to.
- **Playlist menu**: Edit, Add to queue, Delete playlist.
- **Sort menus** (Artists, Albums, Tracks, Playlists): a 250pt glass menu under the button (as wide as the page at the accessibility sizes), rows of at least 44pt with a check on the
  current one, over the page dimmed by rgba(4,6,9,.25) (a faint ink scrim on light). Albums: Recently added (default),
  Recently modified, Title, Artist, Year, Recently played. Tracks: Title (default), Artist, Recently modified, BPM, Key, and Most alike first (and chosen) while the list starts from a track. Playlists: Recently changed (default), Recently added, Name. "Downloaded only"
  is a checkbox in its own section above the sort options. While it is on, the sort button is a filled accent
  circle.

### Sheets and dialogs
- Sheets float 8pt from the screen edges with the grabber. The sheet card is #1A1F26 on dark and the light ground on
  light.
- **New playlist**: Cancel, "New playlist", Create. The cover (a glass tile with a note when blank), the name field,
  and what it starts with. Field fill white 8% on dark, ink 5.6% on light; placeholder #9AA3AE / #4F5A67.
- **Add to playlist**: the track, New playlist, then every playlist. A playlist that has the track reads "Already in
  it" with a check.
- **Download quality**: the album's name, "8 tracks · 38.6 GB free", Original quality with its format line
  ("FLAC • 24-bit / 44.1kHz", "AAC • 44.1kHz", "FLAC • Mixed") and size, then AAC bitrates. Lossy files show only
  Original quality with their bitrate.
- **Action sheet** (Sign out with downloads, Sign out all other sessions, Remove all downloads, Delete playlist): the page dims (#040609 at .55
  on dark, ink at .25 on light). One card with the message and the destructive action, then a separate Cancel card,
  8pt from the screen edges. Light cards are #FAFBFC at .92 and .95, text #4F5A67, the action #7C403C.
- **Add folder** (admin): Cancel, Add folder, Add; the path field. A refused path shows the error colour edge.
- **Track details**: a large sheet with the grabber on the sheet card colour. "Track details" centred, a close X on
  the right (a 30pt circle in the settings tile fill, a 44pt target, VoiceOver "Close"). Then the 48pt cover (radius
  8), the title (headline) and the artists (subheadline). A settings card: "Key" with both notations, the one of Key
  notation first ("8A · A minor"), and "BPM" ("174"), in monospaced digits. "Unknown" when the track has none. An estimated value
  starts with "≈" and the card's footer reads "≈ Estimated by Coral.". Then "Mood": a card with Aggressive, Relaxed,
  Happy, Valence and Energy (only the ones the track has), each with a 96 × 6pt meter (track token, accent fill) and
  the percent. Valence and energy show their place on the 1 to 9 scale. No mood at all: "Not analysed yet.". Then
  "File": a card with Format ("FLAC · Lossless"), Bitrate, Sample rate, Bit depth, Channels, Size, Audio MD5 (FLAC),
  Filename and Folder (admins). Audio MD5, Filename and Folder go under their label and wrap, with no added hyphens. A
  value Coral doesn't know has no row. Offline, or without an answer, the card ends at Channels. Key, BPM, mood and the
  file show only here: rows, the mini player and Now playing leave them out. Tracks shows key and BPM while it filters or
  sorts by them.
- **Rename this iPhone**: a large title, one field with a clear button, the hint "Your other devices show this
  name in Play on.", and a full-width accent Save. An empty name goes back to the device's own name. A failure reads
  "Couldn’t rename this iPhone. Try again." under the field.

### Notices
- **Glass notice**: a 44pt glass pill centred above the mini player. The track's 32pt round cover, the line,
  a hairline, Undo in the accent. Lines: "Added to queue", "Playing next", "Added to <playlist>" (the name truncates
  past about 220pt), "Hidden from recommendations" (whole), "Recommended again". Without Undo it has no hairline
  (radio errors: "No similar tracks yet", "Can’t start radio. Try again."). It goes after 4 seconds. VoiceOver announces
  it.
- **Banner**: neutral glass, radius 20, 16pt from the sides, bottom edge 180pt up. An SF Symbol, a title and a
  smaller line. The text fills the banner's width. It goes after 3 seconds or on a tap. Offline lines:
  - "You’re offline" / "You can start a radio when you’re back online."
  - "You’re offline" / "You can change recommendations when you’re back online."
  - "<title> isn't downloaded" / "It opens when Coral can reach <server> again." The whole title shows on up to two
    lines. Only the title shortens; " isn't downloaded" stays.
- **Problem card**: an opaque card 180pt up, the device glyph, a title, a line, and an optional accent pill on
  the right. "saturn went offline" / "Continue here from where it stopped." with Play here stays until Play here, a swipe or the
  device coming back. A tap on the card does not close it.
  - The server is gone for more than 2 seconds while another device plays: `icloud.slash` and "Can’t reach your Coral
    server", gone after 4 seconds. When the server is back, the music goes on where it played, with no card.
  - It could not go on, or the server was away for more than 10 minutes: "saturn stopped playing" with Resume playback.
    It stays like "went offline".
- **Page error**: the message in 15pt subheadline, cover-tinted secondary, then Try again 14pt under
  it and 16pt over the rows. No spinner.
- **Load failed with saved content**: the page shows what is on the phone and one notice above the tracks:
  "Couldn’t reach <server>." with Try again under it. The server name is its host ("saturn"). Downloaded rows carry
  the ↓ mark.
- **"Back online"** shows for a few seconds when the server comes back.

### Empty, loading and error states
- **Loading**: a 22pt ring, 2.5pt line, a quarter in dim over the rest at .25. Home adds "Loading your library…".
  Library pages draw the ring in the line colour with the head in the cover-tinted secondary.
- **Empty states**: a centred block, a 44pt glyph, a 22/28 title, and 20pt under it one pill button.
  No subtitle. Examples: "Nothing downloaded yet" with "Show all albums"; "Nothing downloaded matches “halo”" with
  "Show everything". The block sits 120pt under the search scopes, at the same height on Albums, Artists and
  Playlists.
- **Home offline with nothing downloaded**: "Nothing downloaded yet" and a Downloads pill that opens Settings ›
  Downloads.
- **No music on the server**: the empty state on Home and the Library overview (`music.note`), Albums (`square.stack`) and Artists (`person`), at
  the height of "Nothing downloaded yet".
  - Admins: "Add your music" on Home, "No albums yet", "No artists yet", each with "Add a music folder", which opens
    Settings › Music folders.
  - Other users: "No music yet" on Home, the same titles on Albums and Artists, and in the pill's place, 8pt under the
    title, "Ask the server’s admin to add a music folder." (subheadline, dim).
  - It shows only after the server said that no scan is going on, and then that it has no albums. Until then the page
    loads. Offline and a failed load come first.
- **First scan**: with no albums yet, the scan's line from Settings › Music folders stands in the place of "Loading your
  library…" under the ring ("Waiting to scan", "Scanning · 12,400 files found", "Scanning · 3,240 of 8,300"). It is about
  one folder: the one being read, else the one listing. The albums appear by themselves while the scan runs. A folder
  that waits for the GPU answer counts as a scan (admins only: the server tells no one else). Sound analysis does not.
- **Search nothing**: a 44pt magnifier over the title and hint, centred, 156pt under the bar. Hint: "Check the
  spelling, or try an artist, album or track name."
- **More like this empty**: "Similar tracks appear here after Coral analyses this track." Album
  page: "Similar albums appear here after Coral analyses this album."
- **Empty playlist**: outlined notes in white on a dark accent field, hsl(h 40% 30%) to hsl(h 30% 16%), with the
  16pt margin.

## Screens

### Home
- A 44pt bar (Offline pill and download pill on the left when they apply, account avatar on the right), the large
  title "Home", then sections: Recently added (with "See all"), Not played yet, New to you, Favourites.
- Once the large title scrolls under the bar, the bar turns frosted with the title inline and a hairline.
- Pull to search: pulling down grows a glass circle with "Pull to search". Past the threshold it turns into the
  accent circle with "Release to search". Releasing opens Search.
- Offline: each section shows only downloaded items and empty sections drop out. No Downloaded only toggle.
- **Analysis card** (admins): while the first sound analysis runs, a glass card (radius 16, at least 64pt) under the
  large title, 28pt above Recently added. A 22pt ring (analysed of all tracks, the text colour over the track token),
  "Your music is ready to play." (subheadline semibold), then "Coral is finding music that sounds alike · About 2 h 45
  min left" (subheadline, dim, monospaced digits; the time never breaks across lines). Until the server knows the time,
  the count shows ("· 6,200 of 27,000"). A 44pt ✕, VoiceOver "Hide".
  - It appears when analysis runs, at least 100 tracks wait, and fewer tracks are analysed than wait. A few new tracks,
    or a new folder on a big library, don't bring it up.
  - Once it appeared it stays until no track waits, also after a relaunch. It goes after a minute without analysis,
    and comes back when analysis does. ✕ closes it for good on this phone, per server. Not offline.

### Library
- The overview has Home's header. Then four glass tiles (radius 16, at least 124pt, 12pt apart), two across: Albums, Artists,
  Tracks, Mixes. A server without Mixes has no tile for it, and Tracks takes the row. Each has its name (headline), its count (subheadline, dim), and three covers fanned out in
  the bottom right corner (64pt; artists 54pt and round). At the accessibility sizes the tiles stand under each other.
- The counts are what the pages list, also with Downloaded only. Offline, Tracks counts the downloaded tracks.
- **Labels**: a rail of 132pt mosaics with the 20 biggest labels, and "See all 17". Offline, labels with music on the
  phone come first.
- Then 64pt rows with a 44pt cover or glyph tile: Compilations, Genres, Years ("1978 to 2022"), Favourites, Recently
  played, Downloads ("Nothing on this iPhone"). A row with nothing in it drops out, except the last three.
- The tab opens where the user was. After a new start it opens the page under the overview (Albums, Artists, Tracks,
  Mixes, Labels, Genres or Years). A second tap on the tab goes to the overview.
- **Its pages** (Albums, Artists, Mixes, Labels, Genres, Years, Compilations, Downloads, and one label, genre or year) sit on the
  tab's ground with the playing cover's glow: "‹ Library", the large title, which moves into the frosted bar, the content.
- **Mixes**: tracks of 30 minutes or more, and what the user added, longest first. 80pt rows with a 64pt cover, the title on
  two lines, "FD · 1 h 15 min" and the track menu. Swipe left to Remove. Offline, mixes that aren't on the phone are
  greyed. Empty: "Tracks of 30 minutes or more appear here."
  - After Remove, a Glass notice: "Removed from Mixes", "Still in your library." and Undo. When the album has more mixes, "Remove 2
    more from this album" under a hairline. It stays 4 seconds, or 8 with that line. Undo brings all of them back.
  - Only one notice shows at a time: this one and the short Glass notices ("Added to Mixes", "Added to queue") close each other.
- **Labels**: "Find in labels", the most albums first or by name (then with the A to Z rail, from 31 labels on). No match:
  "No label matches “abc”."
- **A label**: "4 albums · 2007 to 2013", Play and Shuffle, then its releases under their years, newest or oldest first,
  as rows or cards ("HDBCD020 · DJ Rashad"). "No year" comes last. Once the title is in the bar, sort leaves it, so the
  name fits.
- **Genres**: the most albums first. **Years**: cards under their decade, three across.
- **A genre, a year, Compilations**: the count, Play and Shuffle, then the albums as a grid or a list, newest first.
  Compilations are the albums of that type only.
- **Year**: the release date's, else the release year. A year after next year is no year.
- **Play and Shuffle** play up to 500 tracks in the page's order, or random ones without long and hidden tracks. A genre
  plays only its own tracks. Offline they use the downloaded tracks. With nothing on the phone they are at .4.
- **Downloads**: the albums on the phone, and a gear that opens Settings › Downloads.
- **A server before 2.4** sends no labels or genres: the rail and the Genres row drop out, and years and Compilations have
  no Play and Shuffle online.

### Artists, Albums, Playlists
- Artists and Albums are Library pages. Trailing controls: Artists has sort; Albums has sort and the grid/list switch (a neutral glass
  capsule with two 44pt glyph buttons); Playlists has sort. Sort is a plain 44pt glyph with no circle.
- **Playlists**: Favourites (a heart tile and "86 tracks · 14 albums · 9 artists"), then "Your playlists" with New playlist and every playlist. A playlist's cover is a
  mosaic of its first four albums. Downloaded playlists show "↓ 15 tracks". Swipe left to Delete; it asks first.
  No Edit mode on the tab.
- **Favourites, Tracks, Recently played, Recently added**: one shell with the page wash, "‹ Back", a 34pt title and
  the content. Tracks has "Find in tracks", a count, and Play / Shuffle.
- **Tracks**: the server sorts and finds, and the page loads 200 rows at a time (the Loading ring under the last row
  while more come). Letter headers: "#" first for numbers and symbols, A to Z, then a second "#" for names in other
  scripts. Sorted by Recently modified it has no headers. An empty library says only "No tracks" in the count's place, with no Play or Shuffle. A search with no
  match says "0 tracks".
  - Shuffle with no text plays up to 500 random tracks, in another order each time. Tracks over 20 minutes and hidden
    tracks stay out. With text it plays exactly the matches, up to 500, long and hidden ones included.
  - A row plays itself, the 500 from it on and up to 100 before it. With the shuffle button on, the row plays first and
    the rest follow in random order. Play starts at the first row, in order. Shuffle and Play turn the shuffle button off.
  - When it fails, a Glass notice with no cover: "Can’t shuffle. Try again." or "Can’t play. Try again."
  - Offline, Shuffle, Play and a row use the downloaded tracks, with the same rules. A row that isn’t on the phone shows
    the "isn’t downloaded" banner.

  - **Filters**, 34pt chips with a ⌄ under Find, in one row that scrolls sideways: "Start from a track", "Key", "BPM". A
    chip with a choice has the accent fill and says it: "8A", "8A and keys that mix", "172 to 176 BPM". The row scrolls to
    it. The count is that of the matches. Nothing left: "0 tracks" and "No tracks match."
  - **Key**: a large sheet with Done. Minor / Major, "Any key", the twelve keys in 44pt rows (the chosen notation, the other
    one dim at the right, an accent check), then the switch "Include keys that mix" at the bottom. Camelot goes from 1 to 12,
    Traditional by note from A. A key closes the sheet.
  - **BPM**: a sheet as high as its content over the number pad: From and To, "Any BPM", Done. The list follows when the
    typing stops.
  - **Start from a track**: a large sheet with Cancel and "Find a track". Empty, it has "Playing now" with the playing track.
    With text, up to 30 matches with key and BPM, or "No tracks found." The chip is the only way in.
  - **The track's card** (glass, radius 16) takes the chips' place, above Find: a 56pt cover, "Mixes with", the title
    (headline), the artist, and ✕ ("Show all tracks"). Under a hairline one 44pt row: "8A · 174 BPM" and at the right
    "5 keys · ±4% ⌄". The row opens **Key and BPM**, a sheet as high as its content: chips that go on and off for the keys
    that mix, in the order of the wheel (one step down, its own, one and two steps up, the relative major or minor) and
    "Any", then ±2%, ±4%, ±6% and "Any" with the range ("167 to 181"). It starts with all five keys and ±4%. A track without
    a key has no key chips, one without a BPM no BPM chips, one without both no row.
  - **Rows** show the key over the BPM before the ··· (footnote, right aligned, the BPM in the secondary colour) while the
    list is filtered or sorted by BPM or Key. "≈" marks an estimate. At the accessibility sizes they are a line under the
    artist. BPM, Key and Most alike have no letter headers.
  - Keys follow Settings › Appearance › Key notation everywhere.
  - The phone can't filter, so the downloaded tracks never stand in for a filtered list, or one sorted by BPM, Key or Most
    alike. A failed load: the chips or the card stay, and under Find is the page error with Try again, with no count, Play or
    rows. Back online: the Loading ring until the list is here. Play, Shuffle or a row that fails says so and plays nothing.
  - Offline, and with a server that can't filter, the chips, the card and the sorts BPM, Key and Most alike are gone.

### Search
- The field (40pt in a 44pt row) with a clear button, Cancel in the accent beside it.
- Empty field: Recent searches, newest first, ten at most, with "Clear recent searches".
- Results: scopes All / Tracks / Albums / Artists as chips, then a hairline and a 32pt Downloaded only toggle.
  All shows a Top result card, then Tracks, Artists and Albums sections with "See all". 60pt rows: 44pt cover (round
  for artists), 16pt title, 13pt subtitle. No line under a section's last row. The matched part of a name is in the
  accent.
- Offline: the Offline pill alone under the scopes. Results with nothing on the phone are greyed.

### Album page
- A 44pt top bar (the page bar): ‹ back and ···, the Offline pill between them while offline. The square cover sits
  under it, so the bar never covers the art. Once the panel reaches the bar, it is frosted with the album title.
- The panel slides up over the art as you scroll. On dark the art darkens as it is covered (brightness .15); on light
  it fades into the ground (.25).
- Title (title, bold) with a ♡ on the right, the album artist (a link in the accent, plain text on a compilation),
  then the details line: majority genre first (it truncates first), release date, track count, length. The date has the
  parts Coral knows, in the phone's language: "14 May 2021", "May 2021" or "2021". The line wraps when it doesn't fit.
- Play / Shuffle and a 44pt download circle on the right. The circle shows progress while it downloads and a check
  when done. With large text the three stack when one row has no room.
- Tracks, with disc headers only when the album has more than one disc. An untagged disc (0) counts as disc 1.
- More like this: similar albums as a rail. Empty: the line above.
- Offline: "14 May 2021 · 3 of 8 tracks downloaded", downloaded rows carry ↓, the rest are greyed and a tap shows the banner.
  The download circle is dimmed. Not downloaded at all: "This album isn't downloaded. It opens when Coral can reach
  saturn again." with Downloads and Try again pills.

- **Tracklist offer**, above the tracks, in the mix page's glass card. It shows for the long tracks the server takes for a mix:
  `sparkles`, "This looks like a mix." / "Coral can detect the tracks if they are in your library.", Make a tracklist and ×.
  Two or more: "2 tracks look like mixes." and Make tracklists. × says "Hidden" with Undo.
  - While Coral looks, the card has the ring and Go to tracklist, and no ×. Several mixes: one card with their number and no button.
  - When the search ends: `waveform`, "Scan complete." / "29 of 34 tracks found, 5 maybe." ("No tracks found."), Go to
    tracklist and ×. It goes with ×, or once the tracklist is opened. On any other page but the mix's a notice says "Scan
    complete." with Go to tracklist.
  - One tracklist made opens its page. For several a notice says "Finding the tracks in 2 mixes".

### Mix page
- As the album page: the cover, the title, ♡, the artist, "Mix · 1 h · 29 of 34 tracks known · 5 maybe" (a Maybe is never
  counted as known), Play and the download circle. No Shuffle. It opens from "Go to tracklist" in a track menu and from the
  player's bar.
- Then the tune rows, each with the track menu when the tune is in the library. A Maybe's menu starts with "This is right".
  With several matches the pill reads "Maybe · 3 matches", and the menu has Choose track (`list.bullet`).
  A tap plays the mix from there.
- **Choose track**: a sheet with "3 matches at 33:15" and the matches, best first (48pt cover, the title over "Artist · Album"). A
  tap picks one: "Saved" with Undo.
- The page's menu starts with Find tracks again (`magnifyingglass`) and Remove tracklist (`trash`, red), then the track menu.
  Removing closes the page and says "Tracklist removed" with Undo.
- **While Coral looks**, a glass card (radius 16) above the rows has the ring, a line (subheadline semibold) and a second one in
  dim: "12 tracks found so far." / "45% of the mix searched.". The ring spins until the percentage is known, then it fills as
  the analysis card's. The card's icons grow with the text; at the accessibility sizes the text goes under them. A search that failed has `exclamationmark.circle` and Try again.
- **Nothing found**: one "ID - ID" row, and "Coral found no tracks from your library." under it.
- **The tracklist isn't on the phone yet**: the ring, the page error or the offline notice of the album page, under Play. When
  the mix itself is on the phone: "The tracklist opens when Coral can reach saturn again."
- "Remove from Mixes" closes the page. The notice with Undo stays.
- Offline, a mix that isn't on the phone keeps its rows, greyed. "Maybe?" says "You’re offline" / "You can change tracklists
  when you’re back online."

### Playlist page
- As the album page, with the mosaic cover and "Playlist · 15 tracks · 1 h 4 min". Rows are artwork rows with a
  40pt cover.
- Edit (from ···): the title becomes a field with a pencil, rows get drag handles (two 14pt lines, 6pt apart, 2pt
  stroke). No red remove circles. Swipe removes.
- A reorder shows at once, and the queue that plays this playlist follows it: the tracks below the playing one come
  next. Added tracks keep their place, and a shuffled queue stays. The queue on another device follows the same way.
  A failed save puts back the playlist and the queue, with the toast "Couldn’t move <title>".
- More like this under the tracks, each row with a + that adds it (a check once added), and a refresh.
- Offline: no +, Edit hidden, "Playlist · 3 of 15 tracks downloaded", greyed rows as on the album page.

### Artist page and Discography
- Artist page: name and ♡, Play / Shuffle, the download circle, the four newest releases, See discography, your most
  played tracks on this phone (rank, 44pt cover, 16pt title over a 13pt album name), then Featured in, Remixer in and
  Appears in.
- Discography: every type by default in sections (Albums, EPs, Singles, Featured in, Remixer in, Appears in).
  Chips only filter: choosing one shows ✕ and the chosen chip. No All chip. A chip shows only for a group with
  releases. No chips with only one group. Grid and list views.
- Subtitles: own releases "EP · 2022"; Featured in and Remixer in "Main Artist · 2023"; Appears in
  "Compilation · 2022".
- Offline: every section with downloaded albums, See all works offline.
- A merged artist is one artist everywhere. An old artist id opens the kept artist. No merge controls on iOS.
- Various Artists is never an artist: no link, no page, no Go to.

### Now playing
- A 44pt top bar: Close (chevron down) on the left, the playing source's title (headline) in the middle, More options
  on the right, as plain glyphs. The open menu draws the bar's buttons in the same place over its scrim.
- The title opens the page the queue was started from: the album, playlist or artist; a radio opens its track's
  album. Favourites, Tracks, a label, a genre, a year and Compilations open their pages. With no such page (search, Recently played) it does nothing.
- Once the cover scrolls up under the bar, the bar gets the top scrim over full-bleed art (fading in over 200 ms), and
  its glyphs, title and the status bar turn light, as on album pages.
- The cover sits 12pt under the bar, 24pt in from each edge: radius 14, a soft shadow (black .4 on dark, .18 on
  light, radius 26, y 14). Paused, it shrinks to 94% over 600 ms. A swipe down anywhere on the cover closes the
  player: the whole player follows the finger; past 120pt or on a quick flick it goes down into the mini player,
  fading out on the way (300 ms), else it springs back.
  Pulling down from the top of the panel does the same. A sideways swipe on the cover changes track: right to left
  plays the next track, left to right the one before (always the track before, never a restart). The covers sit in a
  row a screen width apart, and the row follows the finger: the cover of the track it goes to comes in from that
  side. Past 60pt or on a flick it slides into place (300 ms, the default ease) and plays; else the row springs back.
  With no track that way the row only gives a little. Reduce Motion: no slide, the usual crossfade.
- Everything under the cover keeps the same 24pt margins, on the Wash: title (title bold, one line; too long for it, it scrolls, or with Two lines in Settings › Appearance it
  wraps onto two lines one size smaller (title2 bold), "…" past that. Scrolling: after 2.5 s it
  moves left at 30pt/s until a copy 40pt behind takes its place, then waits again; the right edge fades over 12pt, the left one only while it moves; Reduce
  Motion: "…") and ♡, the artist
  in the cover-tinted secondary (it opens the artist; several credited artists open a list of them with their
  roles), the seek bar with elapsed and "-remaining" times, then shuffle, previous, the big
  play button, next, repeat. Under them a row of two 44pt icons: Queue (`list.bullet`, 19pt medium, secondary) on the
  left, Play on on the right. Up next starts 36pt below.
- Repeat cycles Off, All, One. One shows a 14pt accent "1" badge on the glyph.
- Up next (header with "See all") lists the tracks after the playing one with their queue positions. The played
  tracks and the playing one are on the Queue page. Nothing after the playing track and repeat off: "This is the
  last track." in the secondary colour. With repeat on, Up next is empty. When nothing of the user's follows the
  playing track and More like this plays next (a More like this track plays, or ∞ autoplay is on), Up next and that
  line are left out: More like this comes first.
- While a radio plays: "Playing from <title> radio ›" under the Up next header in the secondary colour, a 44pt
  target. It opens the playing track's album.
- More like this with the ∞ Autoplay switch: a 36pt circle whose edge sits on the 16pt margin, lit when on, dimmed
  while repeat is on. A tapped row plays now and does not join the queue. Next then plays the next More like this
  track; Up next waits until the user picks from it, uses Play next, or More like this runs out. "Show more" adds 10
  more, up to 90.
- Loading: a 2pt ring spins around the play button and a glow sweeps the seek track. "Can’t reach your Coral server.
  Retrying…" shows 24pt under the controls and 28pt over Up next.
- The loaded part of the track is a quieter fill on the seek bar (the accent at .50), over the track and under the glow, the
  played part and the knob: 6pt high with round ends, with a mix's gaps. It runs from where the loaded part begins to
  where it ends and grows over 500 ms (linear; Reduce Motion: no animation). A track on the phone, or loaded whole, has a
  full fill. After a drag ahead it begins where loading started. Another track, or a part that begins somewhere else, shows
  at once. While another device plays there is none. VoiceOver
  does not read it. The compact bar and the mini player do not show it.
- Can't play: "Can’t play this track. The file may be missing or damaged. Skipping to the next one…". It skips on its
  own.
- Scrolled: a frosted compact bar with the cover, title and artist, a flat 44pt pause, and a 3pt progress line under
  it.
- Offline: More like this is hidden.

- **A mix with a tracklist**: the title, artist, cover and ♡ are those of the tune playing now. The bar's title is the mix's
  name, and it opens the mix's page.
  - The seek bar has a 2pt gap where each tune begins. Next, Previous and a swipe on the cover go from tune to tune; after
    the last tune the queue moves on.
  - "Maybe?" stands before the artist when Coral isn't sure: a pill (radius 4, the track token, caption2 semibold). A tap
    says that the tune is right. With several matches it reads "Maybe" and takes no tap.
  - "ID - ID" is a tune nobody knows, in the secondary colour, with the mix's cover and no ♡.
  - A tune played over the one before ("w/", only when the server says so): "Artist · w/ Artist – Title" under the title.
  - "Tracklist" takes the place of More like this. It starts one tune before the playing one, with "Show earlier" above. What
    has played is at .5. Up next is left out when nothing follows the mix.
  - The mini player and the scrolled bar show "Artist · Mix".
- **Tune row** (here and on the mix's page): 64pt, the start time (footnote, monospaced digits; "w/" for a tune over the one
  before), a 44pt cover (radius 8), the title (body) over the artist (subheadline). The playing one has the bars and the accent.
  In one mix every row's time column is as wide as the mix's longest time ("1:05:15"), so the covers, titles and hairlines
  line up. At the accessibility sizes the title goes under the time and the cover.

### Queue
- Opened from "See all" on Up next. The queue's mosaic heads the list and scrolls away. Then a frosted 91pt bar
  (status bar included) with a plain chevron and "Queue" inline. The status bar is light over the mosaic in both modes,
  and follows the theme over the bar.
- Play and Shuffle, with Clear on the title's line (see Buttons and pills). Clear keeps only the playing track.
- Rows reorder with handles and swipe to remove. Then More like this with its ∞ switch: no handles, swipe skips,
  ··· moves a track into the queue. Show more has 16pt below it.

### Play on
- The Play on button sits under the controls on Now playing, on the right: the devices glyph (22pt) in the secondary
  colour. While another Coral device or an AirPlay speaker plays, the device name follows the glyph (footnote
  semibold), both in the accent text colour.
- It opens a system sheet as tall as its list, with a grabber (follows light and dark): "Play on" (headline,
  centred), This iPhone, then the user's other Coral devices that are online (never offline ones), then AirPlay &
  Bluetooth with a chevron, which opens the system route picker.
- The playing device has a tick and, if it has one, a volume slider under it: a 4pt track, ink fill, 20pt white knob.
- A device being switched to shows a spinner for up to 10 seconds.
- Alone: "Open Coral on another device to play there." in 15/20, lined up with the device names, not tappable.
- Failures: "Couldn’t play on <device>" / "The music stayed on this iPhone." (the device that was playing, or "this
  iPhone"). Timeout: "It didn’t respond. Check that Coral is open there." A browser that needs a click: "Click in
  the Coral tab there, then try again." Nothing downloaded there: "Nothing here is downloaded on <device>" /
  "Download it there, then try again." Other whole-request problems: "Couldn’t play this on <device>". A track that
  could not play: "A track couldn’t play on <device>" / "Skipped to the next track." With nothing playing anywhere,
  the title alone. The sheet closes when a transfer fails.

### Equalizer
- Opened from More options, with "Now playing" as the back button. One 10-band curve per output device.
- The graph: ±12 dB grid, bands 32pt apart, a smooth accent curve filled down to the 0 line, a point per band to drag
  in 0.5 dB steps. While dragging, a glass bubble (rgba(30,36,44,.82)) shows the value.
- Cards: ground .22 with a white .08 ring on dark; rgba(227,233,239,.52) with an ink .056 ring on light.
- Automatic preamp: "Lowered by your biggest boost". Manual preamp: a 6pt track with a 24pt thumb, −12 to 0 dB.
- When playback moves to a device with its own curve, a glass pill names it and its preset. Edit in it is a text button
  in the playing title's accent, with a 44pt target.

### Settings
- A sheet with "Settings" as a large title and Done. The first card: you (initial, name, "saturn · Admin"),
  Sessions with a count, Hidden from recommendations with a count (none at 0). Then Server (admins): Music folders,
  Sound analysis. Then App: Appearance ("Match iPhone"), Playback, Equalizer (the current curve), Downloads. Then
  About, then Sign out. You opens the account page: Username, Role, Change password.
- **About**: one card with two 52pt value rows, "App" and "Server", as the account page's Username / Role. No icons,
  no chevrons. The value is "0.2.0 · 4e4eeea · 16 Dec 2026" (the version, the short commit and the commit's date,
  "d MMM yyyy" with an English short month), in the value colour with monospaced digits. A long press copies it.
  - A build without git shows the version alone ("0.2.0"). The app and the server can be at different commits.
  - The Server row while it loads: empty, the row keeps its height. It can't be reached: "Offline". An older server
    with no version answer: "Older version". Any other error: "Unknown".
- Offline, rows that need the server are at .4 and still tappable. A tap shows the offline banner.
- **Sessions**: "This iPhone" (opens Rename this iPhone), then "Other sessions", 64pt rows "iOS app · 2 h ago". Swipe
  to Sign out. "Sign out all other sessions" in the accent at the bottom, with an action sheet.
- **Hidden from recommendations**: an inline title, the lede "These tracks don’t appear in More like this, radio or
  playlist suggestions.", then 64pt rows (40pt cover, title, artists only, Recommend again pill), newest first.
  Empty: "To hide a track, open its menu and choose “Don’t recommend this track”." Failed: "Couldn’t load your hidden
  tracks." and Try again.
- **Music folders**: each folder with "Checked 2 h ago" or its scan and a bar: "Waiting to scan" (queued or held for
  the GPU), "Scanning" then "Scanning · 12,400 files found" (listing), and "Scanning · 840 of 1,350" (reading). A scan
  with no total yet reads "Scanning". The bar is empty until there is a total. Add folder in the accent.
- **Sound analysis**: progress or "Up to date", then "Tracks at once" with a stepper. While tracks are analysed, a
  footnote under the bar: "About 2 h 45 min left" (the length format: "About 39 min left", "About 2 h left"). The
  server sends it from the speed of the last 10 minutes. No line until it knows.
- **Appearance**: Light and Dark as two previews, and Match iPhone. Then Now playing: Scroll (the default) and Two lines
  as two previews like the theme ones (a small Now playing in the theme in use, the long title scrolling or on two
  lines), "For track titles too long for one line."
  Then the seek bar's right-hand time, Remaining (-3:36, the default) or Total (5:08): two small seek-bar previews
  with the same name and choice mark, "The time at the end of the seek bar."
  Then Key notation: Camelot ("8A", the default) or Traditional ("A minor"), two rows with the accent check.
- **Playback**: streaming quality on Wi-Fi and on mobile data, Load ahead (0 to 5), Gapless playback.
- **Downloads**: a storage bar (Other is white .42 / ink .42), New downloads (Ask or a quality), what is downloading,
  what is on the phone, Remove all downloads.

### Downloads and the Live Activity
- Download rows: a 44pt glass circle with a 3pt progress ring 1.5pt in and a 5.5pt stop square, "5 / 8 downloaded •
  4.2 MB/s", time left, and a bar. An artist or playlist row shows its kind ("Artist") as the subtitle.
- While something downloads, Home, Library and Playlists show a glass pill beside the Offline pill with the ring and speed. It
  opens Settings › Downloads. Dark: track white .22, text #C9D0D8. Light: ink .126 and the cover-tinted secondary.
- Live Activity: lock screen card with the cover, title, "Lenzman · 2 more after this", "5 / 8 downloaded
  • 4.2 MB/s", "40 s left", and a bar in the accent. The card tint is rgba(18,20,24,.75).
- Waiting: "Waiting for Wi-Fi" or "Waiting for the server", "5 / 8", a grey .55 bar and the pause ring.
- Stale (the numbers are 2 minutes old: Coral is suspended and the downloads go on without it): "Updated 14:32" in
  the phone's time format, "5 / 8", a grey .55 bar, and the ring grey with its down arrow. The compact percent is dim.
- Dynamic Island: compact shows the ring and the percent; minimal shows the ring. Expanded: the cover row (cover,
  title and artist line centred on the cover, and a 36pt Stop circle with a 44pt target at its end), then the stats
  and the bar. Insets about 25pt at the sides, 18pt above the cover and 24pt
  below the bar. The system's corners win. Tapping the Island opens Downloads.
- Stop cancels the current item and everything after it. The activity ends when the queue is empty.
- A cover with no art: a white .10 tile with `music.note` in #C9D0D8 (48pt on the lock screen, 52pt in the Island,
  radius 10).

### Offline
- When the server can't be reached, an Offline pill (`icloud.slash`) sits at the top left of Home, Library and Playlists. A tap
  opens a glass card under it that says what offline means, with Downloads and Try again, over the dimmed page.
  "Coral can’t reach your server. Music you download plays here when you’re offline."
- Everything stays listed. What has no files on the phone is greyed (.4), says "Not downloaded" to VoiceOver,
  and a tap shows the banner. Playlists are greyed only when none of their tracks is on the phone.
- "Downloaded only": each of Artists, Albums, Playlists and Search has an online setting (default off)
  and an offline one (default on). The toggle changes the one in effect. Turning it off offline shows everything
  greyed.
- Offline before the library ever loaded: a centred block 32pt from each side, a third of the way down, body in
  accessoryDim, Try again.

### Sign in
- The Coral mark, one glass group of 52pt rows (server address, username, password with show/hide), one accent
  button. Copy in 15/20.
- With the keyboard up the mark shrinks into a header. Signing in: an 18pt ring inside the button.
- The disabled Sign in text is at 58% opacity.
- When the server lets the phone in without a password, a second glass group takes the place of username and password,
  12pt under the server: `lock.open`, "Sign in available" (headline) and "No password needed on this network."
  (subheadline). Sign in is ready.
  - Under Sign in, a text button (subheadline, accent text, 44pt target) reads "Use a username and password". With the
    fields showing it reads "Sign in without a password".
  - A new address brings the fields back until that server has answered. Fields the user has typed in stay.
  - The app never signs in by itself.
- At the accessibility text sizes the mark is always the small header, and the screen scrolls when it has to.
- An error outlines its field and shows one line under the group:
  - "Username or password is incorrect"
  - "Enter your username and password"
  - "Enter a valid server address"
  - "This server isn’t set up yet. Finish setting it up in a browser."
  - "Couldn’t sign in. Check the server log."
- The page has a warm glow from the top over the ground, with the dot grid.

### Lock screen, Control Center and CarPlay
- In a mix with a tracklist they show the tune playing now: its title, artist and cover, with the mix's name as the album. For
  "ID - ID" they show the mix. Next and Previous go from tune to tune.
- The system Now Playing controls show the cover, title and artist. A cover with no art uses a #2A3039 to #1A1F26
  gradient with music notes at 36% of the width in #9AA3AE.
- Headphones out pauses. No message.
- While another device plays, they show its track and control it. The artist line ends with the device:
  "GZA · Studio Mac".
- CarPlay is on hold.

## Motion

- Default ease: cubic-bezier(.22, 1, .36, 1) over 500 ms.
- Presses: icon buttons shrink to .9 (spring .25 s), cards to .97 (spring .3 s).
- **Track change**, from the tap: the cover crossfades over the old one (ease-out). The title and artist fade
  out over 120 ms (ease-in), then the new ones fade in over 180 ms (ease-out). Row states fade the same way. The accent
  (Pause, seek fill and knob, playing rows) and the Wash settle over 400 ms (ease-in-out). The seek bar goes back to 0
  over 200 ms. Reduce Motion: a 200 ms crossfade.
- **More like this tap**: on the scrolled player a copy of the tapped cover flies to the compact bar over
  450 ms, cubic-bezier(.32,.72,0,1), with a 0 8 24 black .35 shadow. The old cover stays until it lands. The title and
  artist go up 6pt and out (150 ms), the new ones come up from 6pt (220 ms, starting at 120 ms). The bars and the
  accent title fade in over 200 ms once it lands. The accent and Wash settle over 600 ms, cubic-bezier(.2,.8,.2,1).
- Equaliser bars: three 3pt bars bouncing out of phase over 1.1 s. Paused, they rest low (.35 of the height).
- The cover glow behind Home crossfades over 1.2 s.
- The dot grid breathes over 60 s. With Reduce Motion on, it stays still at rest.
- Spinners turn once a second.

## Accessibility

- Text keeps 4.5:1 on what it sits on, measured on rendered pixels over the brightest and darkest covers. Glyphs and
  large text keep 3:1.
- The colour rules above exist for this. When a new surface sits over art or the Wash, check it on a white cover and
  on a black cover in both modes.

## Approved but not built

These screens were approved, but the app has no code for them and no rules survive beyond their names. Design them in
code on their task before building them:
- ABX listening test in Playback (intro, passage, trial, round, result; dark and light).
- Last.fm in Settings (not connected, connected).
- Users and Add user in Settings (admins).
- CarPlay playlists and now playing (on hold).
