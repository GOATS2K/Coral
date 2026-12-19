/**
 * How long a play was really heard. Fed with the audio element's time (timeupdate), so it is the same on the
 * gapless path, hls.js and native HLS. No Jotai or DOM imports, so the unit tests can load it.
 */

/** timeupdate fires about 4 times a second while playing; a longer step is a seek or a late report. */
const maxStep = 1.5

/**
 * The seconds a play needs to count: half the track or 4 minutes, whichever comes first.
 * The same formula as the server's PlayCounting.Threshold (Coral.Services).
 */
export const threshold = (duration: number) => Math.min(Math.ceil(duration / 2), 240)

export class ListenedTime {
  private total = 0
  private last: number | null = null
  /** The last step that was added (it ends at `last`). */
  private step = 0

  /** Starts at element time `at` with `total` already heard (the next play after a gapless join). */
  constructor(at: number | null = null, total = 0) {
    this.last = at
    this.total = total
  }

  /** A time report. Only small steps forward add: pauses, seeks and late reports add nothing. */
  heard(t: number) {
    const step = this.last === null ? 0 : t - this.last
    this.step = step > 0 && step < maxStep ? step : 0
    this.total += this.step
    this.last = t
  }

  /** The element seeks: the next report starts a new step. */
  jump() {
    this.last = null
    this.step = 0
  }

  /**
   * A gapless join at element time `at`: this play ends there. A step that went past `at` gives that part to the
   * next play, and a step that stopped short of it is filled up to `at`. Returns the next play's time.
   */
  split(at: number): ListenedTime {
    if (this.last === null) return new ListenedTime(at)
    const past = this.last - at
    if (past > 0) {
      const part = Math.min(past, this.step)
      this.total -= part
      return new ListenedTime(this.last, part)
    }
    if (-past < maxStep) this.total -= past
    return new ListenedTime(at)
  }

  /** Whole seconds heard (the server takes an int). */
  get seconds() {
    return Math.floor(this.total + 1e-6)
  }
}
