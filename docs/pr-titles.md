# Pull request titles, commit messages and the changelog

Each release's notes are built from the titles of its pull requests, so a title is a changelog line. The notes of each TestFlight build of the iPhone app come from them too. Write it for people who use Coral, not for people who work on it.

- Say what people can now do, or what changed for them. Leave out how it works: no class names, file names, protocols, pixel sizes or internal terms.
- Start with "Added", "Improved", "Adjusted" or "Fixed", or make the app the subject: "The desktop app now …".
- Name the apps in plain words: "the desktop app", "the web app", "iOS", "the server". Never "Coral.Desktop", "Coral.Web" or "client".
- One line per change. When a pull request does several things people notice, the title names the most important one and the description lists the others under "Changelog", one line each.
- When the same feature reaches several apps in separate pull requests, name the app in each title. The release editor joins them into one line.
- Plain, short words. No commit prefixes ("fix(indexer):", "iOS:"), no task numbers. Prefixes belong in commit messages (see "Commit messages" below).
- A pull request that people who use Coral would not notice (refactoring, tests, CI, agent tooling, docs for developers) gets the label `internal`. It stays out of the release notes. Its title can be technical.
- A security fix is never internal: "Updated a dependency to fix a security issue". The advisory's number goes in the description.

| Instead of | Write |
|---|---|
| Let Desktop play music on this computer with the built-in server | The desktop app now starts its own integrated Coral server |
| Add quick search with Ctrl+K / ⌘K to Coral.Desktop | Added a quick search system to the desktop app |
| Learn recommendations from listened time; remove Like/Dislike | Adjusted the recommendation system to learn what you like based on what you listen to |
| Set up a new server in Coral.Desktop instead of a browser | Added support for setting up a new Coral server from the desktop app |
| Play lossless runs in Coral.Web gapless, in one MediaSource | Added gapless playback support for lossless files in the web app |
| Play a track Top result in Desktop Search instead of opening its album | Selecting a song as the top search result now plays it instead of opening its album |
| Offer an opt-in download of the NVIDIA GPU files for analysis | Added support for faster music analysis on NVIDIA graphics cards |
| Play here when a play command finds no player online | Fixed the play button sometimes doing nothing after closing Coral in another browser |
| fix(indexer): no int.MaxValue bitrate for files without a duration; rescans refresh the format | Fixed incorrect bitrates for some audio files |
| Faster track analysis: more tracks at once on new installs, vector FFT, less key work | Music analysis is now faster |
| iOS: compute library lists once per change, off the main thread | Improved performance when browsing large libraries on iOS |
| Split the large iOS files and move models out of Coral/UI | Internal |

## Commit messages

Every commit must follow [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/): `type(scope): description`. This is for commits only. The PR title stays a changelog line. The merge commits GitHub makes are the only exception.

- **Type**: `feat` for something new, `fix` for a bug fix. Otherwise `docs`, `refactor`, `perf`, `test`, `build`, `ci` or `chore`.
- **Scope**: the part that changes, such as `web`, `desktop`, `ios`, `indexer` or `inference`. Leave it out when the commit covers many parts.
- **Description**: what the commit does, starting with a verb ("add", "fix"), in lower case, with no full stop.
- **Breaking API change**: put `!` before the colon, and explain it in a `BREAKING CHANGE:` line at the end of the message. `VERSION` needs a higher major too (`docs/versioning.md`).

| PR title | Its commits |
|---|---|
| Added support for WavPack, APE, WMA and DSD files | `feat(indexer): scan WavPack, APE, WMA and DSD files` |
| Fixed signing in to the web app from other devices on your network | `fix(auth): allow the sign-in cookie over plain http from local addresses` |
