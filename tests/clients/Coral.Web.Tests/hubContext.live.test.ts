import { afterAll, describe, expect, test } from 'bun:test'
import { HubConnectionBuilder, type HubConnection } from '../../../src/clients/Coral.Web/node_modules/@microsoft/signalr'
import { contextDto, fromContextDto } from '../../../src/clients/Coral.Web/src/remote/context'
import type { PlaybackCommand, PlaybackState, PlaybackStateReport } from '../../../src/clients/Coral.Web/src/remote/types'

/**
 * The web's search context against a real /hubs/playback: one device plays from a search and reports it, the other
 * sees it and sends a PlayTracks command from the same search. Opt-in: set CORAL_HUB_SERVER (a kiruna box uses its
 * coral service). The server signs in with no password (POST /api/auth/local).
 */
const server = process.env.CORAL_HUB_SERVER ?? process.env.KIRUNA_SERVICE_CORAL_URL

/** A new device: the test removes it at the end, so the user's list stays the same. */
async function signIn(slot: string) {
  const res = await fetch(`${server}/api/auth/local`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ device: { name: `Web hub test ${slot}`, type: 'Native', os: 'Linux' } }),
  })
  if (!res.ok) throw new Error(`sign in: ${res.status} ${await res.text()}`)
  const login = await res.json() as { accessToken: string; deviceId: string }
  devices.push({ id: login.deviceId, token: login.accessToken })
  const conn = new HubConnectionBuilder().withUrl(`${server}/hubs/playback`, { accessTokenFactory: () => login.accessToken }).build()
  return { token: login.accessToken, conn }
}

/** The next message of this name that matches. */
function next<T>(conn: HubConnection, method: string, match: (m: T) => boolean) {
  return new Promise<T>((resolve) => {
    const handler = (m: T) => { if (match(m)) { conn.off(method, handler); resolve(m) } }
    conn.on(method, handler)
  })
}

const search = { kind: 'search', id: 'break' } as const
const connections: HubConnection[] = []
const devices: { id: string; token: string }[] = []
afterAll(async () => {
  await Promise.all(connections.map((c) => c.stop()))
  for (const d of devices)
    await fetch(`${server}/api/Devices/${d.id}`, { method: 'DELETE', headers: { authorization: `Bearer ${d.token}` } })
})

describe.skipIf(!server)('a search context on the real hub', () => {
  test('a state report and a PlayTracks command from a search are accepted', async () => {
    const player = await signIn('a')
    const remote = await signIn('b')
    connections.push(player.conn, remote.conn)
    await player.conn.start()
    await remote.conn.start()
    await player.conn.invoke('Register', true, true)
    await remote.conn.invoke('Register', true, true)

    const found = await fetch(`${server}/api/search?query=a`, { headers: { authorization: `Bearer ${player.token}` } })
    const trackId = ((await found.json()) as { data: { tracks: { id: string }[] } }).data.tracks[0].id

    // The player plays from a search: the remote learns it, and the search comes back with its text
    const seen = next<PlaybackState>(remote.conn, 'StateChanged', (s) => s.context?.kind === 'Search')
    const report: PlaybackStateReport = {
      currentItemId: null, interlude: null, isPlaying: true, positionMs: 0, shuffle: false, unshuffledOrder: null,
      repeat: 'Off', autoplay: false, volume: 1, context: contextDto(search), transferId: null,
    }
    await player.conn.invoke('ReportState', report)
    expect(fromContextDto((await seen).context)).toEqual(search)

    // The remote plays tracks from a search: the player gets the command with the search
    const command = next<PlaybackCommand>(player.conn, 'ExecuteCommand', (c) => c.kind === 'PlayTracks')
    await remote.conn.invoke('Command', { kind: 'PlayTracks', trackIds: [trackId], startIndex: 0, context: contextDto(search) })
    const got = await command
    expect(got.trackIds).toEqual([trackId])
    expect(fromContextDto(got.context)).toEqual(search)

    await player.conn.invoke('ReportState', { ...report, isPlaying: false })
  }, 15000)
})
