import { describe, expect, test } from 'bun:test'
import { upNext } from '../../../src/clients/Coral.Web/src/player/upNext'

const q = ['a', 'b', 'c', 'd']

describe('upNext', () => {
  test('the next entries in order', () => {
    expect(upNext(q, 0, null, 'off', 2)).toEqual(['b', 'c'])
    expect(upNext(q, 2, null, 'off', 2)).toEqual(['d'])
    expect(upNext(q, 3, null, 'off', 2)).toEqual([])
  })
  test('repeat all wraps to the start', () => {
    expect(upNext(q, 3, null, 'all', 2)).toEqual(['a', 'b'])
    expect(upNext(['a'], 0, null, 'all', 2)).toEqual(['a'])
  })
  test('repeat one plays the current entry again', () => {
    expect(upNext(q, 1, null, 'one', 2)).toEqual(['b', 'b'])
  })
  test('after an interlude the queue carries on', () => {
    expect(upNext(q, 1, 'x', 'off', 2)).toEqual(['c', 'd'])
    expect(upNext(q, 1, 'x', 'one', 2)).toEqual(['c', 'c'])
    expect(upNext(q, 3, 'x', 'off', 2)).toEqual([])
    expect(upNext(q, 3, 'x', 'all', 1)).toEqual(['a'])
  })
  test('nothing for an empty queue', () => {
    expect(upNext([], -1, null, 'all', 2)).toEqual([])
  })
})
