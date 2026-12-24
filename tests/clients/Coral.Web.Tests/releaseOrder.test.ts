import { describe, expect, test } from 'bun:test'
import { byRelease } from '../../../src/clients/Coral.Web/src/lib/releaseOrder'

const r = (name: string, releaseYear: number, releaseDate: string | null) => ({ name, releaseYear, releaseDate })

const releases = [
  r('Year only', 2021, '2021'),
  r('Older', 2019, '2019-03-02'),
  r('May', 2021, '2021-05'),
  r('Late', 2021, '2021-11-30'),
  r('Early', 2021, '2021-01-15'),
  r('Also year only', 2021, '2021'),
  // A date that can't exist: no releaseYear, the year in releaseDate
  r('Impossible', 0, '2020'),
  r('No year', 0, null),
]

describe('byRelease', () => {
  test('newest first: in a year the full dates first, newest first, then by name', () => {
    expect([...releases].sort(byRelease()).map((x) => x.name))
      .toEqual(['Late', 'Early', 'May', 'Also year only', 'Year only', 'Impossible', 'Older', 'No year'])
  })

  test('oldest first: in a year the full dates first, oldest first, then by name', () => {
    expect([...releases].sort(byRelease(false)).map((x) => x.name))
      .toEqual(['No year', 'Older', 'Impossible', 'Early', 'Late', 'May', 'Also year only', 'Year only'])
  })
})
