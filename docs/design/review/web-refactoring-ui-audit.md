# Coral web and desktop boards against *Refactoring UI* (Wathan & Schoger, 2018)

Audit of 2026-12-05 by the web/desktop design agent. Input:
- the 81 boards in `docs/design/web/boards/`, rendered in `docs/design/review/web/`, checked in dark and light;
- a count of every font size, weight, radius, gap, padding and shadow in the board HTML.

Nothing here is changed yet. Each fix is a proposal for the user to approve.

## What already follows the book

- **Hierarchy through weight and colour, not size alone** (ch. "Size isn't everything"). Body text is 15/400, titles 15/600, secondary text uses the secondary colour, and only two weights are used (600 and 700) besides regular.
- **Action hierarchy** ("Semantics are secondary"). The album, playlist and artist headers have one solid primary button (Play), a lower-contrast secondary (Shuffle), and round tertiary icons (♡, ···).
- **No labels on data** ("Labels are a last resort"). "Drum & Bass · 2021 · 8 tracks · 39 min" and "86 tracks · 14 albums · 9 artists" combine each value and label into one unit.
- **Mixed sizes align on the baseline** ("Baseline, not center"). Section headers and their See all links use `align-items: baseline`.
- **Tight headline tracking, line height shrinking as size grows** ("Letter-spacing", "Line-height is proportional"). 48px titles use −.025em, and line height goes from 18/13 to 56/48.
- **Links in a link-heavy UI aren't coloured** ("Not every link needs a color"). Home's See all and the card titles are plain text-colour links.
- **Cool greys** ("Greys don't have to be grey"). #9AA3AE and #4F5A67 lean blue.
- **Artwork that might bleed into the background gets a hairline inset** ("Beware user-uploaded content"). Covers have `inset 0 0 0 .5px`, so white sleeves like *Bobby* keep their edge in light mode.
- **Two-part shadows on menus** ("Shadows can have two parts"). Menus combine a large soft shadow with a tight dark one.
- **Colour isn't the only signal** ("Don't rely on color alone"):
  - the playing row swaps its number for the bars glyph;
  - the active sidebar item gets a pill as well as the accent;
  - offline tracks are dimmed and carry a download marker.
- **Small icons go inside a shape rather than being scaled up** ("Everything has an intended size"). The artist placeholder, the New playlist tile and the sidebar tiles all do this.

## Findings, most important first

### 1. Grey text on coloured washes (ch. "Don't use grey text on colored backgrounds")
All secondary text uses one fixed grey, even where it sits on a cover-tinted wash. That covers the details line, track numbers, durations, card subtitles and the More like this rows. The book says grey on colour looks washed out. It recommends a hand-picked colour in the background's hue, with the saturation and lightness adjusted instead.
- It also explains today's light-glow bug: on dark covers (Double Cup), the fixed #4F5A67 falls to 2.4–4.3:1.
- **Proposal:** make the wash's secondary text a shade of the wash hue. In dark it would be lighter and slightly saturated. In light it would be darker, and darkened further until it measures ≥4.5:1 on the darkest pixel behind it.
- The light accent cap already works this way (54c646c), so this extends that rule to secondary text. The user has approved fading the light glow above the rows, which fixes that case. The tinted secondary would also fix grey-on-colour wherever else text sits on a wash.

### 2. Too many corner radii (ch. "Choose a personality", "Limit your choices")
There are 20 different radii: 1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 16, 17, 20, 22, 24, 25, 27, 28, 31px and 50%. The book says to pick a few and stay consistent.
- **Proposal:** use 4 (small art in rows and the sidebar), 8 (cards, cover art, rows, fields), 12 (menus, panels, toasts), 16 (dialogs) and full (pills, round buttons).
- Odd values like 15, 17, 25, 27 and 31 come from pill heights. They become "full".

### 3. Spacing values off any scale (ch. "Establish a spacing and sizing system")
- Gaps use 13 values: 1, 2, 4, 5, 6, 8, 10, 12, 14, 16, 20, 24, 28 and 32px.
- Paddings come in 44 combinations.
- Neighbours like 10/12/14 and 20/24/28 are within 25% of each other, which the book says makes the choice meaningless.
- **Proposal:** use the scale 4, 8, 12, 16, 24, 32, 48 and 64. Move 10 to 8 or 12, 14 to 12 or 16, and 20 and 28 to 24 or 32. Row heights (52px) and the 36px menu rows stay as fixed sizes.

### 4. A stray type size (ch. "Establish a type scale")
There are 12 font sizes in use: 10, 12, 13, 14, 15, 17, 20, 22, 28, 34, 37 and 48px.
- 37 appears once.
- 14 is close to 13 and 15. It's mostly the sidebar's playlist names and avatar initials.
- 20 sits next to 22.
- **Proposal:** use 12, 13, 15, 17, 22, 28, 34 and 48, plus 10 for the tablet rail labels. That matches iOS's text styles. Drop 14, 20 and 37.

### 5. "See all" styles don't match (ch. "Not every link needs a color")
Home's See all is plain text-colour 600, but the new Up next panel's See all (W13) is accent-coloured. In a UI full of links, the book says keep navigational links quiet.
- **Proposal:** Up next's See all becomes text-colour 600 like Home's. That also removes its 4.55:1 near-miss on light teal.

### 6. Destructive confirmations use the cover accent (ch. "Semantics are secondary", "Destructive actions")
"Delete playlist" takes the cover's colour, so on a teal or green cover it reads as a harmless action. The book says the destructive action belongs in the confirmation step, and there it's the primary, styled big, red and bold.
- **Proposal:** the confirm button in delete and remove dialogs uses the error colour (#FF8A80 dark / #A3352E light) with suitable text. Every other dialog keeps the cover accent.
- Settings' Sign out isn't destructive. It could drop the full-width card and become a quiet centred text button, the book's "tertiary as a link". That's optional.

### 7. Elevation isn't a system (ch. "Use shadows to convey elevation")
There are 25 shadow strings. Menus use three versions (16/48, 12/40, 12/36), dialogs three (30/80, 24/64, 24/72), and the accent glow under buttons comes in two strengths and two hues.
- **Proposal:** define four levels:
  - 1, raised: buttons and art;
  - 2, menus and toasts;
  - 3, panels overlaying at tablet width;
  - 4, dialogs.
- Each level has one dark and one light value, and the tight part of the two-part shadow fades out as the level rises.

### 8. Borders where the background already separates (ch. "Use fewer borders")
Settings groups and the Playlists tiles have a lighter fill and a 1px border. The book says to drop the border when the background already separates the element.
- **Proposal:** in dark, the groups keep only their fill. In light, where the fill difference is small (#F6F8FA on #E3E9EF), keep the hairline, or use the level-1 shadow instead.

### 9. The empty Playlists page (ch. "Don't overlook empty states")
"New playlist" appears twice: the top-right button and the row. The sort button shows with nothing to sort, and the page is a plain line of text. The book says to hide controls that do nothing until there's content, and to make the call to action the focus.
- **Proposal:** when there are no playlists, hide sort and the top-right button. Make the New playlist row the single call to action, with its explainer line under it.
- The book also suggests an illustration, but the house rules keep imagery to covers, so I'd skip that.

### 10. Track lists stretch the full width (ch. "You don't have to fill the whole screen")
At 1440px, the album track list runs 1150px. The duration sits about 800px from the title, so the eye has a long way to travel.
- **Proposal:** cap the track list at 960px (header and card rows stay full width). Or keep it full width, since other music apps do. This is the lowest priority, and I'd only do it if the user agrees.

## Not adopted on purpose

- **Grayscale first, HSL palettes of 9 shades:** we're past that stage, and the token set is fixed and shared with iOS.
- **Accent borders and decorated backgrounds:** the cover wash already does this job.
- **Bigger empty-state illustrations:** they go against the no-artist-images and covers-only rules.
