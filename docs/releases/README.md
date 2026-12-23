# Release notes

A file `docs/releases/<tag>.md` (for example `v2.1.0-beta.1.md`) becomes the GitHub release's notes when that tag is
published. Without it, the release has GitHub's generated notes. Write short sections with bullets, in the style of
[pull request titles](../pr-titles.md). Start with the tables under "Which file do I need?" and copy them from the last release: change the
version in every link.

What changed goes under two headings, `## Features` and `## Bug fixes`. The desktop app shows the bullets of these two
before an update, as plain text and at most 8 of each, so put the most important ones first. Bullets under other
headings ("Good to know") only show on GitHub. Beta 1 shows the first 8 bullets of the page, whatever they are under.

A bullet for one system starts with its name in bold: `- **Windows:** Added …`, `- **Mac:** …` or `- **Linux:** …`. The
desktop app shows it only on that system, without the name, and counts the 8 after that. Versions up to 2.1.0 beta 2
show these bullets on every system, with the name. The version someone updates from decides, so keep to 8 in all until
nobody uses those.
