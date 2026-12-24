# 499: The album page in the iPhone app shows the full release date

## In the app now

I built the app from this branch, signed in to the coral service (31 albums) on the task's simulator (402pt wide,
phone set to Japanese) and opened Aquemini from search at three text sizes.

- The details line reads "1998 · 16 tracks · 1 h 14 min" after the genre. It has the year only.
- At the default size the part after the genre is 175pt wide. At the largest normal size (XXXL) it is 244pt.
- At the largest accessibility size it is 545pt and can't wrap. The header is wider than the screen: Shuffle, the
  track times and ··· are cut off. A longer date makes this worse.
- The service sends `releaseDate` for every album, but each one is a year. The music files have only years too, so
  testing a full date needs a copy with new tags.
- The app's generated API client has no `releaseDate` yet. The committed `openapi.json` has it.

I also ran a throwaway test of iOS's date formats with the phone set to Japanese. `Locale.current` was `en_JP`,
because Coral has only English text, so a date came out as "Sep 14, 2021". With the phone's own language (`ja`) it was
"2021年9月14日".

## Goal

- Album page: "14 May 2021" when the day is known, "May 2021" with a month, "2021" with a year. In the phone's
  language and order.
- Grids, lists, search and the artist pages keep the year.
- Sorting by release date uses the full date, with the web app's rule (`lib/releaseOrder.ts`).
- Never a day that isn't in the file. Never a date moved by a time zone.

## What changes

### API client

Run `scripts/generate-client.sh`. `Album` and `AlbumDetail` get `releaseDate: String?`. No server change.
`AlbumDetail.album` (`Models.swift`) and `OfflineLibrary.detail` copy it.

Data saved on the phone before the update has no `releaseDate`. The field is optional, so it still loads. The library
gets its dates on the next refresh, and an album's saved details when its page loads. Until then the page uses the
library's date when the saved details have none, so offline works too.

### The date: `Coral/App/ReleaseDate.swift` (new)

A small plain type, with no SwiftUI:

- **Parse:** exactly "2021", "2021-05" or "2021-05-14" into numbers. A date that can't exist, or any other text,
  gives the year from `releaseYear`. It never fills in a missing month or day.
- **Text:** iOS's own format (`Date.FormatStyle`) with only the known parts: day, short month, year. The calendar is
  Gregorian, and GMT is used both to make and to write the date, so no time zone can move it.
- **Language:** the first of `Locale.preferredLanguages` with the region of `Locale.current`. A Japanese phone gives
  `ja_JP`, a British one `en_GB`.
- **Spoken:** the same with the full month name, for VoiceOver.
- A year alone is written as today, `String(year)`.
- In Arabic and other right-to-left languages the date is isolated (Unicode marks), so the rest of the line keeps its
  order.

### Album page: `AlbumView.swift`

`meta` uses the date text in place of the year, online and offline ("14 May 2021 · 3 of 8 tracks downloaded").

Small iPhone and large text:

- The details line stays on one line while it fits, and the genre truncates first, as today. When the rest doesn't
  fit, the line wraps (`ViewThatFits`).
- When Play, Shuffle and the download circle don't fit side by side, they stack. Without this the header stays wider
  than the screen at the accessibility sizes, and the date is still cut off.

The top bar is also too wide at the largest size. Every page shares it, so it is left for its own task.

### Sorting

One compare in `ReleaseDate.swift`: by year, then the more exact date first, then by date. In both directions
the full dates come first in their year, as on the web. `releaseDate`'s year counts when `releaseYear` is 0.

| Where | After the date |
|---|---|
| Albums tab, Year (`AlbumOrder`) | name |
| Albums tab, Artist: one artist's albums (`AlbumOrder`) | as now |
| Artist page and Discography, newest (`ReleaseGroup`) | type, then name, as now |
| Discography, oldest first (`DiscographyView`) | type, then name |
| Artists' albums in the library (`Catalog`) | as now |

Oldest first is now the newest list reversed. That would put full dates last in a year, so it becomes its own sort.
Sort keys are made once per list, off `body` where the list is built today.

### Copy

| Where | Before | After |
|---|---|---|
| Details line, day known | 2021 | 14 May 2021 |
| Details line, month known | 2021 | May 2021 |
| Details line, year known | 2021 | 2021 |
| VoiceOver, day known | 2021 | 14 September 2021 |

These are the British forms. Other languages use iOS's own text. No other copy changes.

### Files

- `Coral/API/Generated/*` (by the script), `Coral/API/Models.swift`
- `Coral/App/ReleaseDate.swift` (new), `AlbumOrder.swift`, `ReleaseGroup.swift`, `Catalog.swift`, `OfflineLibrary.swift`
- `Coral/UI/Library/AlbumView.swift`, `DiscographyView.swift`
- `CoralTests/ReleaseDateTests.swift` (new), `AlbumOrderTests.swift`, `OfflineFirstTests.swift`,
  `LibraryStoreTests.swift`, `Shots/ShotCases.swift`
- `docs/design/ios/README.md`: the details line shows the full date, and wraps when it doesn't fit

## How I will test it

- **Unit tests, dates:** the three forms in British, American, German, Japanese and Arabic. Impossible and broken
  dates give the year. 1 January and 31 December stay the same day with the default time zone at UTC−11 and UTC+14.
  A phone with a Buddhist calendar still shows 2021.
- **Unit tests, sorting:** the web's rule in both directions, equal dates, and year 0 with a `releaseDate`.
- **Unit tests, saved data:** an album saved without `releaseDate` loads, and a refresh stores the new date.
- **Real app:** `.kiruna/scratch-api.sh` on a copy of a few albums in the work folder, tagged with a day, a month and a
  year. I check the album page, the Albums tab in Year order and Discography in both orders, then offline.
- **Screenshots:** before and after on the simulator, in light and dark. Then the header in a 375pt wide frame (the
  small iPhone), at the default, XXXL and largest accessibility sizes, with a long genre and with a Portuguese date
  (the longest I measured: 248pt for the whole line at the default size).
- The UI test classes for the library and offline, the smoke tests, and `scripts/lint.sh`.

## Open questions

None block the work. I assumed:

1. **Short month names** ("14 Sep 2021"). They leave room for the genre on a small iPhone. VoiceOver reads the full name.
2. **The date is in the phone's language** while the rest of Coral is in English: "2021年5月14日 · 12 tracks".
3. **Stacked buttons at very large text** are part of this task, because the date can't fit without them.
