import { describe, expect, test } from 'bun:test'
import { leaveUrl, onPageHide, onPageShow } from '../../../src/clients/Coral.Web/src/remote/pageLifecycle'

function beacons() {
  const sent: { url: string; data: Blob }[] = []
  return { sent, sendBeacon: (url: string, data: Blob) => { sent.push({ url, data }); return true } }
}

describe('pagehide', () => {
  test('connected: one beacon to leave, with the connection id', async () => {
    const b = beacons()
    onPageHide({ connected: true, connectionId: 'conn-1', sendBeacon: b.sendBeacon })
    expect(b.sent).toHaveLength(1)
    expect(b.sent[0].url).toBe(leaveUrl)
    expect(b.sent[0].data.type).toStartWith('application/json')
    expect(JSON.parse(await b.sent[0].data.text())).toEqual({ connectionId: 'conn-1' })
  })

  test('disconnected: no beacon', () => {
    const b = beacons()
    onPageHide({ connected: false, connectionId: 'conn-1', sendBeacon: b.sendBeacon })
    expect(b.sent).toHaveLength(0)
  })

  test('no connection id: no beacon', () => {
    const b = beacons()
    onPageHide({ connected: true, connectionId: null, sendBeacon: b.sendBeacon })
    expect(b.sent).toHaveLength(0)
  })
})

describe('pageshow', () => {
  test('back from the back/forward cache: registers again', () => {
    let calls = 0
    onPageShow({ persisted: true, register: () => { calls++ } })
    expect(calls).toBe(1)
  })

  test('a fresh load: does not register here', () => {
    let calls = 0
    onPageShow({ persisted: false, register: () => { calls++ } })
    expect(calls).toBe(0)
  })
})
