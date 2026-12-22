# 432: main is red: SetupTests' fake answers lack the fields 418 made required

## Goal
Make "Build and Test" green on main again. Run 50963682615 (7e61f9db) fails 19 tests, all in
`Coral.Desktop.Tests.SetupTests`. 418 made `InstanceId` (AuthStatusResponse) and `HasPassword` (UserDto)
`required` in `src/clients/Coral.Desktop/Api/Models.g.cs`. The hand-written JSON in 414's SetupTests.cs has neither,
so System.Text.Json throws on every status and register answer.

## What changes
Only `tests/clients/Coral.Desktop.Tests/SetupTests.cs`, as `SignInLocalTests.cs` already does it:
- `LoginBody`: the user gets `"hasPassword":true`.
- `GET /api/Auth/status` answer: add `"instanceId":"test"`.

No change to Models.g.cs or the app.

## Other tests from 414 (checked)
- `SetupViewTests`: uses `ViewShell.Create` and NSubstitute with typed DTOs. A missing required member would not
  compile, and CI shows it passing.
- `SetupEnterTests`: no fake JSON. Passes in CI.
- `SetupLiveTests`: talks to a real server (skipped without `CORAL_SETUP_SERVER`). The real server sends both fields.
- `SignInLocalTests`, `SignInViewTests`: already send `instanceId` and `hasPassword`.
- A grep of the test project finds no other JSON for AuthStatusResponse or UserDto.

## How to test
- `dotnet test tests/clients/Coral.Desktop.Tests` (the whole project): all pass, SetupTests' 19 included.
- After push, check that "Build and Test" goes green with `kiruna-ci`.

## Open questions
None.
