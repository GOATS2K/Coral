# 364: ConfigurationLocationTests never reads a half-written config file

## Goal

`ConfigurationLocationTests.DesignTimeFactory_WithConfigurationLocation_UsesTheConfiguredDatabase` failed once in the
Docker build with `JsonException: The input does not contain any JSON tokens` from
`ApplicationConfiguration.UpdateOutdatedConfiguration`. Make a reader of `config.json` never see an empty or
half-written file, in tests and on a real server. No sleeps, no retries.

## What causes it

Both suspects are true, and they act together:

1. **One config path per test run.** `TestEnvironment.UseScratchDataFolder` gives the whole test assembly one
   `CORAL_Paths__Data` folder, so every test that touches the static `ApplicationConfiguration` uses the same
   `config.json`. xUnit runs test classes in parallel (no `xunit.runner.json`, no `CollectionBehavior`), and several
   classes reach `GetConfiguration()` early: `ConfigurationLocationTests` (via `CoralDbContextFactory.DatabasePath`),
   `DatabaseFixture`, `IndexerServiceTests`, `TranscoderServiceConcurrencyTests`.
2. **The app writes config.json in place, and first start is not guarded.** `GetConfiguration()` checks
   `_configuration == null` with no guard, so several threads run `EnsureConfigurationCreated` at once. Each sees no
   file and calls `WriteOwnerOnly`, which is `File.WriteAllText` (truncate, then write). Another thread then sees
   `File.Exists == true` and reads the file while it is empty, or while two writers have mixed their bytes.

Reproduced in the box with a small console app (`/job/work/repro`): 8 threads read `SqliteDbPath` at once on a new
data folder. On main, 29 of 100 runs fail:

| count | error |
|---|---|
| 173 | `'}' is invalid after a single JSON value` (two writers mixed) |
| 32 + 16 | `'t'` / `'e'` is invalid after a single JSON value |
| 5 | `The input does not contain any JSON tokens` (the CI error) |
| 3 | `InvalidDataException: Failed to load configuration from file` |

So the fix belongs in the app. Separate test folders would only hide it, and a real server has the same race (for
example `ConfigurationController` and `InferenceConcurrency` write the file while others read it).

## What changes

`src/lib/Coral.Configuration/Configuration.cs`:

- `WriteOwnerOnly(path, contents)` writes to a temp file in the same folder (`config.json.<guid>.tmp`), sets 0600 on it,
  then `File.Move(temp, path, overwrite: true)`. A rename in one folder is atomic, so a reader sees the old file or the
  new one. The temp file is deleted if the write fails. Used by `WriteConfiguration` and `ConfigMigration`, so both
  get it.
- New first-write path for `EnsureConfigurationCreated`: write the temp file, then
  `File.Move(temp, path, overwrite: false)`. If another thread or process created `config.json` first, the move
  throws `IOException`; we delete our temp file and use theirs. So the first config (and its JWT secret) is written
  once, and every caller reads the same one.
- `GetConfiguration()` builds the configuration, then keeps the first one stored with
  `Interlocked.CompareExchange`, so all callers share one `IConfigurationRoot` (one file watcher). No lock.

No test-side change is needed for the fix. The tests keep sharing one scratch folder per run, which is how a server
uses it.

Note: `AddJsonFile(..., reloadOnChange: true)` watches the file. A rename onto it is a change event like a write, so
reload keeps working. I will check this in a test (below).

## Files

- `src/lib/Coral.Configuration/Configuration.cs`: atomic write, create-once, shared configuration root.
- `src/lib/Coral.Configuration/Migrator/ConfigMigration.cs`: no change expected (it already calls `WriteOwnerOnly`).
- `tests/lib/Coral.Services.Tests/ConfigurationWriteTests.cs` (new), or in the existing `ConfigurationLocationTests`.

## How I will test it

- New unit tests, each in its own temp folder (they use `WriteOwnerOnly` and the create-once helper directly, never
  the static configuration):
  - A writer rewrites a file with `WriteOwnerOnly` many times while a reader reads it in a loop; every read parses as
    JSON. Bounded by a count of writes, no sleeps.
  - Many threads call the create-once helper on the same path at once; exactly one wins, the file parses, and no
    `.tmp` files are left.
  - The file is 0600 after a write (non-Windows).
  - Create-once leaves an existing file as it is.
- `/job/work/repro` 100 times on the branch: expect 0 of 100 failing (29 of 100 on main).
- Run `dotnet test tests/lib/Coral.Services.Tests` 20 times in a row in the box with no failure, and put the count in
  the PR.
- `dotnet build` and the other `tests/lib` projects once.

## Open questions

- Two processes with the same data folder (rare) are covered by the same create-once move. I won't add more for that.
- Leftover `.tmp` files after a crash mid-write: they are small and named `config.json.*.tmp`. I won't clean them up
  on start unless you want that.
