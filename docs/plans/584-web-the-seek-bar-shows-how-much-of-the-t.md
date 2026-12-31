# 584: the seek bar on the web shows how much of the track has loaded

## Goal

A quiet fill on the seek bar shows which part of the track has loaded, as on iOS (#551, task 580).

## In the app now

I ran the web app against the coral service, in Chromium and Firefox, and held back each audio file (0.15 to 1.2 s). I
played a FLAC, an MP3 and a FLAC converted to 128 kbps, paused, and dragged ahead. The bar shows the position and nothing
else. It looks the same with 5 s loaded and with 70 s loaded.

What the browser had buffered (`audio.buffered`):

| | Paused near the start | After a drag to 2:00 |
| --- | --- | --- |
| FLAC at original quality (gapless) | 0:00 to 1:10 | 1:55 and on; the part at the start is dropped |
| MP3 (hls.js) | 0:00 to 1:05 | 0:00 to 0:25, and 1:55 and on |
| FLAC to 128 kbps (hls.js) | 0:00 to 0:55 | 0:00 to 0:25, and 1:55 and on |

- `progress` comes after each piece that loads, also while paused. After the last one, what it showed was equal to
  `audio.buffered` in both browsers.
- Gapless playback puts the next track into the same buffer, so one part can run past the end of the track (seen: 4:45 to
  5:25 on a track of 5:10). It also removes audio more than 10 s behind the position.
- The library's length is in whole seconds: 203 for 202.75 s of audio. The end of the audio can be half a second before it.

## What changes

1. **The loaded part** (`engine.ts`, `loadedAtom` in `atoms.ts`): on `progress` and `seeked`, and when gapless playback
   moves to the next track, take the part of `audio.buffered` that holds the position.
   - Times become times of the track: minus the track's offset in a gapless run, plus the start of a converted stream.
     These are the same numbers `position()` uses.
   - It is cut to 0 and the track's length. An end within 1 s of the length counts as the length, so the fill reaches the
     end of the bar.
   - After a drag to a place with nothing loaded, the last fill stays until audio is there (as on iOS).
   - A new load, stop, sign-out, or another device taking over clears it. So there is no fill with Play on.
   - The atom changes only when the part changes. It has a number that says which fill it is. The number stays while the
     part is the same one: the new start lies inside the old part, and the end is the same or later. So it stays when
     gapless playback removes played audio and the start moves forward, about every 5 s.
   - The number goes up for another track, a part that doesn't join the old one, a start that moves back (a drag back
     that joins two parts), and an end that moves back.
2. **The fill** (new `LoadedPart` in `ui/Slider.tsx`): a component of its own, and the only one that reads the atom. It
   lies over the track and under the played part and the knob. `aria-hidden`; the slider's values stay.
   - 4px high, r2, the accent at .50.
   - Growth: the right end moves over 500 ms, linear. Only `right` has a transition. `left` is set at once, under the
     played part, so a start that moves forward never stops or restarts the growth.
   - The number is its React key, so another part shows at once. Reduced motion: no animation.
3. **Where**: the player bar and the phone's full player. The mini player, the phone's scrolled header and the volume
   sliders stay as they are.
4. **Docs**: the rule in the player bar section of `docs/design/web/README.md`.

There is no new copy.

## Files

- `src/clients/Coral.Web/src/state/atoms.ts`, `src/player/engine.ts`, `src/player/gapless.ts` (gives the track's offset)
- `src/clients/Coral.Web/src/ui/Slider.tsx`, `src/ui/Player.tsx`, `src/pages/NowPlaying.tsx`, `src/index.css`
- `src/clients/Coral.Web/e2e/loaded-part.spec.ts`, `e2e/mixes.spec.ts` (counts the gaps in the mask)
- `docs/design/web/README.md`

## Tests

- **One new test**, on the phone and desktop sizes and in Firefox: play the 16 s FLAC fixture with half of its playlist
  there, and pause. The fill covers half of the bar. The rest arrives: it covers the whole bar. It polls the drawn boxes,
  with no fixed waits.
- The specs of the code around it: `gapless`, `mixes`, `playOn`, `seek-bar-time`. Then `bunx eslint .` and `bun run test`.
  CI runs the whole browser suite.
- By hand on the coral service, in Chromium and Firefox: a FLAC that plays past 0:30 while it loads (the start moves
  forward, the fill stays the same element and its end goes on growing), a drag ahead and back, a converted stream that starts at 2:00,
  the next gapless track, Play on, reduced motion. React's profiler shows that only the fill redraws while a paused track
  loads.
- Pictures before and after: dark and light, half loaded, full, and a mix, in the player bar and on the phone.

## Open questions

None that stop the work. I assumed:

- **Shared album's page**: it came to main while I planned (task 581). It uses the same player bar and full player, so the
  fill shows there with no code of its own.
- **The glow**: the web's seek bar has none while the music waits. I add none.
- **A mix on the phone**: the web's full player has no gaps today, and the player bar does. I add them there, because the
  fill is to have them. The gaps were drawn in the page's colour, which is black on the phone's coloured wash in dark mode.
  Now they are cut out of the bar with a mask, in both players, so the page shows through.

## Size

About 60 lines of app code.
