/**
 * Home's card for the first sound analysis: when it shows. No imports, so the unit tests can load it.
 *
 * - It appears for a first analysis: analysis runs, at least 100 tracks wait, and fewer are analysed than wait. A few
 *   new tracks, or a new folder on a big library, don't bring it up.
 * - Once it appeared (the device keeps that), it stays while tracks remain, also through the short pauses of a first
 *   scan. It goes after a minute without analysis, when nothing remains (that also forgets it appeared), or when it is
 *   closed, which is for good.
 */

/** The parts of the server's sound analysis status the card reads. */
export type AnalysisCounts = { analysing: boolean; analysedTracks: number; remainingTracks: number; totalTracks: number }

/** Tracks that must wait before the card appears. */
export const minWaiting = 100

/** How long analysis may pause before the card goes. */
export const stopAfterMs = 60_000

export type NoticeInput = {
  status: AnalysisCounts
  /** The card appeared on this device during this run. */
  shown: boolean
  /** The card was closed on this device. */
  closed: boolean
  /** How long the status has said `analysing: false`; 0 while it analyses. */
  idleMs: number
}

/** Whether the card shows, and the "appeared" flag the device keeps from now on. */
export function analysisNotice({ status, shown, closed, idleMs }: NoticeInput): { show: boolean; shown: boolean } {
  if (status.remainingTracks <= 0 || status.totalTracks <= 0) return { show: false, shown: false }
  const first = status.analysing && status.remainingTracks >= minWaiting && status.analysedTracks < status.remainingTracks
  const kept = shown || first
  return { show: kept && !closed && idleMs < stopAfterMs, shown: kept }
}
