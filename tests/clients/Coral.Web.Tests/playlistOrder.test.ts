import { describe, expect, test } from 'bun:test'
import { arrange, matchEntries, movesBetween, type QueueEntry } from '../../../src/clients/Coral.Web/src/player/playlistOrder'

// The same cases as the desktop app's PlaylistOrderTests. Digits are the playlist's tracks, letters are other entries
// (Play next, Add to queue), and * marks the playing one.
const entry = (c: string) => ({ id: `e${c}`, track: { id: c } })
const from = (c: string, more: Partial<QueueEntry> = {}): QueueEntry => ({ key: c, track: { id: c }, playlistId: 'p', ...more })

describe('arrange', () => {
  test.each([
    // A playlist track plays
    ['1*2345', '15234', '1*5234'],
    ['123*45', '12453', '12453*'], // the playing row to the last place
    ['123*45', '31245', '3*1245'], // and to the first
    ['123*45', '23451', '23*451'], // a played one below it plays again
    ['123*45', '51234', '5123*4'], // one to come above it is passed
    // Play next stays next, Add to queue stays last
    ['1*A2345', '15234', '1*A5234'],
    ['1*AB2345', '23145', '231*AB45'],
    ['1*AB2345', '23451', '23451*AB'],
    ['12*345AB', '13452', '13452*AB'],
    ['12*345AB', '21345', '2*1345AB'],
    ['12*A345B', '23451', '2*A3451B'],
    ['12345*A', '51234', '5*A1234'],
    // In between, and already played
    ['1*23X45', '12453', '1*24X53'],
    ['1*23X45', '23451', '23451*X'],
    ['1X2*345', '21345', 'X2*1345'],
    // Another entry plays: played and coming tracks are ordered on their own
    ['1A*2345', '15234', '1A*5234'],
    ['1A*2345', '23451', '1A*2345'],
    ['12A*B345', '21543', '21A*B543'],
    // Up next in the user's own order takes the playlist's
    ['1*5324', '14235', '1*4235'],
    // Nothing plays
    ['12345', '54321', '54321'],
    // A track that left the playlist, and one that isn't in the queue
    ['1*2345', '1543', '1*2543'],
    ['1*234', '146532', '1*432'],
  ])('%s with the playlist %s is %s', (queue, playlist, expected) => {
    const playing = queue[queue.indexOf('*') - 1]
    const items = [...queue.replace('*', '')].map((c) => /\d/.test(c) ? from(c, { entryId: `e${c}` }) : from(c, { added: true }))
    expect(arrange(items, playing, [...playlist].map(entry)).map((q) => q.key + (q.key === playing ? '*' : '')).join('')).toBe(expected)
  })
})

describe('matchEntries', () => {
  const ids = (items: QueueEntry[], entries: string[]) =>
    matchEntries(items, 'p', entries.map((id) => ({ id, track: { id: id[0] } }))).map((q) => q.entryId)

  test('two copies take their entries in order, and one that knows its entry keeps it', () => {
    expect(ids([from('a'), from('b'), from('a')], ['a1', 'b1', 'a2'])).toEqual(['a1', 'b1', 'a2'])
    expect(ids([from('a', { entryId: 'a2' }), from('a'), from('a')], ['a1', 'b1', 'a2', 'a3'])).toEqual(['a2', 'a1', 'a3'])
  })
  test('none for Play next, autoplay, another playlist and a track that left', () => {
    expect(ids([from('a', { added: true }), from('a', { auto: true }), from('a', { playlistId: 'q' }), from('c'), from('a')], ['a1', 'a2']))
      .toEqual([undefined, undefined, undefined, undefined, 'a1'])
  })
})

describe('movesBetween', () => {
  const run = (from: string, to: string) => {
    const now = [...from]
    const moves = movesBetween(now, [...to])
    for (const m of moves) {
      now.splice(now.indexOf(m.key), 1)
      now.splice(m.after === null ? 0 : now.indexOf(m.after) + 1, 0, m.key)
    }
    return { end: now.join(''), moves: moves.length }
  }
  test.each([['12345', '12345', 0], ['12345', '15234', 1], ['12345', '13425', 1], ['12345', '23451', 1], ['12345', '51234', 1]])(
    '%s to %s takes %i', (from, to, moves) => { expect(run(from, to)).toEqual({ end: to, moves }) })
  test('any order is reached', () => {
    for (const to of ['54321', '21435', '35142', '45123', '41352']) expect(run('12345', to).end).toBe(to)
  })
})
