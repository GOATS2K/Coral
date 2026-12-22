import { ListenedTime, threshold } from './listened'

/**
 * One play, one id: logs a play when its track starts (POST api/history/plays with a new id) and reports the seconds
 * heard (PUT api/history/plays/{id}) when it reaches the threshold, on pause, and when it ends. The server decides if
 * the play counts. Requests come in from the engine, so the unit tests can load this without Jotai or the DOM.
 */
/**
 * Where a play started: the playlist it was played from, and the recommendation it came from (a seed track for More
 * like this, autoplay and radio, or the playlist a suggestion was made for). The server learns from seeded plays.
 */
export interface PlayFrom {
  playlistId?: string | null
  seedTrackId?: string | null
  seedPlaylistId?: string | null
}

export interface PlayRequests {
  log(id: string, trackId: string, from: PlayFrom | null): Promise<unknown>
  report(id: string, seconds: number): Promise<unknown>
}

interface Play {
  id: string
  threshold: number
  time: ListenedTime
  /** The last seconds sent. */
  sent: number
  /** The POST: false when it failed, so the server doesn't know the id. */
  logged: Promise<boolean>
  /** The last report sent. */
  reported: Promise<void>
}

export class Plays {
  private play: Play | null = null

  constructor(private requests: PlayRequests, private newId: () => string, private log: (...a: unknown[]) => void = console.info) {}

  /** The open play's id (for the tests). */
  get id() {
    return this.play?.id ?? null
  }

  /** A track starts: ends the play before and logs a new one. `time` carries on from a gapless join. */
  start(trackId: string, from: PlayFrom | null, duration: number, time = new ListenedTime()) {
    void this.end()
    const id = this.newId()
    const logged = this.requests.log(id, trackId, from).then(() => true, (e: unknown) => {
      this.log('[player] Play log failed', trackId, e)
      return false
    })
    this.play = { id, threshold: threshold(duration), time, sent: 0, logged, reported: Promise.resolve() }
    this.heard(null)
  }

  /** A time report from the audio element. */
  heard(t: number | null) {
    const p = this.play
    if (!p) return
    if (t !== null) p.time.heard(t)
    // Reported once it counts, so it counts even if the page closes then.
    if (p.sent < p.threshold && p.time.seconds >= p.threshold) this.report()
  }

  /** The element seeks. */
  jump() {
    this.play?.time.jump()
  }

  /** A gapless join at element time `at`: the next play's time, from the open play's. */
  split(at: number): ListenedTime {
    return this.play ? this.play.time.split(at) : new ListenedTime(at)
  }

  /** Sends the seconds heard when they are more than the last report. */
  report() {
    const p = this.play
    if (!p) return
    const seconds = p.time.seconds
    if (seconds <= p.sent) return
    p.sent = seconds
    p.reported = p.logged.then(async (ok) => {
      if (!ok) return
      try {
        await this.requests.report(p.id, seconds)
      } catch (e) {
        this.log('[player] Play time report failed', p.id, e)
      }
    })
  }

  /** The play ends: reports it and forgets it. Resolves when its last report is done. */
  end(): Promise<void> {
    const p = this.play
    if (!p) return Promise.resolve()
    this.report()
    this.play = null
    return p.reported
  }
}
