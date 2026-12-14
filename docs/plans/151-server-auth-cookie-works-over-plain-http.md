# #151 Server: auth cookie works over plain http in dev/scratch; a failed embedding model download doesn't stop the API

## Goal

1. A browser that opens Coral over plain http (kiruna-render on the box's host name through the web dev server's
   proxy to the `coral` scratch service) keeps the sign-in cookie, so the web app stays signed in. Real https
   deployments keep `Secure` on the cookie, also behind a TLS-terminating proxy.
2. If the embedding model can't be downloaded at startup, the API keeps serving. The worker logs the failure and
   retries with backoff; recommendations say "not analysed yet" as they already do for tracks without embeddings.

## What's there today

- `src/server/Coral.Api/CoralServer.cs:121`: `Cookie.SecurePolicy` is `Always` when the environment is
  `Production`, else `SameAsRequest`. The Docker image (`Dockerfile`) sets `ASPNETCORE_ENVIRONMENT=Production` and
  listens on plain http :5000, so the `coral` service always sends `Secure`. A browser on `http://<box-host>:5173`
  drops it (only `localhost` counts as a secure context), so `POST /api/auth/local` answers 200 and the next call 401s.
- The server has no `UseForwardedHeaders`. Controllers read `X-Forwarded-Proto` themselves
  (`StreamController`, `DownloadsController`, `LastFmController`). So behind a reverse proxy `Request.IsHttps` is
  false even for real https users: switching production to `SameAsRequest` alone would drop `Secure` there.
- `src/server/Coral.Api/Workers/EmbeddingWorker.cs:68` awaits `InferenceService.EnsureModelExists` with no catch.
  An `HttpRequestException` (or the SHA-256 mismatch `InvalidOperationException`) faults `ExecuteAsync`, and .NET's
  default `BackgroundServiceExceptionBehavior.StopHost` stops the whole API.
- `EmbeddingChannel` is unbounded, so jobs queued while the model is missing just wait in it.

## What changes

### 1. Auth cookie

- New **`Auth:AllowHttpCookies`** (bool, default `false`) in
  `src/lib/Coral.Configuration/Models/ServerConfiguration.cs`, with a doc comment: only for test servers reached over
  plain http by a host name; never needed for https or `localhost`.
- A small `AuthCookieBuilder : CookieBuilder` (`src/server/Coral.Api/Auth/AuthCookieBuilder.cs`, or wherever the API's
  auth helpers live) that overrides `Build(HttpContext, DateTimeOffset)` and sets `Secure`:
  - Production with `AllowHttpCookies` off (the default): always `Secure`, as today.
  - Otherwise (Development, or `AllowHttpCookies` on): `Secure` when the request is https, i.e. `Request.IsHttps`
    or `X-Forwarded-Proto` is `https` (the same header the controllers already trust).
  A builder, not the `OnSigningIn` event, because sliding-expiration renewals rebuild the cookie from
  `Options.Cookie` without that event.
- `CoralServer.cs` assigns it to `cookieOptions.Cookie`, keeping name, HttpOnly and SameSite as they are.
- `.kiruna/areas.yml` sets `CORAL_Auth__AllowHttpCookies: "true"` on the `coral` service, and `.kiruna/README.md`
  says why. (The service runs main's image, so this takes effect once the branch is merged and the image rebuilt.)

### 2. Embedding model download

- New interface `IEmbeddingModelDownloader { Task EnsureModelExists(CancellationToken) }` in Coral.Services;
  `InferenceService` implements it and DI registers it as the same singleton
  (`src/server/Coral.Api/ServiceCollectionExtensions.cs`). This is the seam the test swaps.
- `EmbeddingWorker` takes `IEmbeddingModelDownloader` and `TimeProvider` (already registered). Before the loops it
  retries: on failure it logs a warning with the reason and the next try time, waits
  30 s, 1 min, 2 min … capped at 1 h (`Task.Delay(delay, timeProvider, stoppingToken)`), and tries again. Shutdown
  during the wait returns quietly. Once the model is there the loops start and the queued jobs run.
- Nothing else changes, including `/api/health`: tracks without embeddings already answer "not analysed yet". `EmbeddingService.Unavailable`
  (storage problems) is not reused, because it makes the prefetcher drop jobs for good.

## Files

- `src/server/Coral.Api/CoralServer.cs`
- `src/server/Coral.Api/Auth/AuthCookieBuilder.cs` (new)
- `src/lib/Coral.Configuration/Models/ServerConfiguration.cs`
- `src/server/Coral.Api/Workers/EmbeddingWorker.cs`
- `src/lib/Coral.Services/InferenceService.cs` (+ `IEmbeddingModelDownloader`)
- `src/server/Coral.Api/ServiceCollectionExtensions.cs`
- `tests/lib/Coral.Api.Tests/AuthCookieBuilderTests.cs`, `EmbeddingWorkerModelDownloadTests.cs` (new);
  `Coral.Api.Tests.csproj` gets `Microsoft.Extensions.TimeProvider.Testing` and `NSubstitute`
- `.kiruna/areas.yml`, `.kiruna/README.md`

## Tests

- **Cookie (unit, `DefaultHttpContext`)**: Production + default → `Secure` over http and https; Production +
  `AllowHttpCookies` → not `Secure` over http, `Secure` over https and with `X-Forwarded-Proto: https`;
  Development → follows the request the same way.
- **Worker (unit)**: a real generic host with `EmbeddingWorker`, a downloader that throws `HttpRequestException`,
  substitutes for the channel/embedding service, and a `FakeTimeProvider`. Start the host; assert the downloader was
  called, `ApplicationStopping` didn't fire and the worker's `ExecuteTask` isn't faulted; advance 30 s → a second
  call, then 1 min → a third. A second test: the downloader succeeds on try 2 and a queued job then reaches
  `RunInference`/the embedding service (or at least the loops start).
- **By hand**: a scratch API (`ASPNETCORE_ENVIRONMENT=Production`, `CORAL_Auth__AllowHttpCookies=true`,
  `dotnet run --no-launch-profile` on a free port, own data folder): `curl -i POST /api/auth/local` shows no
  `secure` in `Set-Cookie`; without the switch it shows `secure`. Then the web dev server pointed at it
  (`CORAL_API`) and kiruna-render show the signed-in library. In this box the model download may fail like on the
  Mac host; the API must stay up with the warning in the log. `dotnet test tests/lib/Coral.Api.Tests`.

## Open questions

- Name of the switch: `Auth:AllowHttpCookies` assumed. Production behaviour without it is unchanged.
- Health check: no change. The task doesn't ask for one, and `/api/health` is anonymous, so it shows only fixed,
  friendly lines (CoralServer.cs `MapHealthChecks`), never a path or exception text. The failure reason goes only to
  the server log. A later task could add a fixed line such as "Embedding model not downloaded yet".
- Backoff cap of 1 h assumed; a server restart retries at once anyway.
