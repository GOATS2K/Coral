# 513: The download sheet and the account circle at the largest text sizes

Write as little code as possible to solve the problem.

## In the app now

I ran main and #511's branch on the simulator with the largest text (accessibility XXXL), on the coral test server.

- **Smallest iPhone**: the app needs iOS 26.1, so that is the iPhone SE (375 × 667). The task's simulator is an
  iPhone 18 Pro and can't change model. In a throwaway checkout I made the app's window 375 wide, with the SE's height
  under the status bar. This is close to an SE. It is not a real one.
- **Account circle**, on main and on the branch, on every page with the shared header: two orange slivers. The
  initial grows to about 50pt inside a fixed 32pt circle, and its dark letter covers the circle.
- **Download sheet**, on the branch (it does not change this file): on the small screen the Download button starts
  7pt below the screen's edge. Pulling the sheet up does nothing. The title is cut off at the top, and "Original quality"
  and its size are cut ("Origi…", "184…").

I then opened the pages and sheets one by one. "Fix" is in this task. "Later" is named under "Next tasks".

| Where | What is wrong | |
| --- | --- | --- |
| Hidden from recommendations | The page is wider than the screen. The track's name is off the left edge, the text is cut on both sides | Fix |
| Queue | Play and Shuffle are tall columns with one letter on each line. Clear is "C…" | Fix |
| Now playing, More options | The menu ends at the screen's edge and does not scroll. Labels are cut ("Add to q…", "Downlo…") | Fix |
| Play on | Rows have a fixed height and names are cut. The sheet does not scroll, so with more devices AirPlay would end up off the screen (from the code; I had one device) | Fix |
| Sort menus on Albums, Artists, Playlists, Labels and Tracks | 250pt wide with fixed 44pt rows: "Downloaded only" and "Recently added" are cut (from the review) | Fix |
| Search | The four scopes are "…", "…", "A…", "…" | Fix |
| Settings, your account | The name is cut by the card's top edge and touches the row below | Fix |
| Settings rows | The icon tile and the arrow leave too little room for the title, so words break ("Ap-pear-ance", "Downl-oads") | Fix |
| Playback "Load ahead", Sound analysis "Tracks at once" | Words break into pieces ("Loa-d ahe-ad") | Fix |
| Downloads settings | "New downloads" and a downloaded album's title: the first line is centred | Fix |
| Add to playlist, New playlist, Add folder, Add music, Track details | The sheet has no title: the room for it is 0 | Fix |
| Track details, Mood | Words break ("Re-laxe-d"), "%" is on its own line | Fix |
| Offline card, and an album, artist or playlist that isn't on the phone, opened offline | Both buttons are cut or broken ("Dow…", "Try a…") | Fix |
| "… went offline" card and Play on's other banners | About two letters a line, the device's name is cut, Play here is higher than its capsule (from QA) | Fix |
| New playlist from a track, Add folder, with the keyboard open | The new title pushes Cancel and Create out of the sheet on an SE (from QA) | Fix |
| Mini player | Title and artist are cut at the top and bottom | Fix |
| Up next | Track numbers are cut, and from 10 they break into two lines | Fix |
| Artists, A to Z | The letters lie on top of each other | Fix |
| Artist, playlist, Favourites and Tracks | Play and Shuffle are "Pl…" and "…" | Fix |
| Playlist, frosted bar | + sits above ···, and ··· is half under the bar | Fix |
| Pages with a frosted bar | Back and title are both cut ("H… Sub…") | Fix |
| Track rows on albums, playlists and Up next | 3 or 4 letters of the title are left beside the time | Later |
| Home and Library rails, section headers, Library and Playlists rows | Card titles are cut, words break ("Re-cently", "Favourite-s") | Later |
| Discography, Labels, Genres, Albums and Artists lists | Long names are cut on one line | Later |
| Settings pages' large titles | iOS cuts "Change password", "Sound analysis" and "Music folders" | Later |
| Notices ("Added to queue") | The text is cut beside Undo ("Adde…") | Later |
| Playlist, editing | Done covers the title in the bar | Later |
| Equalizer | A swipe on the graph moves a band, and the graph fills most of an SE | Later |

Fine as they are: Sign in, Account, Change password's fields, Sessions, Music folders, Appearance, the system menus and
the empty states. Now playing's buttons are below the first screen on an SE, and the page scrolls to them.

The build also opened Rename device, the streaming quality, Downloads with an album, editing a playlist, a notice and the "Sign out"
question, and added what it found to this table. The first scan was not opened at this size.

## Goal

With the largest text on an iPhone SE, everyone can download, and every button and every setting can be read and reached.
At the default size nothing changes.

## From #511

The plan reads as if #511 is merged. From it come the Library tab, `LibraryShell` with its `PageBar`, `ArtistsLibraryPage` (where the
A to Z letters move), `GroupPages` (it already stacks Play and Shuffle) and its shot cases. Nothing of it was
missing on GitHub. No code is copied. The build starts after its merge, and checks this table again on the merged main.

## What changes

### 1. Sheets as high as their content (`FittedSheet`, in the new `LargeText.swift`)

- One modifier for the download sheet and Play on. The content is in a `ScrollView`, and its measured height is the sheet's
  `.height` detent. iOS limits that to the screen. It scrolls only when the content is higher.
- An optional bottom part stays outside the scrolling content. Download goes there, so it is always on the screen.
- The first height is the one of today (306, 352 and 340), so the sheet does not jump when it opens. At the default size it looks as today.
- **Download sheet**: at the accessibility sizes the title wraps, and the size goes under the format.
- **Play on**: rows get a minimum height of 46pt, and names wrap.

### 2. The account circle

The initial gets a fixed 15pt size, as `Avatar` in Settings has a fixed one. The circle is 32pt in a 44pt target at every
size. Touch and hold shows it large (`accessibilityShowsLargeContentViewer`), as Apple does for bars that don't grow.

### 3. The small fixes

All follow what the app does already: at the accessibility sizes, things beside each other go under each other.

- **Stacked**: a hidden track and its button; the Queue's three pills; the buttons of the offline card and of a page that isn't downloaded; "Load ahead" and "Tracks at
  once" (one shared row); a mood's name over its bar and percent; key and BPM.
- **Play and Shuffle**: `PlayShuffle` stacks by itself at these sizes. Callers no longer need `stacked`, except the album page, which
  picks by the room it has.
- **More options**: the menu scrolls, labels wrap, and the detail goes under the label. The scroll view is only as high as the
  menu (`FittedScroll`), so a tap on the dimmed page below it still closes it.
- **Sort menus** (`SortMenu`): rows get a minimum height of 44pt, and the text wraps. At the accessibility sizes the menu is as wide as the
  page, the download glyph beside "Downloaded only" is left out to give the words room ("Downloaded" is 2pt too wide for an SE, so it breaks with a
  hyphen there), and the menu scrolls when it needs more room.
- **Search**: the scopes keep their full words in a row that scrolls sideways.
- **Sheet titles**: `SheetTitle` moves to its own line under the buttons. The five sheets share one `SheetBar`, which replaces
  their five copies of it.
- **Went offline card** (`RemoteBannerView`): glyph, text and Play here go under each other, the button gets a minimum height, and the card
  scrolls when it is higher than its room. At the other sizes it has no scroll view, which would take the pull down that closes it.
- **New playlist and Add folder**: the buttons and the title stay in place, and what is under them scrolls.
- **Settings rows** (`SettingsLink`): at the accessibility sizes the icon and the arrow stand on a line of their own. The title goes
  under them, across the whole row, then the value. The icon tile stops growing at 44pt, and the hairline starts at 16pt.
  - Measured at the largest body size (53pt): "Appearance" is 273pt wide and "Downloads" 253pt. On an SE the row has 313pt inside its margins.
    A smaller tile beside the title leaves about 210pt. With no tile, the arrow still leaves about 270pt, so both have to move.
  - "recommendations" is 406pt, wider than the screen. The title "Hidden from recommendations" stops growing at accessibility 3
    (40pt, about 306pt), so its words stay whole too.
- **Settings, the rest**: the account card gets a minimum height of 76pt. "New downloads" is aligned left.
- **Page bar**: with a title in the bar, back is only its chevron. VoiceOver still says "Back to Home". The trailing buttons
  sit in one row. I check if + and ··· are also stacked at the default size on main.
- **Up next**: the number's width grows with the text, as on the album page.
- **Fixed size**: the A to Z letters are 11pt, as in iOS's own index. The mini player's text stops growing at the size its
  bar has room for, because iOS gives that bar one height. It gets the large view on touch and hold.

### Copy

No line changes.

## Files (in `src/clients/Coral.iOS`)

- New: `Coral/UI/LargeText.swift` (the sheet, the scroll view and the stacks), `Coral/UI/LargeTextDesign.swift` (fake data for the shot cases)
- `Coral/UI`: `DownloadsView`, `HubView`, `SearchView`, `QueueView`, `MiniPlayer`, `LibraryTabs`, `OfflineViews`, `TrackDetails`
- `Coral/UI/NowPlaying`: `PlayOnSheet`, `MoreOptionsMenu`, `UpNextRows`
- `Coral/UI/Library`: `PageParts`, `AlbumView`; `Coral/UI/LibraryTab/GroupPages`
- `Coral/UI/Playlists`: `PlaylistSheetParts`, `NewPlaylistSheet`, `AddToPlaylistSheet`, `AddMusicSheet`
- `Coral/UI/Settings`: `SettingsSheet`, `SettingsParts`, `HiddenTracksPage`, `PlaybackPage`, `SoundAnalysisPage`, `AddFolderSheet`
- `CoralTests/Shots`, `CoralUITests/LargeTextUITests.swift` and `CoralUITests/MoreOptionsUITests.swift` (new)
- `docs/design/ios/README.md`: a "Larger Text" part with these rules (stack, wrap, scroll; what keeps a fixed size)

## Tests

- **Shot cases**: one for each fixed place at the largest text, in light and dark. `ViewShots` gets `CORAL_SHOT_SIZE=375x667`, which
  shoots in a window of that size. The download sheet has three: one track, a lossless album with AAC, and an artist.
  The Settings case shows every row with an icon at SE size. It passes only when each word is whole, "Appearance", "Downloads"
  and "recommendations" too.
- **The same at the default size**: the existing cases before and after, compared pixel by pixel. New cases for the download sheet, Play on,
  More options, Queue and the header, shot on main too.
- **UI**, new `LargeTextUITests` with the largest text: the download sheet's button can be tapped and the download starts; More
  options scrolls to its last rows and closes with a tap beside it, and at the default size with a tap below it; the title of Add to playlist is there. It is a new class, so the shared test code
  does not change.
- **UI classes of the code that uses it**: `DownloadsUITests`, `BackgroundDownloadsUITests`, `PlayOnUITests`,
  `QueueUITests`, `UpNextUITests`, `PlaylistsUITests`, `SettingsUITests`, `TracksUITests`, `LibraryTabUITests`, `OfflineUITests`,
  `SignOutUITests`. CI runs the smoke tests, so the whole suite is not needed.
- **By hand on the test server**: the walk above again, at the largest text and one step above the default, at SE size and on
  the 18 Pro. I read the VoiceOver labels in the accessibility tree.
- `scripts/lint.sh`. Before and after pictures in the pull request.

A real iPhone SE, and Display Zoom (320pt wide), need a person with the phone.

## Next tasks

1. **iPhone: track rows at large text.** The title gets the whole width, and the time goes under it. It touches every
   track row, and needs a design first.
2. **iPhone: rails, headers and list rows at large text.** Wider cards, "See all" under the header, names on two lines. The notices
   and the title while a playlist is edited go with it.
3. **iPhone: long Settings titles and the Equalizer at large text.** Titles that iOS cuts, and room to scroll beside the graph.

## Open questions

None. I assume that the largest text is judged at the SE's normal size, without Display Zoom.

## Size

About 240 lines of app code (built: about 300 added and 165 removed), without tests, previews and docs. About 45 are the two named bugs.
