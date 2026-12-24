import { describe, expect, test } from 'bun:test'
import { analysisNotice, stopAfterMs } from '../../../src/clients/Coral.Web/src/lib/analysisNotice'

const status = (analysedTracks: number, remainingTracks: number, analysing = true) =>
  ({ analysing, analysedTracks, remainingTracks, totalTracks: analysedTracks + remainingTracks })
const run = (s: ReturnType<typeof status>, shown = false, closed = false, idleMs = 0) => analysisNotice({ status: s, shown, closed, idleMs })

describe('Home card for the first sound analysis', () => {
  test('appears for a first analysis', () => {
    expect(run(status(0, 27_000))).toEqual({ show: true, shown: true })
  })

  test('does not appear for a few new tracks', () => {
    expect(run(status(27_000, 40))).toEqual({ show: false, shown: false })
    expect(run(status(0, 99))).toEqual({ show: false, shown: false })
  })

  test('does not appear for a new folder on a big library', () => {
    expect(run(status(27_000, 2_000))).toEqual({ show: false, shown: false })
  })

  test('does not appear while analysis cannot run', () => {
    expect(run(status(0, 27_000, false), false, false, stopAfterMs * 10)).toEqual({ show: false, shown: false })
    expect(run(status(0, 27_000, false))).toEqual({ show: false, shown: false })
  })

  test('once it appeared it stays past the halfway point, also after a reload', () => {
    expect(run(status(20_000, 7_000), true)).toEqual({ show: true, shown: true })
  })

  test('stays through a short pause and goes after a minute of it', () => {
    expect(run(status(20_000, 7_000, false), true, false, 5_000).show).toBe(true)
    expect(run(status(20_000, 7_000, false), true, false, stopAfterMs)).toEqual({ show: false, shown: true })
  })

  test('the end of the run forgets that it appeared', () => {
    expect(run(status(27_000, 0, false), true)).toEqual({ show: false, shown: false })
  })

  test('closed stays closed', () => {
    expect(run(status(0, 27_000), false, true).show).toBe(false)
    expect(run(status(10_000, 17_000), true, true).show).toBe(false)
  })
})
