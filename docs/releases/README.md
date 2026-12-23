# Release notes

A file `docs/releases/<tag>.md` (for example `v2.1.0-beta.1.md`) becomes the GitHub release's notes when that tag is
published. Without it, the release has GitHub's generated notes. Write short sections with bullets, in the style of
[pull request titles](../pr-titles.md). Start with the tables under "Which file do I need?" and copy them from the last release: change the
version in every link.

What changed goes under two headings, `## Features` and `## Bug fixes`. The desktop app shows the bullets of these two
before an update, as plain text and at most 8 of each, so put the most important ones first. Bullets under other
headings ("Good to know") only show on GitHub. Beta 1 shows the first 8 bullets of the page, whatever they are under.
