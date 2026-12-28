/* A mix's tracklist: its page, the panel beside the player, the offer on an album, and their dialogs. */
import { getDefaultStore, useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { useParams } from 'react-router'
import { api, art, get, type Schemas, type Track } from '../api/client'
import * as engine from '../player/engine'
import { trackArtwork } from '../lib/albums'
import { totalLength } from '../lib/format'
import { useCoverStyle } from '../lib/hooks'
import { trackMenu } from '../lib/menus'
import { asNew, editTunes, findAgain, hideFound, hideOffer, loadTracklistText, makeTracklists, newTune, readTracklist, useMix, useMixes } from '../lib/mixes'
import { go } from '../lib/nav'
import { albumsAtom, currentAtom, nowPlayingOpenAtom, pausedAtom, positionAtom } from '../state/atoms'
import { openMenuAt, type MenuSpec } from '../state/menu'
import { foundMixesAtom, foundText, knownTunes, maybeTunes, shownMixAtom, tuneArtist, tuneAt, tuneNowAtom, tuneStarts, tuneTitle, type Mix, type Tune } from '../state/tracklist'
import { ArtistsLine } from './ArtistChooser'
import { Cover } from './Cover'
import { Dialog } from './Dialog'
import * as I from './icons'
import { AfterMix } from './NowPlaying'
import { PanelTitles } from './PanelTitles'
import { Page } from './Shell'
import { EmptyLine, PageState, Spinner } from './States'
import { TrackRow, TrackSubtitle } from './TrackRow'

const matchCount = (t: Tune) => `${t.matches.length} matches`
const hasMatches = (t: Tune) => t.matches.length > 1
const hasName = (t: Tune) => !!t.title
const tracks = (n: number) => `${n} ${n === 1 ? 'track' : 'tracks'}`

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

function playFrom(mix: Track, at: number) {
  if (getDefaultStore().get(currentAtom)?.track.id !== mix.id) return engine.playTracks([mix], 0, null, undefined, null, at)
  engine.seek(at)
  engine.play()
}

/** Changes one line. The ones played over it ("w/") keep its time. */
const edit = (mix: Mix, tune: Tune, to: Partial<Tune>, text: string) => editTunes(mix.track.id, (tunes) => {
  const from = tunes.findIndex((t) => t.id === tune.id)
  if (from < 0) return null
  return tunes.map((t, i) => {
    if (i === from) return { ...t, ...to }
    const over = to.start !== undefined && i > from && t.start === tune.start && tunes.slice(from + 1, i + 1).every((x) => x.over)
    return over ? { ...t, start: to.start! } : t
  })
}, text)

/** The start time: a click edits it. Enter saves, Esc leaves it, the arrows move it by a second (Shift: ten). */
function Time({ mix, tune }: { mix: Mix; tune: Tune }) {
  const length = mix.track.durationInSeconds
  const [text, setText] = useState<string | null>(null)
  if (text === null) return <button type="button" className={`tl-time num${tune.over ? ' over' : ''}`} aria-label={`Start time ${clock(tune.start)}`} title={tune.over ? clock(tune.start) : undefined} onClick={() => setText(clock(tune.start))}>{tune.over ? 'w/' : clock(tune.start)}</button>
  const save = () => {
    const at = parseClock(text, length)
    setText(null)
    if (at !== null && at !== tune.start) void edit(mix, tune, { start: at }, `Moved to ${clock(at)}`)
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
  id: t.id, title: tuneTitle(t), artists: [], album: { id: '', name: '' }, genres: [], favorited: false,
  durationInSeconds: 0, trackNumber: 0, discNumber: 1, sortIndex: 0, format: {},
} as unknown as Track)

type View = { kind: 'list' } | { kind: 'pick'; tune: Tune } | { kind: 'import' } | { kind: 'export' }

/** The tunes as native rows. The same on the mix's page and beside the player. */
function Rows({ mix, show, follow }: { mix: Mix; show: (v: View) => void; follow?: boolean }) {
  const { tunes, track } = mix
  const playing = useAtomValue(shownMixAtom)?.track.id === track.id
  const now = useAtomValue(tuneNowAtom)
  const at = useAtomValue(positionAtom)
  const nowIndex = playing && now ? tunes.findIndex((t) => t.id === now.id) : -1
  const nextIndex = nowIndex < 0 ? -1 : tunes.findIndex((t, i) => i > nowIndex && !t.over)
  const box = useRef<HTMLDivElement>(null)
  // Beside the player the list keeps the tune of the moment in view.
  useEffect(() => { if (follow) box.current?.querySelector('.playing')?.scrollIntoView({ block: 'center', behavior: 'smooth' }) }, [follow, nowIndex])
  const menu = (t: Tune) => (): MenuSpec => ({
    label: 'Options for this tune', width: 272, groups: [
      [
        { label: 'Play the mix from here', icon: <I.Play />, onSelect: () => playFrom(track, t.start) },
        ...(t.track ? [
          { label: 'Play this track', icon: <I.Note />, onSelect: () => engine.playTracks([t.track!]) },
          { label: 'Go to album', icon: <I.Albums />, detail: t.track.album.name, onSelect: () => go(`/albums/${t.track!.album.id}`) },
        ] : []),
      ],
      ...(t.maybe ? [[{ label: 'This is right', icon: <I.Check />, onSelect: () => void edit(mix, t, { maybe: false }, 'Saved') }]] : []),
      [
        { label: hasMatches(t) ? 'Choose track' : hasName(t) ? 'Change track' : 'Name this track', icon: <I.Pencil />, detail: hasMatches(t) ? matchCount(t) : undefined, onSelect: () => show({ kind: 'pick', tune: t }) },
        ...(hasName(t) ? [{ label: 'Change to ID - ID', icon: <I.Search />, onSelect: () => void edit(mix, t, { track: undefined, artist: null, title: null, maybe: false, matches: [] }, 'Changed to ID - ID') }] : []),
        { label: 'Add a track after this', icon: <I.Plus />, onSelect: () => void editTunes(track.id, (all) => [...all, newTune(Math.round((t.start + t.end) / 2))], 'Added') },
      ],
      [{ label: 'Remove', icon: <I.Trash />, destructive: true, onSelect: () => void editTunes(track.id, (all) => all.some((x) => x.id === t.id) ? all.filter((x) => x.id !== t.id) : null, 'Removed') }],
    ],
  })
  const subtitle = (t: Tune, i: number) => {
    const by = t.track ? <TrackSubtitle track={t.track} /> : t.artist
    const next = follow && i === nextIndex
    if (!t.maybe && !next) return by
    return <>{t.maybe && (hasMatches(t)
      ? <button type="button" className="tl-maybe num" aria-haspopup="dialog" aria-label={`Maybe. ${matchCount(t)}. Choose track`} onDoubleClick={(e) => e.stopPropagation()} onClick={() => show({ kind: 'pick', tune: t })}>Maybe · {follow ? t.matches.length : matchCount(t)}</button>
      : <span className="tl-maybe">Maybe</span>)}{by}{next && <span className="num">{by ? ' · ' : ''}in {clock(Math.max(0, t.start - at))}</span>}</>
  }
  return (
    <div className={`tl-rows${follow ? ' follow' : ''}`} role="list" ref={box}>
      {tunes.map((t, i) => (
        <TrackRow key={t.id} track={t.track ?? byName(t)} playing={i === nowIndex} onPlay={() => playFrom(track, t.start)} menu={menu(t)} noDrag={!t.track}
          className={`${hasName(t) ? '' : 'tl-id'}${t.maybe ? ' tl-unsure' : ''}${follow && i < nowIndex ? ' tl-done' : ''}`} subtitle={subtitle(t, i)}
          lead={<span onDoubleClick={(e) => e.stopPropagation()}><Time mix={mix} tune={t} /></span>} />
      ))}
    </div>
  )
}

/** For the position bar while a mix plays: where its tunes begin, and which tune is under the mouse. */
export function useTuneMarks() {
  const mix = useAtomValue(shownMixAtom)
  if (!mix) return {}
  return {
    marks: tuneStarts(mix.tunes),
    nameAt: (at: number) => {
      const tune = tuneAt(mix.tunes, at)
      return `${clock(at)}  ${tune ? tuneTitle(tune) : 'ID - ID'}${tune?.maybe ? ' · Maybe' : ''}`
    },
  }
}

/** The dialogs a page or the panel opens: Change track, Import and Export. */
function Views({ mix, view, setView }: { mix: Mix; view: View; setView: (v: View) => void }) {
  const list = () => setView({ kind: 'list' })
  if (view.kind === 'pick') return <Pick mix={mix} tune={view.tune} done={list} />
  if (view.kind === 'import') return <Import mix={mix} done={list} />
  if (view.kind === 'export') return <Export mix={mix} done={list} />
  return null
}

type Progress = Schemas['MixProgressDto']
const foundSoFar = (p: Progress) => `${tracks(p.found ?? 0)} found so far.`
/** Not read aloud at each step. */
const Searched = ({ progress }: { progress: Progress }) => <span aria-live="off">{progress.percent}% of the mix searched.</span>

/** What Coral does with the mix, above its lines. */
function MixStateLine({ mix }: { mix: Mix }) {
  const progress = useMixes()?.mixes.find((m) => m.trackId === mix.track.id)?.progress
  const n = (v: number) => v.toLocaleString('en-GB')
  if (mix.problem) return <div className="state-error" role="alert"><p>{mix.problem}</p></div>
  if (mix.state === 'Failed' || mix.state === 'SearchFailed') return <div className="state-error" role="alert"><p>{mix.state === 'Failed' ? 'Coral can’t read this file.' : 'Couldn’t look for the tracks. Try again.'}</p><button type="button" className="pill text" onClick={() => void findAgain(mix.track)}>Try again</button></div>
  if (mix.state === 'Ready') return null
  return (
    <div className="state-loading" role="status"><Spinner />
      {mix.state === 'Searching' ? progress ? <span className="num">{foundSoFar(progress)} <Searched progress={progress} /></span> : 'Finding the tracks in this mix. This can take a few minutes.'
        : mix.state === 'Waiting' ? 'Waiting for another mix to finish.'
          : <span className="num">Coral is still learning your library: {n(mix.learning?.done ?? 0)} of {n(mix.learning?.total ?? 0)} tracks.{mix.learning?.secondsLeft != null && ` About ${totalLength(mix.learning.secondsLeft)} left.`}</span>}
    </div>
  )
}

/** A mix has a page, like an album. */
export function MixPage() {
  const { id = '' } = useParams()
  const load = useMix(id)
  const found = useAtomValue(foundMixesAtom)
  useEffect(() => { if (id in found) hideFound([id]) }, [id, found])
  return load.data ? <MixView key={id} mix={load.data} /> : <Page title="Tracklist" wash="plain"><PageState load={load} title="Tracklist" label="Loading tracklist" /></Page>
}

function MixView({ mix }: { mix: Mix }) {
  const [view, setView] = useState<View>({ kind: 'list' })
  const { track, tunes } = mix
  const cover = trackArtwork(track, useAtomValue(albumsAtom))
  const known = knownTunes(tunes)
  const maybe = maybeTunes(tunes)
  const here = useAtomValue(currentAtom)?.track.id === track.id
  const paused = useAtomValue(pausedAtom)
  const style = useCoverStyle(art(cover, 'small'))
  const main = track.artists.filter((a) => a.role === 'Main')
  return (
    <Page title={track.title} narrowTitle="" wash="cover" washHeight={640} coverUrl={art(cover, 'small')} style={style}>
      <div className="hero top tl-hero">
        <Cover artwork={cover} alt={`Cover of ${track.title}`} className="art" />
        <div className="meta">
          <h1>{track.title}</h1>
          <ArtistsLine artists={main.length ? main : track.artists} />
          <span className="details num">{['Mix', clock(track.durationInSeconds), known + maybe > 0 && `${known} of ${tracks(tunes.length)} known`, maybe > 0 && `${maybe} maybe`].filter(Boolean).join(' · ')}</span>
          <div className="buttons">
            <button type="button" className="pill accent" onClick={() => here ? engine.toggle() : playFrom(track, 0)}>{here && !paused ? <I.Pause /> : <I.Play />}{here && !paused ? 'Pause' : 'Play'}</button>
            <button type="button" className="pill text" onClick={() => setView({ kind: 'import' })}>Import</button>
            {tunes.length > 0 && <button type="button" className="pill text" onClick={() => setView({ kind: 'export' })}>Export</button>}
            <button type="button" className="ib lg glass" aria-label="More options" aria-haspopup="menu" onClick={(e) => openMenuAt(trackMenu(track, { mixPage: true }), e.currentTarget, null, e.detail === 0)}><I.More /></button>
          </div>
        </div>
      </div>
      <MixStateLine mix={mix} />
      {/* A list that has tunes stays, also while Coral looks again or when that fails. */}
      {tunes.length > 0 && <div className="tracks tl-page"><Rows mix={mix} show={setView} /></div>}
      {mix.state === 'Ready' && known + maybe === 0 && <EmptyLine>Coral found no tracks from your library. Import a tracklist, or name the tracks yourself.</EmptyLine>}
      <Views mix={mix} view={view} setView={setView} />
    </Page>
  )
}

/** On an album's page: Coral takes long tracks for mixes, and the user decides. */
export function MixOffer({ tracks }: { tracks: Track[] }) {
  const suggested = useMixes()?.suggested ?? []
  const mixes = tracks.filter((t) => suggested.includes(t.id))
  const n = mixes.length
  if (!n) return null
  return (
    <div className="offline-card mix-offer" role="status">
      <I.Sparkle size={22} />
      <span className="msg"><b>{n === 1 ? 'This looks like a mix.' : `${n} tracks look like mixes.`}</b> <span>Coral can detect the tracks if they are in your library.</span></span>
      <button type="button" className="pill text" onClick={() => void makeTracklists(mixes)}>{n === 1 ? 'Make a tracklist' : 'Make tracklists'}</button>
      <button type="button" className="ib" aria-label="Hide this" onClick={() => void hideOffer(mixes)}><I.Close size={18} /></button>
    </div>
  )
}

/** In the offer's place while Coral makes the tracklists, and after that what it found. Several mixes: each track's menu goes to its tracklist. */
export function MixWork({ tracks }: { tracks: Track[] }) {
  const found = useAtomValue(foundMixesAtom)
  const mixes = (useMixes()?.mixes ?? []).filter((m) => tracks.some((t) => t.id === m.trackId))
  const working = mixes.filter((m) => m.state === 'Searching' || m.state === 'Waiting' || m.state === 'Learning')
  const n = working.length
  if (!n) {
    const done = mixes.filter((m) => m.trackId in found).map((m) => m.trackId)
    return done.length > 0 && <WorkCard icon={<I.Waveform size={22} />} title="Scan complete." text={`${foundText(done.map((id) => found[id]))}.`} open={done.length === 1 ? done[0] : undefined} hide={() => hideFound(done)} />
  }
  const progress = n === 1 ? working[0].progress : null
  const searching = working.some((m) => m.state === 'Searching')
  const title = searching ? `Finding the tracks in ${n === 1 ? 'this mix' : `${n} mixes`}.`
    : working.some((m) => m.state === 'Waiting') ? 'Waiting for another mix to finish.' : 'Coral is still learning your library.'
  return <WorkCard icon={<Spinner />} title={progress ? foundSoFar(progress) : title}
    text={progress ? <Searched progress={progress} /> : `${searching ? 'This can take a few minutes. ' : ''}Coral can only find tracks that are in your library.`} open={n === 1 ? working[0].trackId : undefined} />
}

function WorkCard({ icon, title, text, open, hide }: { icon: ReactNode; title: string; text: ReactNode; open?: string; hide?: () => void }) {
  return (
    <div className="offline-card mix-offer" role="status">
      {icon}
      <span className="msg num"><b>{title}</b> <span>{text}</span></span>
      {open && <button type="button" className="pill text" onClick={() => go(`/mixes/${open}`)}>Go to tracklist</button>}
      {hide && <button type="button" className="ib" aria-label="Hide this" onClick={hide}><I.Close size={18} /></button>}
    </div>
  )
}

/** Beside the player while a mix plays. It follows the mix, and its header switches to Up next. */
export function MixPanel({ mix, style }: { mix: Mix; style: React.CSSProperties }) {
  const setOpen = useSetAtom(nowPlayingOpenAtom)
  const [view, setView] = useState<View>({ kind: 'list' })
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !document.querySelector('dialog[open]')) setOpen(false) }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [setOpen])
  return (
    <aside className="np" aria-label="Tracklist" style={style}>
      <div className="np-wash" aria-hidden="true" />
      <div className="panel tl-panel">
        <div className="np-head">
          <PanelTitles />
          <button className="ib" aria-label="Close the tracklist" onClick={() => setOpen(false)}><I.Close size={18} /></button>
        </div>
        <Rows mix={mix} show={setView} follow />
        <AfterMix />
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

/** Names a line, or changes its track: from its matches, the library, or by name. */
function Pick({ mix, tune, done }: { mix: Mix; tune: Tune; done: () => void }) {
  // With matches the field starts empty, and they show until something is typed.
  const matches = hasMatches(tune) ? tune.matches : []
  const [text, setText] = useState(hasName(tune) && !matches.length ? [tuneArtist(tune), tuneTitle(tune)].filter(Boolean).join(' - ') : '')
  const shown = matches.length && !text.trim() ? matches : null
  const [found, setFound] = useState<Track[]>([])
  useEffect(() => {
    let live = true
    const timer = setTimeout(() => {
      if (!text.trim()) return setFound([])
      findTracks(text).then((t) => live && setFound(t), (e: unknown) => console.warn('[mixes] search', e))
    }, 150)
    return () => { live = false; clearTimeout(timer) }
  }, [text])
  const put = (to: Partial<Tune>) => { void edit(mix, tune, { maybe: false, ...to }, 'Saved'); done() }
  const pick = (t: Track) => put({ track: t as Tune['track'], title: t.title, artist: null })
  return (
    <Dialog title={matches.length ? 'Choose track' : hasName(tune) ? 'Change track' : 'Name this track'} className="tracklist" onCancel={done} confirm="Use this name" confirmDisabled={!text.trim()} onConfirm={() => put({ track: undefined, ...split(text) })}>
      <p className="tl-sum">At {clock(tune.start)}. {matches.length ? 'Choose a match, search your library, or write its name.' : 'Choose it from your library, or write its name.'}</p>
      <input className="field" placeholder="Artist - Title" aria-label="Track" value={text} onChange={(e) => setText(e.target.value)} />
      <div className="tl-rows" role="list">
        {shown && <h3 className="tl-group">{matchCount(tune)}</h3>}
        {(shown ?? found).map((t) => <TrackRow key={t.id} track={t} playing={false} clickToPlay noDrag onPlay={() => pick(t)}
          trail={shown && !tune.maybe && <span className="tl-check">{t.id === tune.track?.id && <span role="img" aria-label="Chosen"><I.Check size={18} /></span>}</span>}
          subtitle={`${t.artists.filter((a) => a.role === 'Main').map((a) => a.name).join(', ')} · ${t.album.name}`} />)}
      </div>
    </Dialog>
  )
}

function Import({ mix, done }: { mix: Mix; done: () => void }) {
  const [text, setText] = useState('')
  const [read, setRead] = useState<{ text: string; list: Schemas['MixImportDto'] } | null>(null)
  const [problem, setProblem] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const id = mix.track.id
  useEffect(() => {
    if (!text.trim()) return
    let live = true
    const timer = setTimeout(() => readTracklist(id, text).then((list) => { if (live) { setRead({ text, list }); setProblem(null) } },
      (e: unknown) => { if (live) setProblem(e instanceof Error ? e.message : 'Something went wrong.') }), 200)
    return () => { live = false; clearTimeout(timer) }
  }, [id, text])
  // Only what was read from the text as it is now
  const list = read && read.text === text ? read.list : null
  const save = async () => {
    if (!list) return
    setBusy(true)
    const saved = await editTunes(id, () => list.tunes.map(asNew), 'Imported', true)
    setBusy(false)
    if (saved === 'saved') return done()
    // The text stays. The new revision is loaded, so Import works again.
    setProblem(saved === 'changed' ? 'The tracklist changed. Try again.' : 'Couldn’t save the tracklist. Try again.')
  }
  return (
    <Dialog title="Import a tracklist" className="tracklist" onCancel={done} confirm="Import" confirmDisabled={!list?.tunes.length} busy={busy} onConfirm={() => void save()}
      aside={problem ? <span className="cant-play" role="alert">{problem}</span>
        : !list ? text.trim() && 'Reading…' : [list.tunes.length && `${tracks(list.tunes.length)}, ${list.tunes.filter((t) => t.track).length} in your library`, list.withoutTime && `Without a time: ${list.withoutTime}`].filter(Boolean).join('. ')}>
      <p className="tl-sum">Paste it here, for example from a YouTube comment. It replaces this tracklist.</p>
      <textarea className="field tl-text num" autoFocus aria-label="Tracklist" placeholder={'00:00 Artist - Title\n01:28 ID - ID\n04:15 Artist - Title'} value={text} onChange={(e) => { setText(e.target.value); setProblem(null) }} />
    </Dialog>
  )
}

function Export({ mix, done }: { mix: Mix; done: () => void }) {
  const [text, setText] = useState('')
  const [copied, setCopied] = useState(false)
  useEffect(() => { loadTracklistText(mix.track.id).then(setText, (e: unknown) => console.warn('[mixes] export', e)) }, [mix])
  const save = () => {
    const a = document.createElement('a')
    a.href = URL.createObjectURL(new Blob([text.replace(/\n/g, '\r\n')], { type: 'text/plain' }))
    a.download = `${mix.track.title}.txt`
    a.click()
    URL.revokeObjectURL(a.href)
  }
  return (
    <Dialog title="Export the tracklist" className="tracklist" onBack={done} onCancel={done} confirm="Save as .txt" confirmDisabled={!text} onConfirm={save}
      aside={<button type="button" className="pill text" disabled={!text} onClick={() => void navigator.clipboard.writeText(text).then(() => setCopied(true))}>{copied ? 'Copied' : 'Copy'}</button>}>
      <textarea className="field tl-text num" readOnly aria-label="Tracklist as text" value={text} />
    </Dialog>
  )
}
