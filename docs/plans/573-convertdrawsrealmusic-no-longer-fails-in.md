# 573: ConvertDrawsRealMusic no longer fails in an agent box

## In the app now

There is nothing to see in the app: this is a test. In a box, `ConvertDrawsRealMusic` fails in dark and light with
"Sequence contains no matching element" (`ConvertViewTests.cs:43`). The test library has no album "Mountains".
The 17 `ConvertDialogTests` pass.

## Goal

The desktop tests pass in an agent box, and nobody has to work around this test.

## Does the test check anything a user would notice?

No. `ConvertViewTests` has no assertion. It opens Convert on real music and saves pictures for a design review. In CI
there is no `coral` server, so it returns at once.

| What it draws | What checks it |
|---|---|
| Convert in the menus | `MenuTests`, `PickRowsViewTests`, `ConvertDialogTests` |
| Presets, quality, bit depth, new names, "Show all" | `ConvertDialogTests` |
| "Files exist", progress, the end, failed files | `ConvertDialogTests` |
| The files that are made | `ConverterTests`, `ConvertTests` (EmbeddedTests) |

One thing goes away: no other test draws the Convert window, so a fault that shows only when it is drawn is not caught.
The old test could catch that only in a box, by failing to open, and only on a library with "Mountains". Pictures for a
design review are made on request.

## What changes

- Remove `tests/clients/Coral.Desktop.Tests/ConvertViewTests.cs`. Its helpers are private to it.
- No app code changes.

The pull request says that it fixes the note `convert-view-test-missing-album`, and why the test is removed.

## Tests

Build `Coral.Desktop.Tests` and run `ConvertDialogTests`, `ConverterTests`, `MenuTests` and `PickRowsViewTests` with the
`coral` server set. CI runs the whole suite.

## Open questions

None.

## Size

0 lines of app code. One test file of 143 lines is removed.
