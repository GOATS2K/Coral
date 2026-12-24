# 498: The album page shows the full release date when Coral knows it

## In the app now

I ran this branch's API on a copy of the test library and opened "Cradle 2 The Grave" in both apps. Its files say
18 February 2003, and the API sends `releaseDate: "2003-02-18"`.

- Web, at 1280, 800, 390 and 320 px: "Rap · 2003 · 19 tracks · 1 h 13 min". The year only.
- Desktop (the real view, drawn headless), at 1440, 1024 and 768 px: the same line.
- Of the 34 albums, 2 have a full date, 29 a year, 3 nothing. None has only a month.

I measured the line with a longer genre against the room it has:

| Line | Web | Desktop |
|---|---|---|
| Drum and Bass · 14 Sept 2021 · 19 tracks · 1 h 13 min | 323 px | 337 px |
| Drum and Bass · 14 September 2021 · … | 363 px | 376 px |
| Drum and Bass · 14 de septiembre de 2021 · … | 403 px | 416 px |
| **Room in the narrowest window** | 288 px (320 phone), 358 px (390 phone), 332 px (768) | 424 px (768, the smallest window) |

The full month name doesn't fit on the web. So both apps show short month names, as on the iPhone (#499), and give the
full name to screen readers.

## Goal

- Album page: "14 May 2021" when the day is known, "May 2021" with a month, "2021" with a year. In the language and
  order of the user's system.
- Never a day or month that isn't in the file. Never a date moved by a time zone.
- Grids, lists, search and the artist page keep the year.

No server or API change: `releaseDate` is in the API, `schema.d.ts` and `Models.g.cs` already.

## What changes

The rules are the iPhone's (`ReleaseDate.swift`), in both apps:

- Read exactly "2021", "2021-05" or "2021-05-14". Any other text, or a date that can't exist, gives `releaseYear`.
- `releaseYear` 0 with a year in `releaseDate` shows that year. Today such an album shows none. Its card still shows
  none.
- Only the known parts are written. The calendar is always Gregorian, so the year is the file's.
- A year alone is plain digits, as today.
- A right-to-left date is isolated, so the rest of the line keeps its order.

### Web

- `src/lib/releaseDate.ts` (new, no DOM): parses the text and writes it with `Intl.DateTimeFormat(undefined, …)`, with
  `calendar: 'gregory'` and only the known parts. The date is made and written in UTC. It returns the short and the
  full text.
- `src/pages/Album.tsx`: the details line uses it. When the two texts differ, the short one is `aria-hidden` and the
  full one is visually hidden text beside it that can't be selected.
- When the line doesn't fit (a long genre on a small phone), it wraps between parts. Dates, "19 tracks" and
  "1 h 13 min" stay whole, and a line never starts with "·".
- `src/index.css`: one class for the visually hidden text.

The web app can only read the browser's language. A browser set to American English shows "May 14, 2021" everywhere.

### Desktop

- `Api/ReleaseDate.cs` (new): parses to a small record of year, month and day, and writes it with
  `CultureInfo.CurrentCulture`. .NET has no "day, short month, year" format, so it takes the system's long date
  format, removes the weekday and the era, and shortens the month. A month alone uses the system's month and year
  format. I tried this on all 907 .NET cultures. The ones where the weekday sits in the middle (Bashkir) get
  "d MMM yyyy" with their own month names. A system with no language set gets British English.
- `ViewModels/Pages.cs`: `DetailsLine` and the offline line use it ("14 May 2021 · 3 of 8 tracks downloaded"). A second
  property has the text with the full month name.
- `Views/Controls/SpokenText.cs` (new): a `TextBlock` with its own screen reader name. A plain `TextBlock` ignores
  `AutomationProperties.Name` (I checked), so it needs its own automation peer, as `BarEdge` has.
- `Views/AlbumView.axaml`: the details line uses it. It stays on one line. When the line doesn't fit, the
  genre gets shorter and ends in "…". The date, the track count and the length stay whole. Screen readers get the
  whole line as one text.
- No change to `Packaging/Info.plist` (the user's choice). Coral has only English text, so on a Mac set to another
  language the date is in English, like the rest of the app.

### Copy

| Where | Before | After |
|---|---|---|
| Details line, day known | 2021 | 14 May 2021 |
| Details line, month known | 2021 | May 2021 |
| Details line, year known | 2021 | 2021 |
| Desktop offline, day known | 2021 · 3 of 8 tracks downloaded | 14 May 2021 · 3 of 8 tracks downloaded |
| Screen reader, day known | 2021 | 14 September 2021 |

These are the British forms. Other languages use the system's own text ("Sep 14, 2021", "14. Sept. 2021",
"2021年9月14日"). Small differences come from the system's data: British English on the web and in the desktop app
writes "Sept" where the iPhone writes "Sep", and Spanish is "14 sept 2021" on the web and "14 de sept de 2021" in the
desktop app.

### Docs

`docs/design/web/README.md`: the album page's details line, and the offline line.

## How I will test it

- **Unit tests, web** (`tests/clients/Coral.Web.Tests/releaseDate.test.ts`) **and desktop**
  (`tests/clients/Coral.Desktop.Tests/ReleaseDateTests.cs`): the three forms in British, American, German, Spanish,
  Japanese, Arabic, Persian and Thai. Broken and impossible dates give the year. Full month names. 1 January and
  31 December stay the same day at UTC−11 and UTC+14 (web: a child process per `TZ`; desktop's date has no time zone).
- **Every .NET culture:** the desktop text has the day and the year, and no weekday.
- **Desktop view tests:** the line and its screen reader name, online and offline. A long genre in the smallest window
  gets shorter and the rest stays whole. `HelperTests`, `DownloadTests` and
  `OfflineViewTests` keep passing with a year.
- **Web browser test** (`e2e/album-date.spec.ts`, phone and desktop size): day, month and year in en-GB and de-DE with
  the browser at UTC−11, the text in the accessibility tree, and the artist page's cards that keep the year. At 320 px
  a long genre wraps between parts with no sideways scroll.
- **Real app:** the branch's API on the copy of the test library, with a month set on one album in the copy. Both apps
  at the sizes above, and the web also in Firefox.
- **Screenshots of both apps** for the pull request: before and after, 390 and 1280 px on the web, 768 and 1440 px on
  desktop, in light and dark.
- ESLint, Coral.Web's unit tests and the whole Coral.Desktop.Tests project.

## Answered by the user

- "Sept" in British English is fine: it is the system's own short name.
- No Mac key. On a Mac set to another language the date is in English. The pull request says so.
- Desktop: a long genre shortens first.
- The pull request says that an album whose year is only in `releaseDate` shows it on its page and not on its card.
