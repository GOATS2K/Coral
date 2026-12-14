// Checks kiruna's coral scratch service (.kiruna/README.md): health, sign-in without a password, the coral-lib
// library and recommendations. Usage: bun .kiruna/check-coral-service.ts [url] [albums]
// url defaults to $KIRUNA_SERVICE_CORAL_URL. coral-lib differs per machine, so it reports the album count and only
// requires some; pass albums to require an exact count. Exits 1 when a check fails.
const base = (process.argv[2] ?? process.env.KIRUNA_SERVICE_CORAL_URL ?? '').replace(/\/$/, '')
const expected = process.argv[3] === undefined ? null : Number(process.argv[3])
if (!base) {
  console.error('No server: pass its URL or set KIRUNA_SERVICE_CORAL_URL')
  process.exit(2)
}

let failed = false
const check = (name: string, ok: boolean, detail: string) => {
  console.info(`${ok ? 'ok  ' : 'FAIL'} ${name}: ${detail}`)
  if (!ok) failed = true
}

const health = await fetch(`${base}/api/health`)
const healthText = (await health.text()).trim()
check('health', health.status === 200 && healthText.startsWith('Healthy'), `${health.status} ${healthText.replace(/\n/g, '; ')}`)

const signIn = await fetch(`${base}/api/auth/local`, {
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify({ device: { name: 'kiruna check', type: 'Native', os: 'Linux' } }),
})
const session = (await signIn.json().catch(() => ({}))) as { accessToken?: string; user?: { username?: string }; error?: string }
check('POST /api/auth/local', signIn.status === 200 && !!session.accessToken, `${signIn.status} ${session.user?.username ?? session.error ?? ''}`)
if (!session.accessToken) process.exit(1)
const auth = { headers: { Authorization: `Bearer ${session.accessToken}` } }

const albumsResponse = await fetch(`${base}/api/albums/all`, auth)
const albums = (await albumsResponse.json().catch(() => [])) as { id: string; name: string }[]
const countOk = expected === null ? albums.length > 0 : albums.length === expected
check('GET /api/albums/all', albumsResponse.status === 200 && countOk, `${albumsResponse.status}, ${albums.length} albums${expected === null ? '' : ` (expected ${expected})`}`)

// 404 means that album has no recommendations, so try a few.
let found: string | null = null
const tried: string[] = []
for (const album of albums.slice(0, 10)) {
  const recs = await fetch(`${base}/api/albums/${album.id}/recommendations`, auth)
  const list = (await recs.json().catch(() => null)) as unknown[] | null
  if (recs.status === 200 && Array.isArray(list)) {
    found = `200, ${list.length} for "${album.name}"`
    break
  }
  tried.push(`${recs.status} for "${album.name}"`)
}
check('GET /api/albums/{id}/recommendations', found !== null, found ?? (tried.length ? tried.join(', ') : 'no album to ask for'))

process.exit(failed ? 1 : 0)
