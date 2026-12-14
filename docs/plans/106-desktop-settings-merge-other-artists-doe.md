# 106 Desktop: Settings › Manage artists › "Merge other artists…" does nothing

QA (Desktop): "Settings > Merge other artists not implemented."

## Goal

On Coral.Desktop, Settings › Manage artists › "+ Merge other artists…" opens the merge wizard with nothing ticked, and
the wizard works end to end like the web client (`src/clients/Coral.Web/src/ui/ArtistMerge.tsx`, `MergeWizard`) and the
README's spec (`docs/design/web/README.md`, "Merge wizard", boards `WebMergeWizard1`–`3`, `WebMergeWizard3Grouped`):
search, tick (ticks survive new searches), Next at two, choose the name to keep (most releases preselected), review the
server's preview, Merge, then the dialog closes, "Merged into <name>" toasts with Undo and Manage artists lists the merge.

## What the code has today (read for this plan)

All of the chain exists, and the view-model half is already tested:

- `Views/ArtistNamesView.axaml`: the `Button.plain.mergeOthers` row, bound to `MergeOthersCommand`.
- `ViewModels/ArtistNames.cs`: `MergeOthers()` → `Shell.OpenMergeWizard(null, Refresh)` → `Modal = new MergeWizardDialog(...)`
  with `Api.SearchArtists`, `Api.MergePreview`, `Api.MergeArtists`.
- `Views/ModalLayer.axaml`: has a `DataTemplate` for `vm:MergeWizardDialog` (so the "no template" theory is out).
- `Api/CoralApi.cs`: `GET api/artists?search=&limit=8`, `POST api/artists/merge/preview`, `POST api/artists/merge`; the
  same calls the web uses.
- Tests: `ArtistNamesTests.WithNoSuggestionsOnlyTheMergeOthersRowShows` executes the command and gets a
  `MergeWizardDialog`; `TheWizardTicksSearches…` and `MergeWithOpensTheWizard…` walk all three steps on the view model.
  Snapshots only drive the wizard from "Merge with…" (an artist already ticked, query prefilled).

So the break is not in the view model. It is somewhere no test touches: the real button click in the window, the
dialog's controls (typing in the search field, clicking a row, Next / Merge), or the wizard opened with an empty
query. Reading alone did not show it, and the packages are not installed in the planning step, so the first step of the
work is to reproduce it.

## What changes

1. **Reproduce, headless** (`tests/clients/Coral.Desktop.Tests/MergeOthersTests.cs`, `[AvaloniaFact]`, like
   `BannerMenuTests`): a `MainWindow` signed in with a fake `ICoralApi` (admin), Settings → Manage artists, then only
   real input — the headless mouse on the "+ Merge other artists…" row (its centre and its empty right half), keyboard
   text into the search field, clicks on two result rows, Next, Next, Merge. Assert at each step: the wizard is the
   modal and is visible in the visual tree; the search reached the API and the rows show; the Check marks show ticked;
   "2 artists chosen"; step 2 radios; step 3 rows; `MergeArtists` called with the right ids; modal closed; toast;
   `ArtistNames` reloaded. Run it on main first and note which assertion fails — that is the cause.
2. **Fix that cause** in the smallest place it lives. Suspects to check in this order, each with a log line
   (`[Coral] merge wizard: …` to stderr, as the file's other messages) so a QA build shows which step stops:
   - the row button does not take the click (hit testing on the 48px row, a layer over the page's bottom);
   - the dialog opens but the field / row clicks do not reach `Query` / `TickCommand` (binding from inside the
     `ItemsControl` to `$parent[ItemsControl]`'s DataContext, focus on open);
   - the search task faults with an exception other than `CoralApiException` and is dropped silently
     (`_searching` is never observed outside tests), so nothing shows;
   - Merge or preview fails and the error is not visible.
3. **Match the web flow** where the desktop differs once it works (no new UI): errors in the dialog with the web's
   fallback copy ("Couldn't merge these artists."), the toast and Manage artists refresh after Merge, Esc cancels from
   any step. Copy and layout stay as boards `WebMergeWizard1`–`3` already have them.

## Files

- `src/clients/Coral.Desktop/ViewModels/ArtistNames.cs` (wizard / `OpenMergeWizard`), and whichever of
  `Views/ArtistNamesView.axaml`, `Views/ModalLayer.axaml(.cs)`, `Views/Styles.axaml` holds the cause.
- `tests/clients/Coral.Desktop.Tests/MergeOthersTests.cs` (new), `ArtistNamesTests.cs` if a view-model case is added.
- Possibly `tests/clients/Coral.Desktop.Tests/Snapshots.cs`: also snap the wizard opened from Manage artists (empty).

## Design

No UI changes are planned: the desktop wizard already follows the web design rules (`docs/design/web/README.md`) and
boards `WebMergeWizard1`–`3` / `WebMergeWizard3Grouped`, and Manage artists follows `WebManageArtists`. So no boards are
drawn. If the cause turns out to need a visible change (a new state or message), I stop and draw the board first.

## Testing

- `dotnet test tests/clients/Coral.Desktop.Tests --filter "MergeOthers|ArtistNames"`: the new headless test fails on
  main and passes after the fix; the existing wizard tests still pass.
- The whole desktop test project.
- If a scratch server is available, `ArtistNamesLiveTests` with `CORAL_NAMES_SERVER` on a free port and its own data
  folder (never a real install).

## Findings (after building)

- The new headless test (real mouse and keyboard) passed on main with a fake API, and the opt-in live test
  (`MergeOthersLiveTests`, against a scratch server) passed too: button, dialog, search, ticks, preview, merge, toast
  and Undo all work in a 1440 x 900 window.
- **The cause:** the wizard is a fixed 120px from the window's top and doesn't scroll. With a search that fills its 8
  rows it is about 790px tall, so in a smaller window (the minimum is 1024 x 640; a laptop window is often ~700px) the
  rows run off the bottom and Next with them (at y 784 in a 640px window). You can open the wizard, search and tick, but
  you can't reach Next, so nothing happens. The web client doesn't have this: the browser's `<dialog>` scrolls when it
  is taller than the window.
- **The fix:** the wizard's content sits in a ScrollViewer, with 24px kept below the dialog, so a dialog taller than
  the window scrolls inside it, as on the web. At normal sizes nothing looks different, so no board was needed.
- Also, as planned: `[Coral] merge wizard: …` log lines (opened, a search, preview or merge that failed). A search that
  fails with something other than `CoralApiException` is logged instead of dropped. A preview or merge that fails that
  way shows the web's copy ("Couldn't load the releases." / "Couldn't merge these artists.") instead of escaping the
  command.
- After a merge the toast with Undo shows before the reload, and a failed reload is only logged, so it never reads as a failed merge (code review; `AFailedReloadAfterMergingStillToastsWithUndo`).
- `InASmallWindowTheWizardScrollsToNext` fails on main ("Next ends at 784, under the dialog's 640") and passes now.

## Open questions

- The QA note says "Settings > Merge other artists". I read it as the "+ Merge other artists…" row on Settings › Manage
  artists (Settings itself has no such row in the README or the web client).
- If the headless test passes on main (the bug does not reproduce headless), the fix becomes the logging above plus
  surfacing the silent search failure, and I ask QA for the log lines from their build. I will say so in the report.
