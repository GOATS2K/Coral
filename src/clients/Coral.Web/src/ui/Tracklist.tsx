/*
 * DESIGN ONLY (task 460): a mix's tracklist as the user approved it. The mix and its tunes come from the atoms in
 * state/tracklist.ts; nothing is read from or saved to the server yet.
 */
import { getDefaultStore, useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useRef, useState } from 'react'
import { api, art, get, type Track } from '../api/client'
import * as engine from '../player/engine'
import { trackArtwork } from '../lib/albums'
import { andList } from '../lib/format'
import { useCoverStyle } from '../lib/hooks'
import { albumsAtom, currentAtom, nowPlayingOpenAtom, pausedAtom, positionAtom } from '../state/atoms'
import { showToast } from '../state/toast'
import { learnedAtom, mixAtom, mixStateAtom, suggestedMixesAtom, tuneNowAtom, tunesAtom, tuneStarts, tuneText, type Tune } from '../state/tracklist'
import { trackMenu } from '../lib/menus'
import { go } from '../lib/nav'
import { openMenuAt, type MenuSpec } from '../state/menu'
import { Cover } from './Cover'
import { Dialog } from './Dialog'
import * as I from './icons'
import { Page } from './Shell'
import { EmptyLine, Spinner } from './States'
import { TrackRow, TrackSubtitle } from './TrackRow'

const store = getDefaultStore()
let next = 1000

const matchCount = (t: Tune) => `${t.matches?.length ?? 0} matches`
const hasMatches = (t: Tune) => (t.matches?.length ?? 0) > 1

/** 04:15, and 1:04:15 past the hour. */
export function clock(s: number) {
  const [h, m, x] = [Math.floor(s / 3600), Math.floor((s % 3600) / 60), Math.floor(s % 60)].map((n) => String(n).padStart(2, '0'))
  return h === '00' ? `${m}:${x}` : `${+h}:${m}:${x}`
}

function parseClock(text: string, length: number) {
  const m = text.trim().match(/^(?:(\d+):)?(\d{1,3}):([0-5]\d)$/)
  if (!m) return null
  const s = Number(m[1] ?? 0) * 3600 + Number(m[2]) * 60 + Number(m[3])
  return s <= length ? s : null
}

function change(tunes: Tune[], text: string) {
  const before = store.get(tunesAtom)
  store.set(tunesAtom, [...tunes].sort((a, b) => a.at - b.at))
  showToast({ text, undo: () => store.set(tunesAtom, before) })
}

function playFrom(mix: Track, at: number) {
  if (store.get(currentAtom)?.track.id === mix.id) { engine.seek(at); engine.play(); return }
  engine.playTracks([mix])
  if (!at) return
  const off = store.sub(positionAtom, () => { if (store.get(positionAtom) > 0) { off(); engine.seek(at) } })
}

/** The start time: a click edits it. Enter saves, Esc leaves it, the arrows move it by a second (Shift: ten). */
function Time({ tune, length }: { tune: Tune; length: number }) {
  const [text, setText] = useState<string | null>(null)
  if (text === null) return <button type="button" className={`tl-time num${tune.over ? ' over' : ''}`} aria-label={`Start time ${clock(tune.at)}`} title={tune.over ? clock(tune.at) : undefined} onClick={() => setText(clock(tune.at))}>{tune.over ? 'w/' : clock(tune.at)}</button>
  const save = () => {
    const at = parseClock(text, length)
    setText(null)
    if (at !== null && at !== tune.at) change(store.get(tunesAtom).map((t) => (t.key === tune.key ? { ...t, at } : t)), `Moved to ${clock(at)}`)
  }
  return (
    <input className="tl-time num" aria-label="Start time" autoFocus value={text} onChange={(e) => setText(e.target.value)} onFocus={(e) => e.target.select()} onBlur={save}
      onKeyDown={(e) => {
        e.stopPropagation()
        if (e.key === 'Enter') { e.preventDefault(); save() } else if (e.key === 'Escape') { e.preventDefault(); setText(null) } else if (e.key === 'ArrowUp' || e.key === 'ArrowDown') {
          const at = parseClock(text, length)
          if (at === null) return
          e.preventDefault()
          setText(clock(Math.min(length, Math.max(0, at + (e.key === 'ArrowUp' ? 1 : -1) * (e.shiftKey ? 10 : 1)))))
        }
      }} />
  )
}

/** A tune the library doesn't have, drawn by the same row: no cover, key or BPM. */
const byName = (t: Tune): Track => ({
  id: `tune-${t.key}`, title: t.name?.title ?? 'ID - ID', artists: [], album: { id: '', name: '' }, genres: [], favorited: false,
  durationInSeconds: 0, trackNumber: 0, discNumber: 1, sortIndex: 0, format: {},
} as unknown as Track)

type View = { kind: 'list' } | { kind: 'pick'; tune: Tune } | { kind: 'import' } | { kind: 'export' }

/** The tunes as native rows. The same on the mix's page and beside the player. */
function Rows({ mix, show, close = () => undefined, follow }: { mix: Track; show: (v: View) => void; close?: () => void; follow?: boolean }) {
  const tunes = useAtomValue(tunesAtom)
  const now = useAtomValue(tuneNowAtom)
  const at = useAtomValue(positionAtom)
  const nowIndex = now ? tunes.findIndex((t) => t.key === now.key) : -1
  const box = useRef<HTMLDivElement>(null)
  // Beside the player the list keeps the tune of the moment in view.
  useEffect(() => { if (follow) box.current?.querySelector('.playing')?.scrollIntoView({ block: 'center', behavior: 'smooth' }) }, [follow, nowIndex])
  const menu = (t: Tune) => (): MenuSpec => ({
    label: 'Options for this tune', width: 272, groups: [
      [
        { label: 'Play the mix from here', icon: <I.Play />, onSelect: () => playFrom(mix, t.at) },
        ...(t.track ? [
          { label: 'Play this track', icon: <I.Note />, onSelect: () => engine.playTracks([t.track!]) },
          { label: 'Go to album', icon: <I.Albums />, detail: t.track.album.name, onSelect: () => { close(); go(`/albums/${t.track!.album.id}`) } },
        ] : []),
      ],
      ...(t.maybe ? [[{ label: 'This is right', icon: <I.Check />, onSelect: () => change(tunes.map((x) => (x.key === t.key ? { ...x, maybe: undefined } : x)), 'Saved') }]] : []),
      [
        { label: hasMatches(t) ? 'Choose track' : t.track || t.name ? 'Change track' : 'Name this track', icon: <I.Pencil />, detail: hasMatches(t) ? matchCount(t) : undefined, onSelect: () => show({ kind: 'pick', tune: t }) },
        ...(t.track || t.name ? [{ label: 'Change to ID - ID', icon: <I.Search />, onSelect: () => change(tunes.map((x) => (x.key === t.key ? { key: x.key, at: x.at } : x)), 'Changed to ID - ID') }] : []),
        { label: 'Add a track after this', icon: <I.Plus />, onSelect: () => {
          const after = tunes[tunes.findIndex((x) => x.key === t.key) + 1]?.at ?? mix.durationInSeconds
          change([...tunes, { key: next++, at: Math.round((t.at + after) / 2) }], 'Added')
        } },
      ],
      [{ label: 'Remove', icon: <I.Trash />, destructive: true, onSelect: () => change(tunes.filter((x) => x.key !== t.key), 'Removed') }],
    ],
  })
  const subtitle = (t: Tune, i: number) => {
    const by = t.track ? <TrackSubtitle track={t.track} /> : t.name?.artist
    const next = follow && nowIndex >= 0 && i === nowIndex + 1
    if (!t.maybe && !next) return by
    return <>{t.maybe && (hasMatches(t)
      ? <button type="button" className="tl-maybe num" aria-haspopup="dialog" aria-label={`Maybe. ${matchCount(t)}. Choose track`} onDoubleClick={(e) => e.stopPropagation()} onClick={() => show({ kind: 'pick', tune: t })}>Maybe · {follow ? t.matches?.length : matchCount(t)}</button>
      : <span className="tl-maybe">Maybe</span>)}{by}{next && <span className="num">{by ? ' · ' : ''}in {clock(Math.max(0, t.at - at))}</span>}</>
  }
  return (
    <div className={`tl-rows${follow ? ' follow' : ''}`} role="list" ref={box}>
      {tunes.map((t, i) => (
        <TrackRow key={t.key} track={t.track ?? byName(t)} playing={now?.key === t.key} onPlay={() => playFrom(mix, t.at)} menu={menu(t)}
          className={`${t.track || t.name ? '' : 'tl-id'}${t.maybe ? ' tl-unsure' : ''}${follow && i < nowIndex ? ' tl-done' : ''}`} subtitle={subtitle(t, i)}
          lead={<span onDoubleClick={(e) => e.stopPropagation()}><Time tune={t} length={mix.durationInSeconds} /></span>} />
      ))}
    </div>
  )
}

/** "59:47" and "25 of 26 tracks known". */
function useFacts(mix: Track) {
  const tunes = useAtomValue(tunesAtom)
  return { length: clock(mix.durationInSeconds), known: `${tunes.filter((t) => t.track || t.name).length} of ${tunes.length} tracks known` }
}

/** For the position bar while a mix plays: where its tunes begin, and which tune is under the mouse. */
export function useTuneMarks() {
  const mix = useAtomValue(mixAtom)
  const tunes = useAtomValue(tunesAtom)
  const here = useAtomValue(currentAtom)?.track.id === mix?.id && !!mix
  if (!here) return {}
  return {
    marks: tuneStarts(tunes),
    nameAt: (at: number) => {
      const tune = tunes.filter((t) => !t.over && t.at <= at).at(-1)
      const n = tune && tuneText(tune)
      return `${clock(at)}  ${n ? n.title : 'ID - ID'}`
    },
  }
}

/** The dialogs a page or the panel opens: Change track, Import and Export. */
function Views({ mix, view, setView }: { mix: Track; view: View; setView: (v: View) => void }) {
  const list = () => setView({ kind: 'list' })
  if (view.kind === 'pick') return <Pick tune={view.tune} done={list} />
  if (view.kind === 'import') return <Import length={mix.durationInSeconds} done={list} />
  if (view.kind === 'export') return <Export mix={mix} done={list} />
  return null
}

/** A mix has a page, like an album. */
export function MixPage() {
  const mix = useAtomValue(mixAtom)
  return mix ? <Mix mix={mix} /> : null
}
function Mix({ mix }: { mix: Track }) {
  const [view, setView] = useState<View>({ kind: 'list' })
  const cover = trackArtwork(mix, useAtomValue(albumsAtom))
  const facts = useFacts(mix)
  const state = useAtomValue(mixStateAtom)
  const learned = useAtomValue(learnedAtom)
  const tunes = useAtomValue(tunesAtom)
  const found = tunes.some((t) => t.track || t.name)
  const here = useAtomValue(currentAtom)?.track.id === mix.id
  const paused = useAtomValue(pausedAtom)
  const style = useCoverStyle(art(cover, 'small'))
  return (
    <Page title={mix.title} narrowTitle="" wash="cover" washHeight={640} coverUrl={art(cover, 'small')} style={style}>
      <div className="hero top tl-hero">
        <Cover artwork={cover} alt={`Cover of ${mix.title}`} className="art" />
        <div className="meta">
          <h1>{mix.title}</h1>
          <span className="by">{andList(mix.artists.map((a) => a.name))}</span>
          <span className="details num">{['Mix', facts.length, found && facts.known].filter(Boolean).join(' · ')}</span>
          <div className="buttons">
            <button type="button" className="pill accent" onClick={() => here ? engine.toggle() : playFrom(mix, 0)}>{here && !paused ? <I.Pause /> : <I.Play />}{here && !paused ? 'Pause' : 'Play'}</button>
            <button type="button" className="pill text" onClick={() => setView({ kind: 'import' })}>Import</button>
            {tunes.length > 0 && <button type="button" className="pill text" onClick={() => setView({ kind: 'export' })}>Export</button>}
            <button type="button" className="ib lg glass" aria-label="More options" aria-haspopup="menu" onClick={(e) => openMenuAt(trackMenu(mix, { mixPage: true }), e.currentTarget, null, e.detail === 0)}><I.More /></button>
          </div>
        </div>
      </div>
      {state === 'learning' && <div className="state-loading" role="status"><Spinner /><span className="num">Coral is still learning your library: {learned.done.toLocaleString('en')} of {learned.total.toLocaleString('en')} tracks.</span></div>}
      {state === 'searching' && <div className="state-loading" role="status"><Spinner />Finding the tracks in this mix. This can take a few minutes.</div>}
      {state === 'waiting' && <div className="state-loading" role="status"><Spinner />Waiting for another mix to finish.</div>}
      {state === 'failed' && <div className="state-error" role="alert"><p>Coral can’t read this file.</p><button type="button" className="pill text">Try again</button></div>}
      {/* A list that has tunes stays, also while Coral looks again or when that fails. */}
      {tunes.length > 0 && <div className="tracks tl-page"><Rows mix={mix} show={setView} /></div>}
      {state === 'ready' && !found && <EmptyLine>Coral found no tracks from your library. Import a tracklist, or name the tracks yourself.</EmptyLine>}
      <Views mix={mix} view={view} setView={setView} />
    </Page>
  )
}

/** On an album's page: Coral takes long tracks for mixes, and the user decides. */
export function MixOffer({ tracks }: { tracks: Track[] }) {
  const suggested = useAtomValue(suggestedMixesAtom)
  const n = tracks.filter((t) => suggested.has(t.id)).length
  if (!n) return null
  return (
    <div className="offline-card mix-offer" role="status">
      <I.Waveform size={22} />
      <span className="msg"><b>{n === 1 ? 'This looks like a mix.' : `${n} tracks look like mixes.`}</b> <span>Coral can find the tracks in {n === 1 ? 'it' : 'them'}.</span></span>
      <button type="button" className="pill text">{n === 1 ? 'Make a tracklist' : 'Make tracklists'}</button>
      <button type="button" className="ib" aria-label="Hide this"><I.Close size={18} /></button>
    </div>
  )
}

/** Beside the player, in the place of Up next while a mix plays. It follows the mix. */
export function MixPanel({ style }: { style: React.CSSProperties }) {
  const mix = useAtomValue(mixAtom)
  const setOpen = useSetAtom(nowPlayingOpenAtom)
  const [view, setView] = useState<View>({ kind: 'list' })
  if (!mix) return null
  return (
    <aside className="np" aria-label="Tracklist" style={style}>
      <div className="np-wash" aria-hidden="true" />
      <div className="panel tl-panel">
        <div className="np-head">
          <h2>Tracklist</h2>
          <button className="ib" aria-label="Close the tracklist" onClick={() => setOpen(false)}><I.Close size={18} /></button>
        </div>
        <Rows mix={mix} show={setView} follow />
      </div>
      <Views mix={mix} view={view} setView={setView} />
    </aside>
  )
}

const findTracks = async (query: string, limit = 30) =>
  (await get(api.GET('/api/search', { params: { query: { query, type: 'Tracks', limit } } }))).data.tracks

const split = (s: string) => {
  const m = s.match(/^(.*?)\s+[-–—]\s+(.*)$/)
  return m ? { artist: m[1].trim(), title: m[2].trim() } : { artist: '', title: s.trim() }
}

function Pick({ tune, done }: { tune: Tune; done: () => void }) {
  const was = tuneText(tune)
  // With matches the field starts empty, and they show until something is typed.
  const matches = hasMatches(tune) ? tune.matches! : []
  const [text, setText] = useState(was && !matches.length ? [was.artist, was.title].filter(Boolean).join(' - ') : '')
  const shown = matches.length && !text.trim() ? matches : null
  const [found, setFound] = useState<Track[]>([])
  useEffect(() => {
    let live = true
    const timer = setTimeout(() => { if (text.trim()) void findTracks(text).then((t) => live && setFound(t)); else setFound([]) }, 150)
    return () => { live = false; clearTimeout(timer) }
  }, [text])
  const put = (to: Partial<Tune>) => { change(store.get(tunesAtom).map((t) => (t.key === tune.key ? { key: t.key, at: t.at, over: t.over, matches: t.matches, ...to } : t)), 'Saved'); done() }
  return (
    <Dialog title={matches.length ? 'Choose track' : was ? 'Change track' : 'Name this track'} className="tracklist" onCancel={done} confirm="Use this name" confirmDisabled={!text.trim()} onConfirm={() => put({ name: split(text) })}>
      <p className="tl-sum">At {clock(tune.at)}. {matches.length ? 'Choose a match, search your library, or write its name.' : 'Choose it from your library, or write its name.'}</p>
      <input className="field" placeholder="Artist - Title" aria-label="Track" value={text} onChange={(e) => setText(e.target.value)} />
      <div className="tl-rows" role="list">
        {shown && <h3 className="tl-group">{matchCount(tune)}</h3>}
        {(shown ?? found).map((t) => <TrackRow key={t.id} track={t} playing={false} clickToPlay onPlay={() => put({ track: t })}
          trail={shown && !tune.maybe && <span className="tl-check">{t.id === tune.track?.id && <span role="img" aria-label="Chosen"><I.Check size={18} /></span>}</span>} subtitle={`${tuneText({ key: 0, at: 0, track: t })!.artist} · ${t.album.name}`} />)}
      </div>
    </Dialog>
  )
}

/** A pasted tracklist: a time anywhere in the line, "w/" for a tune played over the last one. */
function read(text: string, length: number) {
  const out: Tune[] = []
  let left = 0
  for (const line of text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean)) {
    const time = line.match(/[[(]?((?:\d{1,2}:)?\d{1,3}:\d{2})[\])]?/)
    const over = /^w\/\s*/i.test(line)
    const at = time ? parseClock(time[1], length) : over ? out.at(-1)?.at ?? null : null
    if (at === null) { left++; continue }
    const name = (time ? line.replace(time[0], ' ') : line).replace(/^\s*(?:w\/|\d{1,3}[.)])\s*/i, '').replace(/^[\s\-–—|:.]+|[\s\-–—|:]+$/g, '').trim()
    out.push({ key: next++, at, ...(over && !time ? { over: true } : {}), ...(!name || /^\??id\??(\s*[-–—]\s*\??id\??)?$/i.test(name) ? {} : { name: split(name) }) })
  }
  return { out, left }
}

const plain = (s: string) => s.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/\((feat|ft)\.?[^)]*\)/g, '').replace(/[^\p{L}\p{N}]+/gu, ' ').trim()

async function inLibrary(t: Tune): Promise<Tune> {
  if (!t.name) return t
  const { artist, title } = t.name
  const hit = (await findTracks(`${artist.split(/[,&]| x /)[0]} ${plain(title)}`, 10)).find((x) => plain(x.title) === plain(title))
  return hit ? { key: t.key, at: t.at, over: t.over, track: hit } : t
}

function Import({ length, done }: { length: number; done: () => void }) {
  const [text, setText] = useState('')
  const [tunes, setTunes] = useState<Tune[]>([])
  const { left } = read(text, length)
  useEffect(() => {
    let live = true
    const timer = setTimeout(() => void Promise.all(read(text, length).out.map(inLibrary)).then((t) => live && setTunes(t)), 200)
    return () => { live = false; clearTimeout(timer) }
  }, [text, length])
  return (
    <Dialog title="Import a tracklist" className="tracklist" onCancel={done} confirm="Import" confirmDisabled={!tunes.length} onConfirm={() => { change(tunes, 'Imported'); done() }}
      aside={tunes.length ? `${tunes.length} tracks, ${tunes.filter((t) => t.track).length} in your library${left ? `. Without a time: ${left}` : ''}` : undefined}>
      <p className="tl-sum">Paste it here, for example from a YouTube comment. It replaces this tracklist.</p>
      <textarea className="field tl-text num" autoFocus aria-label="Tracklist" placeholder={'00:00 Artist - Title\n01:28 ID - ID\n04:15 Artist - Title'} value={text} onChange={(e) => setText(e.target.value)} />
    </Dialog>
  )
}

function Export({ mix, done }: { mix: Track; done: () => void }) {
  const tunes = useAtomValue(tunesAtom)
  const [copied, setCopied] = useState(false)
  const text = tunes.map((t) => { const n = tuneText(t); return `${t.over ? 'w/' : clock(t.at)} ${n ? [n.artist, n.title].filter(Boolean).join(' - ') : 'ID - ID'}` }).join('\n')
  const save = () => {
    const a = document.createElement('a')
    a.href = URL.createObjectURL(new Blob([text.replace(/\n/g, '\r\n')], { type: 'text/plain' }))
    a.download = `${mix.title}.txt`
    a.click()
    URL.revokeObjectURL(a.href)
  }
  return (
    <Dialog title="Export the tracklist" className="tracklist" onBack={done} onCancel={done} confirm="Save as .txt" onConfirm={save}
      aside={<button type="button" className="pill text" onClick={() => void navigator.clipboard.writeText(text).then(() => setCopied(true))}>{copied ? 'Copied' : 'Copy'}</button>}>
      <textarea className="field tl-text num" readOnly aria-label="Tracklist as text" value={text} />
    </Dialog>
  )
}
