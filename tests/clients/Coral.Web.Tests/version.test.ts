import { describe, expect, test } from 'bun:test'
import { isNewer, parseVersion, serverAbout, versionDate, versionError, versionText } from '../../../src/clients/Coral.Web/src/lib/version'

const sha = '4e4eeea0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6'
// Noon UTC is the same day in every time zone from -11 to +11.
const noon = '2026-12-16T12:00:00Z'

describe('versionText', () => {
  test('version, short commit and date', () => {
    expect(versionText({ version: '0.2.0', commit: sha, date: noon })).toBe('0.2.0 · 4e4eeea · 16 Dec 2026')
  })
  test('a build without git shows the version alone', () => {
    expect(versionText({ version: '0.2.0' })).toBe('0.2.0')
    expect(versionText({ version: '0.2.0', commit: null, date: null })).toBe('0.2.0')
  })
  test('a commit with no date', () => {
    expect(versionText({ version: '0.2.0', commit: sha })).toBe('0.2.0 · 4e4eeea')
  })
})

describe('versionDate', () => {
  test('English short months, no leading zero', () => {
    expect(versionDate('2026-09-03T12:00:00Z')).toBe('3 Sep 2026')
    expect(versionDate('2026-01-15T12:00:00Z')).toBe('15 Jan 2026')
  })
  test('a date that does not parse is left out', () => {
    expect(versionDate('soon')).toBeUndefined()
    expect(versionText({ version: '0.2.0', commit: sha, date: 'soon' })).toBe('0.2.0 · 4e4eeea')
  })
})

describe('versionError', () => {
  test('no answer, an older server, anything else', () => {
    expect(versionError(0)).toBe('Offline')
    expect(versionError(404)).toBe('Older version')
    expect(versionError(500)).toBe('Unknown')
  })
})

describe('isNewer', () => {
  test('a higher major, minor or patch is newer', () => {
    expect(isNewer('1.1.0', '1.0.0')).toBe(true)
    expect(isNewer('1.0.1', '1.0.0')).toBe(true)
    expect(isNewer('2.0.0', '1.9.9')).toBe(true)
    expect(isNewer('1.10.0', '1.9.0')).toBe(true)
    expect(isNewer('v1.1.0', '1.0.0')).toBe(true)
  })
  test('the same or an older version is not newer', () => {
    expect(isNewer('1.0.0', '1.0.0')).toBe(false)
    expect(isNewer('0.9.0', '1.0.0')).toBe(false)
    expect(isNewer('1.0.0', '1.0.1')).toBe(false)
  })
  test('unknown or broken versions are never newer', () => {
    expect(isNewer(null, '1.0.0')).toBe(false)
    expect(isNewer(undefined, '1.0.0')).toBe(false)
    expect(isNewer('nightly', '1.0.0')).toBe(false)
    expect(isNewer('1.1.0', 'dev')).toBe(false)
  })
  test('suffixes are dropped', () => {
    expect(parseVersion('1.2.3-beta.1')).toEqual([1, 2, 3])
    expect(parseVersion('1.2.3+4e4eeea')).toEqual([1, 2, 3])
    expect(parseVersion('1.2')).toBeUndefined()
  })
})

describe('serverAbout', () => {
  test('a newer release is the update', () => {
    expect(serverAbout({ version: '1.0.0', latest: '1.1.0' })).toEqual({ text: '1.0.0', update: '1.1.0' })
  })
  test('the same release, an older one or none is no update', () => {
    expect(serverAbout({ version: '1.0.0', latest: '1.0.0' }).update).toBeUndefined()
    expect(serverAbout({ version: '1.0.0', latest: '0.9.0' }).update).toBeUndefined()
    expect(serverAbout({ version: '1.0.0', latest: null }).update).toBeUndefined()
    expect(serverAbout({ version: '1.0.0' }).update).toBeUndefined()
  })
})
