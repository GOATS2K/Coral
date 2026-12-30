import { useQuery } from '@tanstack/react-query'
import { useAtom, useAtomValue } from 'jotai'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { api, get, type Track } from '../api/client'
import { trackArtists, trackArtwork } from '../lib/albums'
import { bpmText, keysOf, keyText, showKey, traditionalKey, type KeySide } from '../lib/musicalKey'
import { albumsAtom, currentAtom, keyNotationAtom } from '../state/atoms'
import { mixFilterAtom, mixingKeys, noFilter, reach, startFrom } from '../state/mixFilter'
import { Cover } from './Cover'
import * as I from './icons'

const spreads = [2, 4, 6]

/** The tune the list should mix with, and which of its keys and how far from its tempo. */
export function MixSeed() {
  const [f, set] = useAtom(mixFilterAtom)
  const albums = useAtomValue(albumsAtom)
  const notation = useAtomValue(keyNotationAtom)
  const t = f.seed
  if (!t) return null
  // In the order of the wheel: one down, its own, one and two up, then the relative
  const [own, up, up2, down, relative] = t.key ? mixingKeys(t.key.camelot) : []
  const wheel = own ? [down, own, up, up2, relative] : []
  const toggle = (k: string) => set({ ...f, keys: f.keys.includes(k) ? f.keys.filter((x) => x !== k) : [...f.keys, k] })
  const what = ['One step down', 'Same key', 'One step up', 'Two steps up', own?.endsWith('A') ? 'Relative major' : 'Relative minor']
  return (
    <section className="mix-seed" aria-label={`Tracks that mix with ${t.title}`}>
      <div className="ms-tune">
        <Cover artwork={trackArtwork(t, albums)} alt="" size="small" className="ms-art" />
        <span className="ms-text">
          <i>Mixes with</i>
          <b className="ell">{t.title}</b>
          <i className="ell">{trackArtists(t)}</i>
        </span>
        <span className="ms-facts num">{[keyText(t, notation), bpmText(t)].filter(Boolean).join(' · ')}</span>
        <button className="ib plain" aria-label="Show all tracks" title="Show all tracks" onClick={() => set(noFilter)}><I.Close size={18} /></button>
      </div>
      <div className="ms-choices">
        {wheel.length > 0 && <div className="ms-choice" role="group" aria-label="Key">
          <span>Key</span>
          {wheel.map((k, i) => <button key={k} className="chip num" title={what[i]} aria-pressed={f.keys.includes(k)} onClick={() => toggle(k)}>{showKey(k, notation)}</button>)}
          <button className="chip" aria-pressed={!f.keys.length} onClick={() => set({ ...f, keys: [] })}>Any</button>
        </div>}
        {!!t.bpm && <div className="ms-choice" role="group" aria-label="BPM">
          <span>BPM</span>
          {spreads.map((s) => <button key={s} className="chip num" aria-pressed={f.spread === s} onClick={() => set({ ...f, spread: s, ...reach(t.bpm!, s) })}>±{s}%</button>)}
          <button className="chip" aria-pressed={f.spread === null} onClick={() => set({ ...f, spread: null, from: null, to: null })}>Any</button>
          {f.from !== null && <span className="num">{Math.round(f.from)} to {Math.round(f.to!)}</span>}
        </div>}
      </div>
    </section>
  )
}

/** A chip that opens a panel under it. A click outside or Escape closes it. */
function Pop({ label, on, children }: { label: string; on: boolean; children: (close: () => void) => ReactNode }) {
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  const chip = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    if (!open) return
    const away = (e: PointerEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false) }
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') { setOpen(false); chip.current?.focus() } }
    document.addEventListener('pointerdown', away)
    document.addEventListener('keydown', esc)
    return () => { document.removeEventListener('pointerdown', away); document.removeEventListener('keydown', esc) }
  }, [open])
  return (
    <div className="mix-pop" ref={ref}>
      <button ref={chip} className="chip num mix-open" aria-expanded={open} aria-pressed={on} onClick={() => setOpen(!open)}>{label}<I.ChevronDown size={14} /></button>
      {open && <div className="mix-panel">{children(() => setOpen(false))}</div>}
    </div>
  )
}

/** Minor or major, then one of its twelve keys, alone or with the keys that mix with it. */
function KeyMenu({ close }: { close: () => void }) {
  const [f, set] = useAtom(mixFilterAtom)
  const notation = useAtomValue(keyNotationAtom)
  const picked = f.keys[0]
  const [side, setSide] = useState<KeySide>(picked?.endsWith('B') ? 'B' : 'A')
  const [mix, setMix] = useState(f.keys.length > 1)
  const pick = (k: string | undefined, withMix: boolean) => set({ ...f, keys: !k ? [] : withMix ? mixingKeys(k) : [k] })
  return (
    <div className="key-menu">
      <div className="segmented" role="group" aria-label="Minor or major">
        {(['A', 'B'] as const).map((s) => <button key={s} aria-pressed={side === s} onClick={() => setSide(s)}>{s === 'A' ? 'Minor' : 'Major'}</button>)}
      </div>
      <div className="key-list">
        <button aria-pressed={!picked} onClick={() => { pick(undefined, mix); close() }}><span className="key-tick">{!picked && <I.Check />}</span>Any key</button>
        {keysOf(side, notation).map((code) => {
          const name = traditionalKey(code)
          const [first, second] = notation === 'camelot' ? [code, name] : [name, code]
          return (
            <button key={code} aria-pressed={picked === code} onClick={() => { pick(code, mix); close() }}>
              <span className="key-tick">{picked === code && <I.Check />}</span><span className="num">{first}</span><i className="num">{second}</i>
            </button>
          )
        })}
      </div>
      <div className="key-mix">
        <span>Include keys that mix</span>
        <button role="switch" className="switch" aria-checked={mix} aria-label="Include keys that mix" onClick={() => { setMix(!mix); if (picked) pick(picked, !mix) }} />
      </div>
    </div>
  )
}

/** Picks the tune to start from: the playing one first, else what the user types. */
function StartMenu({ close }: { close: () => void }) {
  const [text, setText] = useState('')
  const [query, setQuery] = useState('')
  useEffect(() => {
    const t = setTimeout(() => setQuery(text.trim()), 200)
    return () => clearTimeout(t)
  }, [text])
  const albums = useAtomValue(albumsAtom)
  const notation = useAtomValue(keyNotationAtom)
  const playing = useAtomValue(currentAtom)?.track
  const { data } = useQuery({
    queryKey: ['mix-start', query], enabled: !!query,
    queryFn: () => get(api.GET('/api/tracks/page', { params: { query: { sort: 'Title', find: query, limit: 30 } } })),
  })
  const tracks: Track[] = query ? data?.tracks ?? [] : playing ? [playing] : []
  return (
    <div className="start-menu">
      <label className="search-field">
        <I.Search />
        <input type="search" autoFocus placeholder="Find a track" aria-label="Find a track" value={text} onChange={(e) => setText(e.target.value)} />
      </label>
      {!query && playing && <p>Playing now</p>}
      <div className="start-list">
        {tracks.map((t) => (
          <button key={t.id} onClick={() => { startFrom(t); close() }}>
            <Cover artwork={trackArtwork(t, albums)} alt="" size="small" className="start-art" />
            <span className="ms-text"><b className="ell">{t.title}</b><i className="ell">{trackArtists(t)}</i></span>
            <i className="num">{[keyText(t, notation), bpmText(t)].filter(Boolean).join(' · ')}</i>
          </button>
        ))}
        {query && data && !tracks.length && <p>No tracks found.</p>}
      </div>
    </div>
  )
}

/** From and to, taken over when the typing stops: "1" on the way to "174" is no range. */
function BpmMenu({ close }: { close: () => void }) {
  const [f, set] = useAtom(mixFilterAtom)
  const [from, setFrom] = useState(f.from?.toString() ?? '')
  const [to, setTo] = useState(f.to?.toString() ?? '')
  useEffect(() => {
    const t = setTimeout(() => set((x) => ({ ...x, from: from ? Number(from) : null, to: to ? Number(to) : null })), 400)
    return () => clearTimeout(t)
  }, [from, to, set])
  return (
    <>
      <div className="mix-range num">
        <label>From<input type="number" min={20} max={400} value={from} onChange={(e) => setFrom(e.target.value)} /></label>
        <label>To<input type="number" min={20} max={400} value={to} onChange={(e) => setTo(e.target.value)} /></label>
      </div>
      <div className="mix-foot"><button className="pill small" onClick={() => { set({ ...f, from: null, to: null }); close() }}>Any BPM</button></div>
    </>
  )
}

/** Start from a track, Key and BPM beside Find. With a tune its card has the choices. */
export function MixPills() {
  const f = useAtomValue(mixFilterAtom)
  const notation = useAtomValue(keyNotationAtom)
  if (f.seed) return null
  const picked = f.keys[0]
  const name = picked && showKey(picked, notation)
  const bpm = f.from === null && f.to === null ? 'BPM' : f.to === null ? `From ${f.from} BPM` : f.from === null ? `To ${f.to} BPM` : `${f.from} to ${f.to} BPM`
  return (
    <div className="mix-pills">
      <Pop label="Start from a track" on={false}>{(close) => <StartMenu close={close} />}</Pop>
      <Pop label={!name ? 'Key' : f.keys.length > 1 ? `${name} and keys that mix` : name} on={!!name}>{(close) => <KeyMenu close={close} />}</Pop>
      <Pop label={bpm} on={f.from !== null || f.to !== null}>{(close) => <BpmMenu close={close} />}</Pop>
    </div>
  )
}
