import { describe, expect, test } from 'bun:test'
import { ListenedTime, threshold } from '../../../src/clients/Coral.Web/src/player/listened'
import { Plays, type PlayFrom } from '../../../src/clients/Coral.Web/src/player/plays'

/** Reports every 0.25 s from `from` for `seconds`, as timeupdate does while playing. */
function play(t: { heard: (x: number) => void }, from: number, seconds: number) {
  for (let i = 0; i <= seconds * 4; i++) t.heard(from + i / 4)
  return from + seconds
}

describe('ListenedTime', () => {
  test('plain play', () => {
    const t = new ListenedTime()
    play(t, 0, 10)
    expect(t.seconds).toBe(10)
  })
  test('a pause adds nothing', () => {
    const t = new ListenedTime()
    const at = play(t, 0, 5)
    // Paused: no reports for a while, then the same time again.
    play(t, at, 5)
    expect(t.seconds).toBe(10)
  })
  test('a seek forward adds nothing', () => {
    const t = new ListenedTime()
    play(t, 0, 5)
    t.jump()
    play(t, 100, 5)
    expect(t.seconds).toBe(10)
  })
  test('a short seek forward adds nothing', () => {
    const t = new ListenedTime()
    play(t, 0, 5)
    t.jump()
    play(t, 6, 5)
    expect(t.seconds).toBe(10)
  })
  test('a seek back adds the time heard again', () => {
    const t = new ListenedTime()
    play(t, 0, 20)
    t.jump()
    play(t, 2, 5)
    expect(t.seconds).toBe(25)
  })
  test('a late report from before a seek adds nothing', () => {
    const t = new ListenedTime()
    play(t, 0, 5)
    t.heard(50)
    t.heard(5.25)
    t.heard(5.5)
    expect(t.seconds).toBe(5)
  })
  test('a gapless join splits the step that crosses it', () => {
    const a = new ListenedTime()
    play(a, 0, 10)
    a.heard(10.2) // the old track ends at 10.1
    const b = a.split(10.1)
    play(b, 10.2, 5)
    expect(a.seconds).toBe(10)
    expect(b.seconds).toBe(5)
    // Together: all of it, nothing twice.
    expect((a as unknown as { total: number }).total + (b as unknown as { total: number }).total).toBeCloseTo(15.2)
  })
  test('a join reached before the next report fills up to it', () => {
    const a = new ListenedTime()
    play(a, 0, 9.75)
    const b = a.split(10.1)
    play(b, 10.1, 2)
    expect((a as unknown as { total: number }).total).toBeCloseTo(10.1)
    expect(b.seconds).toBe(2)
  })
  test('threshold: half the track or 4 minutes', () => {
    expect(threshold(200)).toBe(100)
    expect(threshold(201)).toBe(101)
    expect(threshold(600)).toBe(240)
  })
})

function fake(opts: { failLog?: boolean; failReport?: boolean } = {}) {
  const calls: string[] = []
  const logs: unknown[][] = []
  const froms: (PlayFrom | null)[] = []
  let n = 0
  let release = () => {}
  const held = new Promise<void>((r) => { release = r })
  let hold = false
  const plays = new Plays({
    log: async (id, trackId, from) => {
      froms.push(from)
      if (hold) await held
      calls.push(`POST ${id} ${trackId}`)
      if (opts.failLog) throw new Error('down')
    },
    report: async (id, s) => {
      calls.push(`PUT ${id} ${s}`)
      if (opts.failReport) throw new Error('down')
    },
  }, () => `p${++n}`, (...a) => logs.push(a))
  const flush = () => new Promise((r) => setTimeout(r, 0))
  return { plays, calls, logs, froms, flush, hold: () => { hold = true }, release: () => release() }
}

describe('Plays', () => {
  test('each play logs where it started, with its seed', async () => {
    const f = fake()
    f.plays.start('a', { playlistId: null, seedTrackId: 's', seedPlaylistId: null }, 300)
    f.plays.start('b', { playlistId: 'mix', seedTrackId: null, seedPlaylistId: 'mix' }, 300)
    f.plays.start('c', null, 300)
    await f.flush()
    expect(f.calls.filter((c) => c.startsWith('POST'))).toEqual(['POST p1 a', 'POST p2 b', 'POST p3 c'])
    expect(f.froms).toEqual([
      { playlistId: null, seedTrackId: 's', seedPlaylistId: null },
      { playlistId: 'mix', seedTrackId: null, seedPlaylistId: 'mix' },
      null,
    ])
  })
  test('pause reports the seconds heard', async () => {
    const f = fake()
    f.plays.start('a', null, 300)
    play(f.plays, 0, 10)
    f.plays.report()
    await f.flush()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 10'])
  })
  test('pauses: two reports, the second is the total', async () => {
    const f = fake()
    f.plays.start('a', null, 300)
    const at = play(f.plays, 0, 5)
    f.plays.report()
    play(f.plays, at, 5)
    f.plays.report()
    f.plays.report()
    await f.flush()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 5', 'PUT p1 10'])
  })
  test('seeks forward and back', async () => {
    const f = fake()
    f.plays.start('a', null, 300)
    play(f.plays, 0, 20)
    f.plays.jump()
    play(f.plays, 2, 5)
    f.plays.jump()
    play(f.plays, 100, 5)
    await f.plays.end()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 30'])
  })
  test('skip after 3 s: the play ends with 3 and the next has a new id', async () => {
    const f = fake()
    f.plays.start('a', null, 300)
    play(f.plays, 0, 3)
    f.plays.start('b', null, 300)
    await f.flush()
    expect(f.calls).toEqual(['POST p1 a', 'POST p2 b', 'PUT p1 3'])
    expect(f.plays.id).toBe('p2')
  })
  test('the threshold is reported once, when it is reached', async () => {
    const f = fake()
    f.plays.start('a', null, 200)
    play(f.plays, 0, 99.75)
    await f.flush()
    expect(f.calls).toEqual(['POST p1 a'])
    play(f.plays, 99.75, 20)
    await f.flush()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 100'])
    await f.plays.end()
    expect(f.calls.at(-1)).toBe('PUT p1 119')
  })
  test('a long track counts at 4 minutes', async () => {
    const f = fake()
    f.plays.start('a', null, 600)
    play(f.plays, 0, 241)
    await f.flush()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 240'])
  })
  test('repeat one: each loop is a new play', async () => {
    const f = fake()
    f.plays.start('a', null, 4)
    play(f.plays, 0, 4)
    await f.plays.end()
    f.plays.jump()
    f.plays.start('a', null, 4)
    play(f.plays, 0, 4)
    await f.plays.end()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 2', 'PUT p1 4', 'POST p2 a', 'PUT p2 2', 'PUT p2 4'])
  })
  test('a gapless join: the next play carries the time after the join', async () => {
    const f = fake()
    f.plays.start('a', null, 10)
    play(f.plays, 0, 10.25)
    f.plays.start('b', null, 10, f.plays.split(10))
    play(f.plays, 10.25, 3.75)
    await f.plays.end()
    expect(f.calls).toEqual(['POST p1 a', 'POST p2 b', 'PUT p1 5', 'PUT p1 10', 'PUT p2 4'])
  })
  test('a failed POST: logged, and the play sends no PUT', async () => {
    const f = fake({ failLog: true })
    f.plays.start('a', null, 300)
    play(f.plays, 0, 10)
    await f.plays.end()
    expect(f.calls).toEqual(['POST p1 a'])
    expect(f.logs[0][0]).toBe('[player] Play log failed')
  })
  test('a failed PUT is logged, and the next report still goes', async () => {
    const f = fake({ failReport: true })
    f.plays.start('a', null, 300)
    play(f.plays, 0, 5)
    f.plays.report()
    play(f.plays, 5, 5)
    await f.plays.end()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 5', 'PUT p1 10'])
    expect(f.logs.map((l) => l[0])).toEqual(['[player] Play time report failed', '[player] Play time report failed'])
  })
  test('a PUT waits for its POST', async () => {
    const f = fake()
    f.hold()
    f.plays.start('a', null, 300)
    play(f.plays, 0, 5)
    f.plays.report()
    await f.flush()
    expect(f.calls).toEqual([])
    f.release()
    await f.plays.end()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 5'])
  })
  test('after the end, reports go nowhere', async () => {
    const f = fake()
    f.plays.start('a', null, 300)
    play(f.plays, 0, 5)
    await f.plays.end()
    play(f.plays, 5, 5)
    f.plays.report()
    await f.flush()
    expect(f.calls).toEqual(['POST p1 a', 'PUT p1 5'])
  })
})
