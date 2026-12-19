/**
 * Every change to the gapless pipeline's SourceBuffer and MediaSource goes through this one queue: appends (each with
 * its own track's timestampOffset), removals, changeType, duration and endOfStream. One runs at a time, never while
 * the buffer is updating. Nothing else touches the SourceBuffer.
 */
type Op =
  | { kind: 'append'; data: BufferSource; offset: number; valid: () => boolean }
  | { kind: 'remove'; start: number; end: number }
  | { kind: 'changeType'; mime: string }
  | { kind: 'duration'; seconds: number }
  | { kind: 'end' }

interface Pending { op: Op; resolve: () => void; reject: (e: unknown) => void }

export class SourceQueue {
  private ops: Pending[] = []
  private running = false
  private closed = false

  constructor(private readonly ms: MediaSource, private readonly sb: SourceBuffer) {}

  /**
   * `valid` is checked when the append runs: a track dropped from the run (a queue edit) after this was queued is
   * skipped, so it can't land after the removal of its audio.
   */
  append(data: BufferSource, offset: number, valid: () => boolean = () => true) { return this.push({ kind: 'append', data, offset, valid }) }
  remove(start: number, end: number) { return this.push({ kind: 'remove', start, end }) }
  changeType(mime: string) { return this.push({ kind: 'changeType', mime }) }
  /** Raises the MediaSource's duration (never lowers it: that would cut buffered audio). */
  duration(seconds: number) { return this.push({ kind: 'duration', seconds }) }
  /** endOfStream(): the element plays to the end of what's buffered and fires `ended`. An append opens it again. */
  end() { return this.push({ kind: 'end' }) }

  get buffered(): TimeRanges | null {
    return this.ms.readyState === 'closed' ? null : this.sb.buffered
  }

  /** Drops the operations that haven't started; their promises reject. Later calls reject at once. */
  close() {
    this.closed = true
    const ops = this.ops
    this.ops = []
    for (const p of ops) p.reject(new DOMException('The player moved on.', 'AbortError'))
  }

  private push(op: Op) {
    if (this.closed) return Promise.reject(new DOMException('The player moved on.', 'AbortError'))
    return new Promise<void>((resolve, reject) => {
      this.ops.push({ op, resolve, reject })
      void this.run()
    })
  }

  private async run() {
    if (this.running) return
    this.running = true
    try {
      while (this.ops.length && !this.closed) {
        const p = this.ops.shift()!
        try {
          await this.exec(p.op)
          p.resolve()
        } catch (e) {
          p.reject(e)
        }
      }
    } finally {
      this.running = false
    }
  }

  private idle() {
    if (!this.sb.updating) return Promise.resolve()
    return new Promise<void>((r) => this.sb.addEventListener('updateend', () => r(), { once: true }))
  }

  /** Runs a SourceBuffer call and waits for its updateend; an `error` event rejects. */
  private update(call: () => void) {
    return new Promise<void>((resolve, reject) => {
      const done = () => { off(); resolve() }
      const fail = () => { off(); reject(new DOMException('The browser could not decode this audio.', 'DecodeError')) }
      const off = () => {
        this.sb.removeEventListener('updateend', done)
        this.sb.removeEventListener('error', fail)
      }
      this.sb.addEventListener('updateend', done)
      this.sb.addEventListener('error', fail)
      try {
        call()
      } catch (e) {
        off()
        reject(e instanceof Error ? e : new Error(String(e)))
      }
    })
  }

  private async exec(op: Op) {
    await this.idle()
    if (this.ms.readyState === 'closed') throw new DOMException('The player moved on.', 'AbortError')
    switch (op.kind) {
      case 'append':
        if (!op.valid()) return
        // Its own track's offset, set here so no other track's append can run between the two.
        if (this.sb.timestampOffset !== op.offset) this.sb.timestampOffset = op.offset
        return this.update(() => this.sb.appendBuffer(op.data))
      case 'remove':
        if (op.end <= op.start) return
        return this.update(() => this.sb.remove(op.start, op.end))
      case 'changeType':
        this.sb.changeType(op.mime)
        return
      case 'duration':
        if (this.ms.readyState === 'open' && !(this.ms.duration >= op.seconds)) this.ms.duration = op.seconds
        return
      case 'end':
        if (this.ms.readyState === 'open') this.ms.endOfStream()
        return
    }
  }
}
