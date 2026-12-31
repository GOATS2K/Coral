import type { QueueItem } from '../state/atoms'
import { parsePlaylist, segmentAt, type MediaPlaylist } from './playlist'
import { SourceQueue } from './sourceQueue'
import { gaplessMime, type Stream } from './stream'

/**
 * Gapless playback for a run of lossless tracks: one MediaSource and one SourceBuffer on the engine's audio element.
 * Each track's fMP4 segments are appended with that track's timestampOffset, and the next track goes at the real end
 * of the current one's buffered audio once the current one is complete, so the browser plays one continuous stream.
 *
 * The state (the loaded entries) is owned by this class and changed only by its one loader (pump), which events wake.
 * Positions reported to the engine are relative to the track that is heard.
 */

export interface GaplessHooks {
  /** The entries after the current one that may join the run (stops at the first one that can't). */
  upcoming(count: number): QueueItem[]
  /** A stream link (the same request as playback). */
  link(item: QueueItem): Promise<Stream>
  /** The same entry at the same quality. */
  same(a: QueueItem, b: QueueItem): boolean
  /** The next track is heard now; it starts at element time `offset`. */
  onAdvance(item: QueueItem, offset: number): void
  /** The current track can't be played. */
  onFail(reason: unknown): void
  /** The queue's current entry: when it isn't the run's, a new load is on its way. */
  current(): QueueItem | null
}

interface Chunk {
  entry: Entry
  index: number
  /** Where its audio sits on the element's timeline (from the playlist; for budget and clean-up only). */
  start: number
  end: number
  bytes: number
}

interface Entry {
  item: QueueItem
  stream: Stream
  mime: string
  playlistUrl: string
  playlist: MediaPlaylist
  init: ArrayBuffer | null
  /** timestampOffset: where the track starts on the element's timeline. */
  offset: number
  appended: Set<number>
  /** The end of the buffered range that holds its last segment, once complete. */
  end: number | null
  /** New links in a row after a 404 (a job cleaned up on the server). */
  relinks: number
  /** When its playlist (still growing) may be fetched again. */
  refreshAt: number
  /** Dropped from the run (the queue changed): its appends still queued are skipped. */
  dropped: boolean
}

/**
 * Loading ahead stops at `aheadBytes` or `aheadSeconds` past the playhead (Chromium's audio quota is about 12 MiB),
 * but never below `minAheadSeconds`: after running dry, Chromium waits for more than a second of audio before it plays
 * again. Only audio that joins on to the playhead counts; audio further on (after a jump back) goes first when there
 * is no room. Audio more than `keepBehind` seconds behind the playhead is removed. The tests make them small.
 */
export const limits = { aheadBytes: 8 * 1024 * 1024, aheadSeconds: 120, minAheadSeconds: 10, keepBehind: 10 }
const full = (a: { bytes: number; seconds: number }) =>
  a.seconds >= limits.minAheadSeconds && (a.bytes >= limits.aheadBytes || a.seconds >= limits.aheadSeconds)
/** How the run may grow ahead of the current track. */
const maxAhead = 2
const refreshMs = 1000
/** Tries again after a failed fetch (500 ms, then doubling). */
const retries = 3

const log = (...a: unknown[]) => console.info('[gapless]', ...a)

class HttpError extends Error {
  constructor(readonly status: number, url: string) { super(`HTTP ${status} for ${url}`) }
}

export class Gapless {
  private readonly ms = new MediaSource()
  private readonly url = URL.createObjectURL(this.ms)
  private queue: SourceQueue | null = null
  private readonly abort = new AbortController()
  private entries: Entry[] = []
  private chunks: Chunk[] = []
  private lastInit: Entry | null = null
  private mime = ''
  private dead = false
  private pumping = false
  private dirty = false
  private wakeTimer = 0
  private advanceTimer = 0
  /** Set while a quota error waits for the playhead to move on. */
  private quotaWait = false
  /** The current track has played: only then does the next one join (the playing track's request goes first). */
  private started = false
  /** Entries (by key) that failed to join the run: the run ends before them, and they load when they play. */
  private readonly refused = new Set<string>()
  private readonly listeners: [string, () => void][] = []

  constructor(private readonly audio: HTMLAudioElement, private readonly hooks: GaplessHooks) {}

  /** Plays `item` from `at` seconds on a new MediaSource. */
  async start(item: QueueItem, stream: Stream, at: number) {
    const mime = gaplessMime(stream)
    if (!mime) throw new Error(`not a gapless stream: ${stream.codec} in ${stream.container}`)
    this.audio.src = this.url
    await new Promise<void>((resolve) => this.ms.addEventListener('sourceopen', () => resolve(), { once: true }))
    if (this.dead) return
    const sb = this.ms.addSourceBuffer(mime)
    this.mime = mime
    this.queue = new SourceQueue(this.ms, sb)
    const entry = await this.entry(item, stream, mime, 0)
    if (this.dead) return
    this.entries = [entry]
    void this.queue.duration(item.track.durationInSeconds + 1).catch(() => {})
    if (at > 0) this.audio.currentTime = at
    for (const e of ['timeupdate', 'seeking', 'playing', 'pause', 'ratechange'] as const) {
      // timeupdate too: as the playhead moves, the budget frees up and played audio can go.
      const f = () => {
        if (e === 'playing') this.started = true
        this.onTime()
        this.wake()
      }
      this.audio.addEventListener(e, f)
      this.listeners.push([e, f])
    }
    this.wake()
  }

  destroy() {
    if (this.dead) return
    this.dead = true
    this.abort.abort()
    this.queue?.close()
    window.clearTimeout(this.wakeTimer)
    window.clearTimeout(this.advanceTimer)
    for (const [e, f] of this.listeners) this.audio.removeEventListener(e, f)
    URL.revokeObjectURL(this.url)
  }

  /** The heard track's position, clamped to its length. */
  position() {
    const cur = this.entries[0]
    if (!cur) return 0
    return Math.max(0, Math.min(this.audio.currentTime - cur.offset, cur.item.track.durationInSeconds))
  }

  /** Where the heard track starts on the element's timeline. */
  offset() {
    return this.entries[0]?.offset ?? 0
  }

  seek(seconds: number) {
    const cur = this.entries[0]
    if (!cur) return
    this.audio.currentTime = cur.offset + Math.max(0, Math.min(seconds, cur.item.track.durationInSeconds))
    this.wake()
  }

  /** The queue, repeat or quality changed: drop loaded tracks that no longer come next. */
  sync() {
    if (this.dead || !this.entries.length) return
    // The current entry changed (a jump, or the playing entry removed): the engine loads anew, nothing to keep.
    if (this.hooks.current()?.key !== this.entries[0].item.key) return
    const want = this.hooks.upcoming(this.entries.length - 1)
    let keep = 1
    while (keep < this.entries.length && want[keep - 1] && this.hooks.same(want[keep - 1], this.entries[keep].item)) keep++
    if (keep < this.entries.length) {
      const from = this.entries[keep].offset
      log('The next track changed. Dropping', this.entries.slice(keep).map((e) => e.item.track.title), 'from', from)
      for (const e of this.entries.slice(keep)) e.dropped = true
      this.entries = this.entries.slice(0, keep)
      // The played tracks' segments stay on record, so their audio can be removed later.
      this.chunks = this.chunks.filter((c) => !c.entry.dropped)
      if (this.lastInit && !this.entries.includes(this.lastInit)) this.lastInit = null
      void this.queue?.remove(from, Infinity).catch((e) => log('remove failed', e))
    }
    this.wake()
  }

  /** For the tests (window.__coral.gapless()). */
  state() {
    const b = this.queue?.buffered
    return {
      entries: this.entries.map((e) => ({
        title: e.item.track.title, key: e.item.key, offset: e.offset, end: e.end,
        appended: [...e.appended].sort((x, y) => x - y), segments: e.playlist.segments.length, ended: e.playlist.ended,
      })),
      buffered: b ? Array.from({ length: b.length }, (_, i) => [b.start(i), b.end(i)]) : [],
      ended: this.ms.readyState === 'ended',
      readyState: this.ms.readyState,
    }
  }

  // MARK: hearing the next track

  private onTime() {
    if (this.dead) return
    const next = this.entries[1]
    window.clearTimeout(this.advanceTimer)
    if (!next) return
    const t = this.audio.currentTime
    if (t >= next.offset) {
      this.entries.shift()
      log('now playing', next.item.track.title, 'at', t.toFixed(3))
      this.hooks.onAdvance(next.item, next.offset)
      this.onTime()
      this.wake()
      return
    }
    if (!this.audio.paused && this.audio.playbackRate > 0) {
      this.advanceTimer = window.setTimeout(() => this.onTime(), ((next.offset - t) / this.audio.playbackRate) * 1000 + 5)
    }
  }

  // MARK: the loader

  private wake() {
    if (this.dead) return
    if (this.pumping) { this.dirty = true; return }
    this.pumping = true
    void this.pump()
  }

  /** Runs steps until there's nothing to do; a step that waits sets a timer or waits for an event. */
  private async pump() {
    try {
      while (!this.dead) {
        this.dirty = false
        const worked = await this.step()
        if (!worked && !this.dirty) break
      }
    } catch (e) {
      if (!this.dead && !(e instanceof DOMException && e.name === 'AbortError')) {
        console.warn('[gapless] failed', e)
        this.hooks.onFail(e)
      }
    } finally {
      this.pumping = false
    }
  }

  private later(ms: number) {
    window.clearTimeout(this.wakeTimer)
    this.wakeTimer = window.setTimeout(() => this.wake(), ms)
  }

  /** One unit of work. True: look again at once. False: wait for an event or a timer. */
  private async step(): Promise<boolean> {
    if (this.quotaWait) return false
    const t = this.audio.currentTime
    if (await this.removePlayed(t)) return true
    const ahead = this.ahead(t)
    for (let i = 0; i < this.entries.length; i++) {
      const e = this.entries[i]
      if (i === 0) {
        const r = await this.stepEntry(e, 0, t, ahead)
        if (r !== null) return r
        continue
      }
      // A later track that fails doesn't stop the one playing: the run ends before it, and it loads when it plays.
      try {
        const r = await this.stepEntry(e, i, t, ahead)
        if (r !== null) return r
      } catch (err) {
        if (this.dead || (err instanceof DOMException && err.name === 'AbortError')) throw err
        // The queue may have changed while it loaded: drop the entry that failed, wherever it is now.
        const at = this.entries.indexOf(e)
        if (at > 0) this.refuse(at, err)
        return true
      }
    }
    return this.joinNext(ahead)
  }

  /** Drops entries[i] and the ones after it from the run; entries[i] won't join again. */
  private refuse(i: number, reason: unknown) {
    const e = this.entries[i]
    console.warn('[gapless]', e.item.track.title, 'can’t join the run. It loads when it plays.', reason)
    this.refused.add(e.item.key)
    for (const x of this.entries.slice(i)) x.dropped = true
    this.entries = this.entries.slice(0, i)
    this.chunks = this.chunks.filter((c) => !c.entry.dropped)
    if (this.lastInit && !this.entries.includes(this.lastInit)) this.lastInit = null
    void this.queue?.remove(e.offset, Infinity).catch((err) => log('remove failed', err))
  }

  /** One entry's work: true or false as in step(); null when the entry is complete. */
  private async stepEntry(e: Entry, i: number, t: number, ahead: { bytes: number; seconds: number }): Promise<boolean | null> {
    {
      // From the playhead in the current track; from the start in the ones after it.
      const from = i === 0 ? Math.max(0, t - e.offset) : 0
      const first = segmentAt(e.playlist, from)
      if (first === null) {
        // A growing playlist that doesn't reach the playhead (or has no segments) yet.
        return this.refresh(e)
      }
      let missing = -1
      for (let s = first; s < e.playlist.segments.length; s++) if (!e.appended.has(s)) { missing = s; break }
      if (missing >= 0) {
        // The current track fills its own holes (after a seek) within its own budget; the next ones within the run's.
        const a = i === 0 ? this.ahead(t, e) : ahead
        if (missing !== first && full(a)) return false
        if (await this.makeRoom(t)) return true
        await this.appendSegment(e, missing)
        return true
      }
      if (!e.playlist.ended) return this.refresh(e)
      if (e.end === null) e.end = this.endOf(e)
    }
    return null
  }

  /** Every loaded track is complete: the next one joins, or the stream ends. */
  private async joinNext(ahead: { bytes: number; seconds: number }): Promise<boolean> {
    if (!this.started) return false
    if (this.entries.length - 1 >= maxAhead || full(ahead)) return false
    const last = this.entries[this.entries.length - 1]
    const next = this.hooks.upcoming(this.entries.length)[this.entries.length - 1]
    if (next && !this.refused.has(next.key)) {
      const entry = await this.prepare(next, last.end ?? this.endOf(last))
      // Not a gapless stream, or no link: it plays on its own when the run has ended. Don't ask again.
      if (!entry) this.refused.add(next.key)
      if (this.dead) return false
      // The queue may have changed while the link loaded.
      const still = this.hooks.upcoming(this.entries.length)[this.entries.length - 1]
      if (entry && still && this.hooks.same(still, next) && this.entries[this.entries.length - 1] === last) {
        this.entries.push(entry)
        log('next', next.track.title, 'at', entry.offset)
        void this.queue!.duration(entry.offset + next.track.durationInSeconds + 1).catch(() => {})
        this.onTime()
        return true
      }
      if (entry) return true
    }
    // From the MediaSource's own state: an append or a removal (played audio) after the end opens it again, and then
    // it must end again, or the element never fires `ended`.
    if (this.ms.readyState === 'open') {
      log('end of the run after', last.item.track.title)
      await this.queue!.end()
    }
    return false
  }

  /** The buffered end of a complete track: the end of the range that holds its last segment. */
  private endOf(e: Entry) {
    const b = this.queue?.buffered
    const segs = e.playlist.segments
    const last = segs[segs.length - 1]
    const x = e.offset + (last ? last.start + last.duration / 2 : 0)
    if (b) {
      for (let i = 0; i < b.length; i++) if (b.start(i) <= x && x <= b.end(i)) return b.end(i)
      if (b.length) return b.end(b.length - 1)
    }
    return e.offset + (last ? last.start + last.duration : 0)
  }

  /** The loaded audio that plays on from the playhead without a gap. */
  private joined(t: number) {
    const chunks: Chunk[] = []
    let end = t
    for (const c of [...this.chunks].sort((x, y) => x.start - y.start)) {
      if (c.end <= t) continue
      // The playlist's times are rounded, and a track's are not exactly its audio's.
      if (c.start > end + 0.1) break
      chunks.push(c)
      end = Math.max(end, c.end)
    }
    return chunks
  }

  /** What plays on from the playhead without a gap, in bytes and seconds (of one entry, or all). */
  private ahead(t: number, only?: Entry) {
    const chunks = this.joined(t).filter((c) => !only || c.entry === only)
    return {
      bytes: chunks.reduce((n, c) => n + c.bytes, 0),
      seconds: chunks.reduce((n, c) => n + c.end - Math.max(c.start, t), 0),
    }
  }

  /**
   * Makes room for the audio at the playhead: when everything loaded past it fills the budget (or `always`: the
   * browser has no room), the last segment that doesn't join on to the playhead goes. True when it removed one.
   */
  private async makeRoom(t: number, always = false) {
    const past = this.chunks.filter((c) => c.end > t)
    if (!always && past.reduce((n, c) => n + c.bytes, 0) < limits.aheadBytes) return false
    const joined = new Set(this.joined(t))
    const apart = past.filter((c) => !joined.has(c))
    if (!apart.length) return false
    const last = apart.reduce((a, c) => c.start > a.start ? c : a)
    log('making room: removing', last.entry.item.track.title, 'from', last.start.toFixed(3))
    last.entry.appended.delete(last.index)
    this.chunks = this.chunks.filter((c) => c !== last)
    // Nothing is loaded after it. 5 ms early, so rounding never leaves its first frame: the one before starts earlier still.
    await this.queue!.remove(last.start - 0.005, Infinity)
    return true
  }

  /**
   * Removes whole segments that end more than `behind` seconds before the playhead. Only whole ones: a segment that
   * is partly removed would still count as loaded, and a seek back into it (Previous) would wait for ever.
   * The removal stops 1 ms before the first segment that stays, so rounding never takes its first frame.
   */
  private async removePlayed(t: number, behind = limits.keepBehind) {
    const until = t - behind
    if (until <= 0) return false
    const gone = this.chunks.filter((c) => c.end <= until)
    if (!gone.length) return false
    const kept = this.chunks.filter((c) => c.end > until)
    const end = Math.min(until, kept.length ? Math.min(...kept.map((c) => c.start)) - 0.001 : until)
    if (end <= 0) return false
    log('removing played audio until', end.toFixed(3))
    await this.queue!.remove(0, end)
    for (const c of gone) c.entry.appended.delete(c.index)
    this.chunks = kept
    return true
  }

  private async refresh(e: Entry) {
    const wait = e.refreshAt - Date.now()
    if (wait > 0) {
      this.later(wait)
      return false
    }
    e.refreshAt = Date.now() + refreshMs
    const p = await this.playlist(e)
    if (this.dead) return false
    e.playlist = p
    return true
  }

  // MARK: fetching

  /**
   * Fetches a file. A dropped connection or a server error is tried again after 500 ms, 1 s and 2 s; then it fails
   * (the track can't play). 404 and 410 fail at once: the caller asks for a new link.
   */
  private async fetchBytes(url: string) {
    for (let attempt = 0; ; attempt++) {
      try {
        const r = await fetch(url, { signal: this.abort.signal, cache: 'no-store' })
        if (!r.ok) throw new HttpError(r.status, url)
        return await r.arrayBuffer()
      } catch (e) {
        if (this.dead) throw new DOMException('The player moved on.', 'AbortError')
        if (e instanceof HttpError && (e.status === 404 || e.status === 410)) throw e
        if (attempt >= retries) throw e
        const ms = 500 * 2 ** attempt
        log('fetch failed, trying again in', ms, 'ms', e)
        await new Promise((r) => window.setTimeout(r, ms))
        if (this.dead) throw new DOMException('The player moved on.', 'AbortError')
      }
    }
  }

  private async fetchText(url: string) {
    return new TextDecoder().decode(await this.fetchBytes(url))
  }

  /** Fetches an entry's playlist; a job the server no longer has (404) gets a new link. */
  private async playlist(e: Entry): Promise<MediaPlaylist> {
    try {
      return parsePlaylist(await this.fetchText(e.playlistUrl), new URL(e.playlistUrl, location.href).toString())
    } catch (err) {
      if (!(err instanceof HttpError) || (err.status !== 404 && err.status !== 410)) throw err
      await this.relink(e)
      return e.playlist
    }
  }

  /** The job behind an entry's link is gone (a server restart, a cancelled job): ask for the link again. */
  private async relink(e: Entry) {
    if (++e.relinks > 3) throw new Error(`no stream for ${e.item.track.title} after 3 new links`)
    log('stream gone, asking for a new link for', e.item.track.title)
    const s = await this.hooks.link(e.item)
    e.stream = s
    e.playlistUrl = s.link
    e.init = null
    e.playlist = parsePlaylist(await this.fetchText(s.link), new URL(s.link, location.href).toString())
  }

  /** A new entry: its link (asked for again), playlist and init segment. */
  private async entry(item: QueueItem, stream: Stream, mime: string, offset: number): Promise<Entry> {
    const e: Entry = {
      item, stream, mime, playlistUrl: stream.link, playlist: { initUrl: null, segments: [], ended: false },
      init: null, offset, appended: new Set(), end: null, relinks: 0, refreshAt: 0, dropped: false,
    }
    e.playlist = await this.playlist(e)
    e.refreshAt = Date.now() + refreshMs
    return e
  }

  /** The next track: null when it can't join the run (lossy, another codec this browser can't switch to, no link). */
  private async prepare(item: QueueItem, offset: number): Promise<Entry | null> {
    let stream: Stream
    try {
      stream = await this.hooks.link(item)
    } catch (e) {
      log('No link for the next track. It loads when it plays.', e)
      return null
    }
    const mime = gaplessMime(stream)
    if (!mime || (mime !== this.mime && !('changeType' in SourceBuffer.prototype))) return null
    try {
      return await this.entry(item, stream, mime, offset)
    } catch (e) {
      if (this.dead) throw e
      log('The next track’s playlist failed. It loads when it plays.', e)
      return null
    }
  }

  private async init(e: Entry) {
    if (e.init) return e.init
    const url = e.playlist.initUrl
    if (!url) throw new Error(`no init segment for ${e.item.track.title}`)
    e.init = await this.fetchBytes(url)
    return e.init
  }

  /** Fetches and appends one segment; never skips it (a quota error removes other audio and tries again). */
  private async appendSegment(e: Entry, index: number) {
    const seg = e.playlist.segments[index]
    let data: ArrayBuffer
    let init: ArrayBuffer | null = null
    try {
      data = await this.fetchBytes(seg.url)
      // Another track's init segment went last (a seek back after the next track was appended): this track's first.
      if (this.lastInit !== e) init = await this.init(e)
    } catch (err) {
      if (!(err instanceof HttpError) || (err.status !== 404 && err.status !== 410)) throw err
      await this.relink(e)
      return
    }
    if (this.dead || !this.entries.includes(e)) return
    if (init) {
      if (e.mime !== this.mime) {
        log('changing type to', e.mime)
        await this.queue!.changeType(e.mime)
        this.mime = e.mime
      }
      await this.add(e, init)
      this.lastInit = e
    }
    await this.add(e, data)
    if (!this.entries.includes(e)) return
    // The link works: only new links in a row count.
    e.relinks = 0
    e.appended.add(index)
    this.chunks.push({ entry: e, index, start: e.offset + seg.start, end: e.offset + seg.start + seg.duration, bytes: data.byteLength })
  }

  /** One append; on QuotaExceededError, removes played audio, then audio further on, and appends the same data again. */
  private async add(e: Entry, data: ArrayBuffer) {
    for (;;) {
      try {
        await this.queue!.append(data, e.offset, () => !e.dropped)
        return
      } catch (err) {
        if (!(err instanceof DOMException && err.name === 'QuotaExceededError')) throw err
        const t = this.audio.currentTime
        log('quota exceeded at', t.toFixed(3), '· removing audio and trying again')
        if (await this.removePlayed(t, 2) || await this.makeRoom(t, true)) continue
        // Nothing to remove: wait until playback frees some.
        this.quotaWait = true
        await new Promise<void>((r) => this.audio.addEventListener('timeupdate', () => r(), { once: true }))
        this.quotaWait = false
        if (this.dead) throw new DOMException('The player moved on.', 'AbortError')
      }
    }
  }
}
