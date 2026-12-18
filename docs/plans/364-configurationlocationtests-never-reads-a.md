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
- New first-write path for `EnsureConfigurationCreated` (`CreateOwnerOnly`): write the temp file, then put it in place
  only if `config.json` is missing. On Windows that is `File.Move(temp, path, overwrite: false)`. On Unix, .NET's move
  without overwrite checks for the target and then renames, so two callers can both pass the check; it uses
  `File.CreateHardLink(path, temp)` (link(2) fails if the path exists), and falls back to the move on a file system
  without hard links. If another thread or process created `config.json` first, we delete our temp file and use
  theirs. So the first config (and its JWT secret) is written
  once, and every caller reads the same one.
- `GetConfiguration()` builds the configuration, then keeps the first one stored with
  `Interlocked.CompareExchange`, so all callers share one `IConfigurationRoot` (one file watcher). No lock.

No test-side change is needed for the fix. The tests keep sharing one scratch folder per run, which is how a server
uses it.

### Windows

On Windows, replacing a file (`MoveFileEx` with replace, and `File.Replace` too) fails with a sharing `IOException`
while another handle has the target open without `FILE_SHARE_DELETE`. Today's readers all open it that way:

- `File.ReadAllBytes` in `UpdateOutdatedConfiguration` and `ConfigMigration` (`FileShare.Read`), and `File.Copy` for
  the migration backup.
- The configuration's JSON source. I read the .NET source: `FileConfigurationProvider.OpenRead` opens a
  `PhysicalFileInfo` with `FileShare.ReadWrite` (no `Delete`); other file infos go through `CreateReadStream`.

`File.Replace` has the same limit, so it does not help. Fix it on the reading side, with no retries:

- A helper `ApplicationConfiguration.ReadConfigurationBytes(path)` opens with
  `FileShare.ReadWrite | FileShare.Delete`. `UpdateOutdatedConfiguration`, `ConfigMigration` and the shared-config
  copy in `EnsureConfigurationCreated` use it. The migration backup is written from those bytes (via
  `WriteOwnerOnly`), so `File.Copy` no longer opens the live file.
- `GetConfiguration()` passes a small `IFileProvider` to `AddJsonFile` (`ShareDeleteFileProvider`, in
  Coral.Configuration). It wraps `PhysicalFileProvider` for `Watch` and directory listing. Its `IFileInfo` is a
  separate type, so the provider calls its `CreateReadStream`, which opens with `FileShare.ReadWrite | FileShare.Delete`.

With every reader allowing delete, a replace on Windows succeeds while a read is open. The open reader keeps reading
the old file, which is the same result as on Linux. The tests below run the reader-writer test with these readers, so
they cover Windows when run there.

There is no Windows test job in CI (`dotnet.yml` runs on ubuntu). I can't run Windows in the box. The PR will say the
Windows path is covered by the share mode and by the tests, and that the tests were run on Linux only.

### Reload

Note: `AddJsonFile(..., reloadOnChange: true)` watches the file. A rename onto it is a change event like a write, so
reload keeps working. I will check this in a test (below).

## Files

- `src/lib/Coral.Configuration/Configuration.cs`: atomic write, create-once, shared configuration root.
- `src/lib/Coral.Configuration/Migrator/ConfigMigration.cs`: read with the share-delete helper, write the backup from
  those bytes.
- `src/lib/Coral.Configuration/ShareDeleteFileProvider.cs` (new): file provider for the JSON source.
- `tests/lib/Coral.Services.Tests/ConfigurationWriteTests.cs` (new), or in the existing `ConfigurationLocationTests`.

## How I will test it

- New unit tests, each in its own temp folder (they use `WriteOwnerOnly` and the create-once helper directly, never
  the static configuration):
  - A writer rewrites a file with `WriteOwnerOnly` many times while readers read it in a loop, through
    `ReadConfigurationBytes` and through a `ConfigurationBuilder` with `ShareDeleteFileProvider`. Every read parses
    and no write throws. Bounded by a count of writes, no sleeps. On Windows this is the share-mode test.
  - A write succeeds while a stream from `ShareDeleteFileProvider` is still open, and that stream still reads the old
    contents.
  - After a write, a configuration built with `reloadOnChange` and `ShareDeleteFileProvider` shows the new value. It
    waits on the change token's callback with a timeout, no sleeps. The box uses the polling watcher
    (`DOTNET_USE_POLLING_FILE_WATCHER`), which compares write times, so the test ages the first file first.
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
- Windows is not tested in CI. Should I add a `windows-latest` job for `Coral.Services.Tests`? I won't, unless you ask.
- Leftover `.tmp` files after a crash mid-write: they are small and named `config.json.*.tmp`. I won't clean them up
  on start unless you want that.
