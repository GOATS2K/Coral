# 549: Covers no longer need a system library on Linux

**Result: OneImage 1.16.0 can't replace SkiaSharp. This task stops here, with no code change.** It refuses damaged
covers that Coral shows today, one of them in the test library. There is a much smaller way to the same goal: see
"Next tasks".

## In the app now

On 2026-12-26 I started the server on an empty data folder in a box where `libfontconfig.so.1` can't load, and added
one album (DJ Shadow, The Private Press).

- `/api/health` says "Degraded". The log says "Cover art is off. Install libfontconfig1 with your package manager."
- The album and its 14 tracks are there. It has no cover.
- With fontconfig, the same album has its cover.

## Goal

Find out whether RecursiveAI.OneImage (MIT or Apache-2.0) can do the server's cover work, with real covers. Replace
SkiaSharp only when no cover disappears or changes its colours visibly.

## How I compared

I wrote `ArtworkImage`'s steps again with OneImage, outside the repo, and ran both on:

- **Test library**: all 300 tracks and the folder images. That is 29 different pictures.
- **Cover Art Archive**: 242 original front covers of official releases (165 plain JPEG, 70 progressive JPEG, 7 PNG).
- **Test pictures**: 611 PNG, WebP, GIF, BMP, ICO and JPEG files from PngSuite, libwebp, libjpeg-turbo and OneImage.
- **Damaged copies** of 118 of the covers, 10 kinds each.

## Results

### Looks and colours of whole covers: equal

| | Result |
|---|---|
| Decoded pixels | Identical to Skia for 270 of 271 covers. OneImage refuses the other one |
| Prominent colours | The same for 247 of 270. 20 differ by at most 4 of 255. 3 differ by 6, 13 and 24 |
| Thumbnails, 300 px | Mean difference 2 to 3 of 255. They look the same |
| Thumbnails, 100 px | Mean difference 3 to 4 of 255. OneImage's are a little smoother, Skia's more jagged |

### Speed and memory: OneImage is faster for one cover and uses more memory

The work of a scan for 28 covers of the test library: size, colours, two thumbnails. 8 cores, shared with other jobs, so
the times vary. Memory is the highest of the whole process.

| | Skia, as today | OneImage, one decode | OneImage, three decodes as today | OneImage, streaming |
|---|---|---|---|---|
| One at a time, per cover | 53 to 64 ms | 32 to 36 ms | 39 to 46 ms | 30 to 33 ms |
| 8 at a time, per cover | 19 to 32 ms | 26 to 27 ms | 40 to 43 ms | 22 to 45 ms |
| First run, one at a time | 1.9 to 2.0 s | 2.2 s | 3.1 to 3.7 s | 2.5 to 2.7 s |
| Memory, one at a time | 77 MB | 164 to 191 MB | 228 to 256 MB | 129 to 135 MB |
| Memory, 8 at a time | 189 to 197 MB | 352 to 535 MB | 533 to 601 MB | 251 to 295 MB |
| Library on disk | 9.2 MB | 2.0 MB | 2.0 MB | 2.0 MB |

### Files each one refuses: OneImage loses

- **Test library**: OneImage refuses 1 of 29: `cover.jpg` of The Private Press, a progressive JPEG that is cut short.
  Skia reads it, and Coral shows it today.
- **Cover Art Archive**: neither refuses any of the 242.
- **Test pictures**: OneImage refuses 2 that Skia reads (a broken animated PNG, a GIF with over 1000 frames). Skia
  refuses 10 that OneImage reads (mostly 12-bit JPEG). Two rare BMP files look different.
- **Damaged copies**, 118 covers (75 plain, 43 progressive JPEG):

| Damage | Skia reads | OneImage reads | OneImage, last pass left out |
|---|---|---|---|
| One wrong bit | 118 of 118 | 92 | 98 |
| 4 KB of zeros | 118 of 118 | 16 | 31 |
| Progressive, last 10% missing, with `WithEnd` | 43 of 43 | 0 | 43 |
| Plain, last 10% missing | 0 of 75 | 0 | |
| Plain, last 10% missing, with an end mark | 75 of 75, with a broken lower part | 0 | |
| Plain, only the end mark missing | 1 of 75 | 75 | |

What this means:

1. **Damaged covers disappear.** After one wrong bit OneImage refuses about 1 cover in 5. Skia shows them all, most of
   them with a visible fault, some with none. OneImage has no option to go on after an error. Going on would need a JPEG
   decoder of our own, which this task forbids.
2. **Cut progressive covers can be read, with other colours.** Coral could leave out the last pass that has begun. For
   The Private Press the thumbnails look the same. Its second and third colours change: `#CFAA85 #9B9488` becomes
   `#B6ACA6 #D79463`. That is a visible change.
3. OneImage is stricter with plain JPEGs that have an end mark and miss data. Skia reads those as whole. That is better
   for the "half-read picture" rule, and it still removes covers that show today.

I found no damaged plain JPEG among the 271 real covers, so they are rare. I don't know how rare in people's libraries.

OneImage is also young: its first release was on 22 October 2026, it had 31 versions since then, and 1.16.0 came out
today. One person wrote nearly all of it.

**When to look again:** when OneImage gets an option to read damaged JPEGs as libjpeg does. Everything else is good
enough. A request to its author could get us there. I have not contacted them.

## What changes

Nothing in the code. SkiaSharp stays in the server and in Coral.Desktop.

## From #548

Its branch has only its plan today. I read that, and could not read any code. Its new image leaves `ffmpeg` out of the
Dockerfile's apt line and keeps `libfontconfig1`. It also adds a check of the image and license files for each package.
Nothing here depends on it. The next task below does.

## Files

- `docs/plans/549-covers-no-longer-need-a-system-library-o.md`

## Copy

No line changes.

## Tests

No code changes, so there is nothing to test.

## Open questions

1. Do you want the next task below? I recommend it: it does what this task's title says. It can also be built in this
   task, when you say so.

## Size

0 lines of app code.

## Next tasks

### Covers no longer need a system library on Linux, with Skia's build without fontconfig

SkiaSharp's authors publish the same version of the Linux library without fontconfig:
`SkiaSharp.NativeAssets.Linux.NoDependencies` 2.88.9. It needs only glibc. Coral uses fontconfig for nothing: it is for
fonts, and the server draws no text.

I tried it in a copy of the repo that I threw away:

- Pixels, colours and both thumbnails are byte for byte the same as today for 119 of 119 covers, The Private Press too.
- The published linux-x64 server, in the box where fontconfig can't load: health is "Healthy", and the album has its
  cover with the same colours.
- Restoring Coral.Desktop still gives it only today's package, which Avalonia needs.

What it would change, about 10 lines:

- `Coral.Services.csproj`: the Linux package leaves. `Coral.Api.csproj`: the new one comes, with `PrivateAssets="all"`
  (so Desktop never gets both) and `Publish="true"` (without it the published server has no image library).
- The test projects that read pictures get the new package too.
- `Dockerfile` (after #548) and `server.yml`: `libfontconfig1` leaves. The release check of the server then proves it.
- `ArtworkImage.UnavailableReason`: the hint about libfontconfig1 leaves.

It keeps the 9 MB library.
