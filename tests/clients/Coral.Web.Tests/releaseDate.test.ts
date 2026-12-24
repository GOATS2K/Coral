import { describe, expect, test } from 'bun:test'
import { releaseDate } from '../../../src/clients/Coral.Web/src/lib/releaseDate'

const album = (date: string | null, year = 1999) => ({ releaseDate: date, releaseYear: year })
const short = (date: string, locale: string) => releaseDate(album(date), locale)?.short
const full = (date: string, locale: string) => releaseDate(album(date), locale)?.full

describe('releaseDate', () => {
  test('only the parts the file has', () => {
    expect(short('2021-05-14', 'en-GB')).toBe('14 May 2021')
    expect(short('2021-05', 'en-GB')).toBe('May 2021')
    expect(short('2021', 'en-GB')).toBe('2021')
  })

  test('the language and order of the browser', () => {
    expect(short('2021-09-14', 'en-US')).toBe('Sep 14, 2021')
    expect(short('2021-09-14', 'de-DE')).toBe('14. Sept. 2021')
    expect(short('2021-09-14', 'es-ES')).toBe('14 sept 2021')
    expect(short('2021-09-14', 'ja-JP')).toBe('2021年9月14日')
    expect(short('2021-09', 'ja-JP')).toBe('2021年9月')
    expect(short('2021', 'ja-JP')).toBe('2021')
  })

  test('another calendar still shows the year of the file', () => {
    expect(short('2021-09-14', 'th-TH')).toContain('2021')
    expect(short('2021-09-14', 'fa-IR')).toContain('۲۰۲۱')
    expect(short('2021-09-14', 'ar-SA')).toContain('٢٠٢١')
    expect(short('2021-05-14', 'en-GB-u-ca-buddhist')).toBe('14 May 2021')
  })

  test('the full month name for screen readers', () => {
    expect(full('2021-09-14', 'en-GB')).toBe('14 September 2021')
    expect(full('2021-09', 'en-GB')).toBe('September 2021')
    expect(full('2021', 'en-GB')).toBe('2021')
  })

  test('a date that cannot be read gives the year', () => {
    for (const bad of ['', '21', '2021-', '2021-5', '2021-13', '2021-00', '2021-02-30', '2021-05-00', '2021-05-14T10:00:00', '2021/05/14', '20210514', '-2021', '0000', 'abcd', '٢٠٢١'])
      expect(short(bad, 'en-GB'), bad).toBe('1999')
    expect(releaseDate(album(null, 2021))?.short).toBe('2021')
    expect(releaseDate(album('2021', 0))?.short).toBe('2021')
    expect(releaseDate(album(null, 0))).toBeNull()
    expect(short('2020-02-29', 'en-GB')).toBe('29 Feb 2020')
  })

  test('no time zone moves the day', () => {
    const module = new URL('../../../src/clients/Coral.Web/src/lib/releaseDate.ts', import.meta.url).href
    const script = `const { releaseDate } = await import(${JSON.stringify(module)})
      const offset = new Date(2021, 0, 1).getTimezoneOffset()
      console.info([offset, ...['2021-01-01', '2020-12-31', '2021-01'].map((d) => releaseDate({ releaseDate: d, releaseYear: 0 }, 'en-GB').short)].join('|'))`
    for (const [zone, offset] of [['Pacific/Pago_Pago', 660], ['Pacific/Kiritimati', -840]] as const) {
      const run = Bun.spawnSync([process.execPath, '-e', script], { env: { ...process.env, TZ: zone } })
      expect(run.stdout.toString().trim(), run.stderr.toString()).toBe(`${offset}|1 Jan 2021|31 Dec 2020|Jan 2021`)
    }
  })
})
