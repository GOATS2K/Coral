import { describe, expect, test } from 'bun:test'
import { fit, panelLimits, savedWidth, sideLimits, step } from '../../../src/clients/Coral.Web/src/lib/barWidths'

describe('fit', () => {
  test('keeps the limits', () => {
    expect(fit(500, sideLimits)).toBe(420)
    expect(fit(150, sideLimits)).toBe(200)
    expect(fit(261.4, sideLimits)).toBe(261)
    expect(fit(900, panelLimits)).toBe(560)
    expect(fit(10, panelLimits)).toBe(300)
  })
  test('the sidebar snaps under 138', () => {
    expect(fit(138, sideLimits)).toBe(200)
    expect(fit(137, sideLimits)).toBe(76)
    expect(fit(-50, sideLimits)).toBe(76)
  })
  test('stops at the room there is, and always gets its minimum', () => {
    expect(fit(420, sideLimits, 380)).toBe(380)
    expect(fit(250, sideLimits, 120)).toBe(200)
    expect(fit(80, sideLimits, 120)).toBe(76)
  })
})

describe('step', () => {
  test('moves by the step inside the limits', () => {
    expect(step(240, 16, sideLimits)).toBe(256)
    expect(step(410, 16, sideLimits)).toBe(420)
    expect(step(305, -16, panelLimits)).toBe(300)
    expect(step(380, 16, sideLimits, 380)).toBe(380)
  })
  test('76 is one step below 200', () => {
    expect(step(210, -16, sideLimits)).toBe(200)
    expect(step(200, -16, sideLimits)).toBe(76)
    expect(step(76, -16, sideLimits)).toBe(76)
    expect(step(76, 16, sideLimits)).toBe(200)
  })
})

test('a saved width can be anything', () => {
  expect(savedWidth(300, sideLimits)).toBe(300)
  expect(savedWidth(76, sideLimits)).toBe(76)
  expect(savedWidth(5000, sideLimits)).toBe(420)
  expect(savedWidth(-1, panelLimits)).toBe(300)
  for (const bad of ['x', '300', null, undefined, NaN, Infinity, {}]) expect(savedWidth(bad, sideLimits)).toBe(240)
})
