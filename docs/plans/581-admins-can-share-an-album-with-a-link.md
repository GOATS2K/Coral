# Admins can share an album with a link

## In the app now

I ran the design branch (`origin/design/share-album`) on the test library, signed in as an admin, and main's API on
copies of three albums.

- Share album, the dialog, Copy link, the shared page, the player, Settings › Shared links, Turn off and Undo all work
  in the browser that made the link. The link is `/share/<album id>`.
- A browser with no account gets "Sign in" at that link.
- The shared page calls the signed-in API: the session, the album, the playlists and the recommendations. It also adds
  a play to the admin's history.
- Opening a shared page turns off Autoplay in that browser for good (`coral.autoplay` in localStorage).
- `/api/stream/hls/<job>/…` and `/api/artwork/<id>` answer without sign-in. `/api/stream/tracks/<id>` answers 401.
- **A bug on main: a replaced file plays its old audio.** I put a 30 s file in the place of a 235 s one and scanned.
  The track kept its id and showed 30 s, and the stream was the same job with 235 s of the old audio. This lasts until
  the server restarts.
- New tags are fine: after I renamed an album in all its files, the album had a new id, and the old id opened it.

## Goal

An admin shares an album with a link, and sees and turns off all links in Settings. Anyone with the link plays the
album with no account. The link gives nothing else.

## How it works

### The link

- `/share/<token>`: 128 random bits made by the server (22 characters). The album's id is not in it.
- A new table `SharedLinks`: id, token (unique), album id, downloads, days, end, made at, turned off at, and the ids of the
  tracks the album has had since it was shared.
- The token is stored as it is. A hash would be safer in a stolen database, and then an admin could not copy the link
  again. That database has the music library in it already.
- The album id has no foreign key, and a link opens only the album with that id. Visitors' calls never follow
  `AlbumRedirects`.
- A link belongs to the server. It stays when the admin who made it is removed.
- An album has one working link. Copy link after a link ended or was turned off makes a new token.
- Turn off sets "turned off at". Undo clears it, so the same link works again. After a new link was made, Undo of the
  old one answers 404.

### After new tags

New tags can give an album a new id, or move its tracks into an album that exists already. So a link moves only when
the new album holds nothing else. One step (`SharedLinkService.FollowAlbums`) decides it at the end of a scan, a
regroup or a tag save, after the emptied albums are handled and remembered ones are back. For each link:

| The shared album | The link |
| --- | --- |
| Still has tracks | Stays. Its track ids are saved again, with new tracks added to the list |
| Is empty, and the album most of its tracks are on now has only tracks from the link's list | Moves to that album |
| Is empty, and that album has any other track, or is an Unknown Album | Ends for good |
| Is empty, and none of its tracks are in the library | Waits for them, and answers "ended" |

- A shared single that is retagged into a bigger album ends its link. That album was never shared.
- A rename works also when a scan sees half the files first: the link knows all the tracks.
- A rename together with a new track in one scan ends the link too. The admin copies a new one.
- Tracks that are added to the shared album itself are its newest version, and the link has them.
- Until the scan ends, the link shows the tracks that have not moved yet, and answers "ended" when none are left. An
  open page keeps asking and shows the album again.

### For admins: `api/shared-links` (`[Authorize]`, `[AdminOnly]`)

| Call | Does |
| --- | --- |
| `GET` | The links that work now, newest first: id, token, album (`SimpleAlbumDto`), downloads, days, end |
| `POST` | Makes the album's link, or answers the one it has with these settings |
| `PUT {id}` | Changes downloads and days. New days count from now |
| `DELETE {id}` | Turns the link off |
| `POST {id}/restore` | Undo |

A link whose album is not in the library right now is not in the list and answers "ended". It is back with the album.

### For visitors: `api/shared/{token}`

| Call | Gives |
| --- | --- |
| `GET` | The album |
| `GET cover?size=` | Its cover |
| `GET tracks/{key}/stream` | Where to play a track (HLS only) |
| `GET hls/{stream}/{file}` | The playlist and the audio |
| `GET tracks/{key}/file` | One track, when downloads are on |
| `GET file` | The album as a zip, when downloads are on |

- The calls are anonymous and skip the session check (`[SkipSessionValidation]`), so an old cookie can't break a link.
  They never read who is signed in.
- The album has its own small DTO with only what the page shows. It has no Coral ids, favourites, label, key, BPM or
  added date. A field added to `AlbumDto` later can't leak.
- `key` and `stream` are an HMAC of the token and the real id, made into a Guid. A key works only with its link. The
  server finds a track by making the keys of this album's tracks, so no other track can be asked for.
- A visitor never gets a track id, a cover id or a job id. This matters because the old cover and HLS addresses answer
  without sign-in: with a job id, a visitor could go on after the link is off.
- `stream` leads to the job through a map in memory. After a restart it answers 404, and the player asks for a new
  stream, as it does today.
- Streams take only the qualities the web app offers. A start time is rounded down to a whole minute. So a visitor
  can't start endless conversions.
- Downloads send the stored file, with its own name. The zip has no compression and is written as it is sent, with no
  temporary file. Discs get folders.

### A link that is turned off

- **HLS and covers:** every request, also for each few seconds of audio, looks the link up in the database first. The
  next request answers 404.
- **Signed 24-hour links:** a visitor never gets one. `delivery=original` answers 400 here. The signed links of the
  apps stay as they are.
- **A request that is running** (a big zip): each one registers with its link (`SharedLinkCutoff`, a
  `CancellationTokenSource` per link in a `ConcurrentDictionary`). Turn off, and downloads set to off, abort them. A
  request registers before it looks the link up, so none slips through.
- **Audio the browser has already loaded:** an open page asks for the album every 10 seconds. On 404 it stops the player,
  drops the audio and shows "This link has ended". So music stops at most 10 seconds after Turn off. The page
  keeps asking, so the album is back after Undo.
- A link past its end answers the same. A wrong token gets the same answer too.
- A file the visitor has saved stays theirs.

### The newest version

- The transcoder's `JobKey` gets the source file's modified time, as file transcodes have in their name. A replaced
  file then makes a new stream. This fixes the bug above in every app.
- The cover's address changes with the cover, and is sent with `no-cache`.
- The 10-second check also shows new tags and tracks on an open page.

### Search engines

`/share/…` and `/api/shared/…` send `X-Robots-Tag: noindex, nofollow` and `Referrer-Policy: no-referrer`. There is no
robots.txt rule: a search engine that may not open the page can't see `noindex`.

### Web

The design branch is merged in, and its look and words stay. What changes:

- `App` opens `/share/…` before it asks for the session. No sign-in, no Play on, no library calls.
- The player gets a shared mode (`player/shared.ts`). In it, streams come from the link, and no play is logged, no
  recommendations are loaded and the media controls get the link's cover. Autoplay's setting is left alone.
- The shared album becomes an `AlbumDto` in the page, so `TrackRow`, `Details` and the player stay as they are.
- `state/share.ts`: localStorage goes. The links come from the API through TanStack Query. The dialog, the page and the
  count in Settings read the same list.
- Download is a normal browser download.
- **Copy link on `http://`:** browsers have no clipboard API there, and many home servers use plain http. There Coral
  copies with a hidden text field. The link is made during the click, so the copy is given a promise where the browser
  can take one (Safari needs this).
- Errors in the dialog show in the dialog. A toast is hidden behind it.

## Copy

From the design, all new:

| Where | Line |
| --- | --- |
| Album menu | — → Share album |
| Dialog | — → Share album |
| Dialog | — → Anyone with the link can play {album}. The link always has the newest version. |
| Dialog | — → Allow downloads |
| Dialog | — → Link ends · Never · 7 days · 30 days |
| Dialog | — → Turn off link · Cancel · Copy link |
| Toast | — → Link copied |
| Toast | — → Link turned off · Undo |
| Shared page | — → Download |
| Track menu there | — → Play next · Add to queue · Download |
| Ended link | — → This link has ended |
| Ended link | — → Ask for a new one. |
| Settings | — → Shared links |
| Shared links | — → Anyone with a link can play its album. |
| Shared links, empty | — → To share an album, open its menu and choose “Share album”. |
| Shared links, row | — → No expiry · Ends 6 Jan · Downloads |
| Shared links, row | — → Turn off |

Added by this plan:

| Where | Line |
| --- | --- |
| Dialog, error (was a toast in the design) | — → Couldn’t copy the link. |
| Dialog, error | — → Couldn’t save the link. |
| Toast, error | — → Couldn’t turn off the link. |
| Toast, error (Undo) | — → Couldn’t turn on the link. |
| API, visitor | — → This link has ended. |
| API, visitor | — → This link has no downloads. |

Removed: The prototype has no downloads.

## Files

Server:
- `Coral.Database.Models/SharedLink.cs`, `Coral.Database/CoralDbContext.cs`, a migration that only adds the table
- `Coral.Dto/Models/SharedLinkDtos.cs`
- `Coral.Services/Sharing/`: `SharedLinkService.cs` (links and keys), `SharedAlbumService.cs` (album, streams, zip),
  `SharedLinkCutoff.cs`, `SharedStreams.cs`
- `Coral.Api/Controllers/SharedLinksController.cs` (admins) and `SharedAlbumController.cs` (visitors, with the filter
  that checks the link)
- `Coral.Api/Controllers/StreamController.cs`: sending an HLS file moves to a helper that both controllers use
- `Coral.Api/CoralServer.cs`: the headers for `/share`. `ServiceCollectionExtensions.cs`: the services
- `Coral.Services/TranscoderService.cs`: `JobKey`
- `Coral.Services/Indexer/IndexerService.cs` and `IndexerService.Regroup.cs`: call `FollowAlbums` at the end
- Made by the build and the scripts: `openapi.json`, `schema.d.ts`, `Models.g.cs`

Web: the files of the design branch, `player/shared.ts`, `player/engine.ts`, `player/stream.ts`, `lib/copyText.ts` and
`api/queries.ts`.

Docs: `docs/hosting.md` gets "Share an album" (the server must be reachable from the internet, and which address the
link has). `docs/design/web/README.md` gets the shared page, the dialog and Shared links.

`VERSION` stays 2.1.0: this API belongs to that release.

## Tests

- `SharedLinkTests` in `Coral.Api.EmbeddedTests`, on the real server:
  - With no account, a link gives the album, its cover and its audio. No id of Coral is in the answers. The key of
    another link's track gives 404, and the visitor's answers work nowhere else in the API.
  - After Turn off, the album, the cover, the next piece of audio of a running stream and the downloads answer 404, and
    a zip on its way is cut. Undo brings the same link back. A link past its end answers 404.
  - Only admins can list, make, change and turn off links. No downloads while they are off.
  - Playing through a link adds no play.
- `IndexerServiceTests`: a link opens its album after a rename, also when the files change over two scans. A link to a
  single ends when new tags move the single into a bigger album that exists already, and it never shows that album.
- `TranscoderServiceTests`: a replaced file gets a new stream.
- `e2e/share.spec.ts` (phone and desktop, `@firefox` for playing and copying): make and copy a link; a visitor plays
  with only `/api/shared` calls; the page stops when the link ends; Shared links with Turn off and Undo.
- Tests of what uses the changed code: `TranscoderServiceTests`, `TranscoderServiceConcurrencyTests`,
  `IndexerServiceTests.Memory`, `AccessTests`, and the e2e specs `plays`, `prefetch`, `gapless`, `playOn`, `settings`
  and `sign-in`. CI runs the rest.
- By hand, on the branch's API with real music: Chromium and Firefox, desktop and phone size, plain http, a replaced
  file, a zip larger than 4 GB opened with an unzip tool, and Turn off during music and during a download.
- Not possible here: Safari on an iPhone. It plays HLS by itself and has its own copy rules, so please try it once.

## Open questions

Each has the answer I will use if I hear nothing.

1. **Which address does the link have?** The one the admin has open. A link copied at `http://192.168.1.20:5000` works
   only at home. A setting for the public address can come later.
2. **Is a stop within 10 seconds fast enough for audio the browser has already loaded?** Yes. The server itself stops
   at once.
3. **Which file does Download give?** The stored file, for example FLAC. Tags saved only in Coral are not in it.
4. **The Shared links page** is built as it is on the design branch now. Later changes go in when they come.

## Size

About 1,200 lines of app code without tests: 650 on the server and 550 in the web app, 330 of them from the design
branch. The migration and the generated API files are not counted.

It is one pull request, since the page and the links need the same server calls. The commits are: the replaced file fix,
the server, the shared page, the dialog and Shared links.

## Next tasks

- Variants of a track
- Share an album from Desktop
- Share an album from iOS
