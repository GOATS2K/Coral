// The widths of the sidebar and Up next, as Coral.Desktop's BarWidths.cs has them. No imports, so bun test runs it.

export type Limits = {
  min: number
  max: number
  /** What a double-click puts back. */
  normal: number
  /** The narrow form's width, for a bar that has one. */
  snap?: number
}

/** 76 is the sidebar's narrow form: icons with their names under them, as on tablets. */
export const sideLimits: Limits = { min: 200, max: 420, normal: 240, snap: 76 }
export const panelLimits: Limits = { min: 300, max: 560, normal: 360 }

/** The content is never narrower. index.css gives it this room (.app's columns). */
export const contentMin = 420

/** An arrow key moves an edge by this much. */
export const keyStep = 16

/**
 * The nearest allowed width, with `room` as the most that fits beside the content. Under halfway between the narrow
 * form and the minimum, it is the narrow form. A bar always gets its minimum, so the narrow sidebar can be pulled out.
 */
export function fit(width: number, limits: Limits, room = limits.max) {
  const { min, max, snap } = limits
  if (snap && width < (snap + min) / 2) return snap
  return Math.round(Math.max(min, Math.min(width, max, room)))
}

/** The width after an arrow key: the narrow form is one step below the minimum. */
export function step(width: number, by: number, limits: Limits, room = limits.max) {
  const { min, snap } = limits
  if (width === snap) return by > 0 ? min : snap
  if (width === min && by < 0 && snap) return snap
  // Never the narrow form from further out.
  return fit(Math.max(min, width + by), limits, room)
}

/** A width from storage, which can hold anything. */
export function savedWidth(value: unknown, limits: Limits) {
  return typeof value === 'number' && Number.isFinite(value) ? fit(value, limits) : limits.normal
}
