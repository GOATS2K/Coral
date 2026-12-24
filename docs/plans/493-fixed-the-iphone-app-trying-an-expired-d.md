# 493: A download whose link expired waits for sign-in, then gets a new link (iPhone app)

## In the app now

Main e331f378 on the task's simulator, against the coral service. A temporary test (not committed) ran the app's own
`AppModel` and `Downloads` with real transfers. It signed in, took a real album's job, changed the links of 2 tracks,
and counted the requests for 5 s. "Signed out" is `sessionEnded()`, what a 401 calls. Sign out itself deletes the
downloads (#488).

| Link | Session | Requests in 5 s | The download after it |
| --- | --- | --- | --- |
| Expired (`expires` in the past) | signed out | 2 | both tracks failed, "HTTP 401" |
| Expired | signed in | 2 | both tracks failed, "Couldn’t prepare 2 tracks" |
| Answers 404 | signed out | **88** | goes on without end |
| Answers 404 | signed in | 16 | gets new links, 14 files landed |

**The fault as described does not happen.** The server answers an expired link with 401
(`StreamController.GetFile`). The app gets new links only after 403, 404 or 410 (`DownloadRunner.finished`). On a 401
it marks the track failed.

Two real faults are next to it:

1. **An expired link never gets a new one**, also when signed in. The track stays failed, also after the next sign-in
   or launch, until the user taps Retry.
2. **The loop is real for a 404 (and 403, 410) while signed out.** `createJob` returns at once with no session, and
   `run()` starts the same link again. From the code, this can happen when the server no longer has the track, or when
   the server is behind a proxy under a path: signed out, the app uses the link without that path (`rebase` needs a
   session).

Adding 401 to the list alone would fix the first fault and make the described loop real. So both are fixed together.

## Goal

- A refused link with nobody signed in: the download waits. No more requests.
- The next sign-in of the same account gets new links, and the download goes on.
- An expired link gets a new one at once when someone is signed in.
- No finished file is deleted. (Another account that signs in still deletes the earlier account's downloads, as #488
  decided.)

## What changes

1. **401 counts as a refused link**, with 403, 404 and 410.
2. **Items that need new links are kept in a set** (`needsLinks`, in memory; it replaces `replanning`). `replan` adds the item and cancels its
   other tasks, as today. `enqueue` skips items in the set. The item leaves it when a new job is applied or the item is
   removed, stopped or added again.
3. **Signed out, `replan` stops there.** The item also goes in `failed`, as when the server can't be reached.
4. **`resume()` makes a new job for each item in the set**, next to the items with no job. Sign-in already calls it.
5. **A new link that is refused soon fails the track**, with Retry, as an HTTP 500 does today. Without this, a proxy
   that answers 401 to every file would make a loop while signed in.
   - "Soon" is within 1 hour of asking for the new links. After that a refused link gets a new one, as the first did, so a
     link that ends after its own 24 h is replaced again.
   - The time is kept per album, playlist, artist or track download (`renewed`, in memory), so several refused tracks end
     after one round together. It is the time of day: the app's idle clock stands still while the phone sleeps.
   - Retry and a sign-in clear it before the new links start.
   - A failed track stays failed when another track brings a new job. Only Retry starts it again.
6. **A late answer of the old session** no longer marks an item failed after a new sign-in (`make` checks that its
   session is still the current one).
7. **The old server job is cancelled** when its new one is made (`DELETE /api/downloads/jobs/{id}`, which the app already
   uses). It goes after the new job exists, so transcodes both need go on. This also holds for Retry.

A new job that fails (offline) waits for the next launch or Retry, as today.

After a relaunch while signed out the set is empty. A link is then tried at most once more, and the item waits again.

Tracks that an older version already marked "HTTP 401" stay failed. Retry gets them a new link.

### Copy

No new words. A waiting download uses what is there: "Waiting for the server" in the Live Activity and
"Couldn’t reach the server" in Settings > Downloads (not visible while signed out). No server or API change.

## Files (`src/clients/Coral.iOS`)

| File | Change |
| --- | --- |
| `Coral/Player/DownloadRunner.swift` | 401, `replan` with no session, `enqueue` skips waiting items, a refusal within an hour of new links fails the track |
| `Coral/Player/Downloads.swift` | the set, the times, `resume()`, `start`, `retry`, `remove`, `deleteAll` and `stopQueue` clear them |
| `Coral/Player/Downloads+Jobs.swift` | `apply` ends the wait and keeps failed tracks failed, the old job is cancelled, the check of the session after an error |
| `CoralTests/DownloadLinkRenewalTests.swift` | new |
| `CoralTests/SignOutTests.swift` | its fake server (as #515 left it) also notes the paths |
| `CoralTests/DownloadSessionTests.swift` | 3 tests relied on the loop (no app, same link started again): their refused-link parts move to the new file, which has a signed-in app with a fake server. The fake transport notes each link |

## Tests

Unit tests with the fake transport and fake server of `SignOutTests`. The first two are written first and must fail on
main:

- Signed out, a link answers 404: no new request, the item waits. (Main: starts again each time.)
- Signed in, a link answers 401: one new job, the new link starts. (Main: the track fails.)
- Signed out, 401, 403 and 410: as 404.
- Then the same account signs in: one job per item, only the new links start, the old link is never used again.
- The finished file of the same album is still on the phone and listed, before and after.
- Another account signs in: the downloads go, as in #488.
- A new link that is refused too: the track fails, no third request. Retry makes a new job.
- A link that ends a day later, again and again: a new one each time.
- Two and three refused tracks in one album: one new job, each track starts once more and then fails.
- A failed track isn't started again by another track's new job.
- Refused twice, signed out in between: the sign-in starts with no mark, and gives one more round.
- The old job is cancelled, once, after the new one is made.
- Stop while a download waits: the next sign-in doesn't bring the stopped tracks back.
- The old session's job request fails after the new sign-in: the item is not marked failed.

Then:

- The table above again, with the temporary test on the real server: at most 2 requests per row signed out, and the
  files land after sign-in.
- `DownloadSessionTests`, `DownloadStoreTests`, `DownloadLinkTests`, `SignOutTests`, and the UI tests `DownloadsUITests`
  and `SignOutUITests`.
- `scripts/lint.sh`.

## Decided

The user approved both fixes. The user also asked that only a new link refused soon after it was made counts, for tests with
several refused tracks, and for the old job to be cancelled. "Soon" as 1 hour is the agent's choice.

Proposed pull request title: "Fixed iPhone downloads failing when their link expired, or trying again and again while signed
out".
