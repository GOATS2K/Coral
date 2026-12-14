# kiruna in Coral

`areas.yml` says which areas kiruna runs Coral's tasks in, their image and setup script, and their services.

## The `coral` scratch server (server and web areas)

Every run in the server and web areas gets its own Coral server with real music, next to the box on the run's
network: `http://coral:5000`, also in the box as `$KIRUNA_SERVICE_CORAL_URL`. It is thrown away when the run ends.

- **Image**: `ghcr.io/goats2k/coral:latest`, main's server built from the repo's `Dockerfile` by
  `.github/workflows/server-image.yml`. kiruna can't build images, so it is main's code, not the task's. To test your
  own API changes, run your branch's server in the box (see CLAUDE.md) and use `coral` for real data.
- **Data**: the machine's `coral-lib` test data (`testData:` in its machine.yml; only saturn has it for now, so these
  areas only run there). `music/` (34 albums, 288 FLAC tracks) is mounted read-only at `/music`, where the library
  was registered; `config/` (config.json) and `data/` (coral.db with one user, `kiruna`, embeddings for every track,
  the embedding model, artwork) are copied for each run, so a run may change them.
- **Sign in without a password**: from the box, `POST /api/auth/local`. The run network is private, so it counts as
  the local network, and `CORAL_Auth__TrustedHostNames__0=coral` lets the `coral` host name sign in. No password is in
  the repo.

  ```bash
  TOKEN=$(curl -s -X POST "$KIRUNA_SERVICE_CORAL_URL/api/auth/local" -H 'Content-Type: application/json' \
    -d '{"device":{"name":"agent","type":"Native","os":"Linux"}}' | bun -e 'console.info(JSON.parse(await Bun.stdin.text()).accessToken)')
  curl -s -H "Authorization: Bearer $TOKEN" "$KIRUNA_SERVICE_CORAL_URL/api/albums/all"
  ```

- **Web**: `bun dev` in src/clients/Coral.Web proxies to `$KIRUNA_SERVICE_CORAL_URL` when `CORAL_API` isn't set. In a
  box (`KIRUNA=1`) the proxy sends the API's own origin, so the page signs in by itself, and kiruna-render shows real
  albums and covers.
- **Check it**: `bun .kiruna/check-coral-service.ts` (health, sign-in, 34 albums, recommendations for an album).

### By hand, on a machine with the test data

```bash
LIB=/path/to/kiruna-testdata/coral          # saturn: C:/kiruna-testdata/coral
RUN=$(mktemp -d) && cp -a "$LIB/config" "$LIB/data" "$RUN/"
docker pull ghcr.io/goats2k/coral:latest
docker run --rm -d --name coral-scratch -p 127.0.0.1:5098:5000 \
  -v "$LIB/music:/music:ro" -v "$RUN/config:/config" -v "$RUN/data:/data" \
  -e CORAL_Auth__TrustedHostNames__0=coral ghcr.io/goats2k/coral:latest
bun .kiruna/check-coral-service.ts http://127.0.0.1:5098
docker rm -f coral-scratch && rm -rf "$RUN"
```

Use any free port, never 5031 (the real server).

### Keeping the image current

`docker run` only pulls an image that isn't on the machine yet, and kiruna services have no pull policy. After main
changes the server, run `docker pull ghcr.io/goats2k/coral:latest` on the machine.
