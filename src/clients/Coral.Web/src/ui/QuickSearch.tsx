import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useAtom, useAtomValue } from 'jotai'
import { useEffect, useRef, useState, type KeyboardEvent as ReactKeyboardEvent } from 'react'
import { useNavigate } from 'react-router'
import { api, get, type PlaylistSummary, type SimpleAlbum } from '../api/client'
import { keys, usePlaylists } from '../api/queries'
import { rememberAlbums, trackArtists, trackArtwork } from '../lib/albums'
import { artistLine } from '../lib/format'
import { useDelayed } from '../lib/hooks'
import { bpmLabel, bpmText, keyLabel, keyText } from '../lib/musicalKey'
import * as engine from '../player/engine'
import { albumsAtom, keyNotationAtom, showBpmAtom, showKeyAtom } from '../state/atoms'
import { menuAtom } from '../state/menu'
import { isMac, quickSearchOpenAtom, type QuickItem, type QuickView } from '../state/quickSearch'
import { Cover, Mosaic } from './Cover'
import * as I from './icons'
import { Spinner } from './States'

/** Quick search (Ctrl+K / ⌘K): a panel over the page with a field and one list of results. */
const groups = [
  { title: 'Top result', has: (i: QuickItem) => 'top' in i && !!i.top },
  { title: 'Tracks', has: (i: QuickItem) => i.kind === 'track' && !i.top },
  { title: 'Albums', has: (i: QuickItem) => i.kind === 'album' && !i.top },
  { title: 'Artists', has: (i: QuickItem) => i.kind === 'artist' && !i.top },
  { title: 'Playlists', has: (i: QuickItem) => i.kind === 'playlist' },
]

const isQuickKey = (e: KeyboardEvent) => (isMac ? e.metaKey && !e.ctrlKey : e.ctrlKey && !e.metaKey) && !e.altKey && !e.shiftKey
  && (e.code === 'KeyK' || e.key.toLowerCase() === 'k')

/** Mounted in the signed-in shell: the keys open and close the panel. */
export function QuickSearch() {
  const [open, setOpen] = useAtom(quickSearchOpenAtom)
  const menu = useAtomValue(menuAtom)
  const back = useRef<HTMLElement | null>(null)
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      // Phone widths have no keyboard and no panel: the browser keeps its keys there.
      if (!isQuickKey(e) || window.innerWidth < 768) return
      e.preventDefault()
      e.stopPropagation()
      if (open) { setOpen(false); return }
      if (menu || document.querySelector('dialog[open]')) return
      back.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
      setOpen(true)
    }
    window.addEventListener('keydown', onKey, true)
    return () => window.removeEventListener('keydown', onKey, true)
  }, [open, menu, setOpen])
  // Closed: focus goes back to where it was. The panel is gone by now, so the page is no longer inert.
  useEffect(() => {
    const el = back.current
    if (open || !el) return
    back.current = null
    if (el.isConnected) el.focus({ preventScroll: true })
  }, [open])
  if (!open) return null
  return <QuickSearchLive onClose={() => setOpen(false)} />
}

type Answer = { q: string; items: QuickItem[] }

/** Debounce 150 ms. */
function useDebounced(value: string, ms: number) {
  const [v, setV] = useState(value)
  useEffect(() => {
    const t = setTimeout(() => setV(value), ms)
    return () => clearTimeout(t)
  }, [value, ms])
  return v
}

function toItems(r: Awaited<ReturnType<typeof search>>, q: string, playlists: PlaylistSummary[]): QuickItem[] {
  const top = r.topResult
  const items: QuickItem[] = []
  if (top?.kind === 'Track' && top.track) items.push({ kind: 'track', track: top.track, top: true })
  if (top?.kind === 'Album' && top.album) items.push({ kind: 'album', album: top.album, top: true })
  if (top?.kind === 'Artist' && top.artist) items.push({ kind: 'artist', artist: top.artist, top: true })
  const notTop = (id: string) => id !== (top?.track?.id ?? top?.album?.id ?? top?.artist?.id)
  for (const t of r.tracks.filter((t) => notTop(t.id)).slice(0, 4)) items.push({ kind: 'track', track: t })
  for (const a of r.albums.filter((a) => notTop(a.id)).slice(0, 3)) items.push({ kind: 'album', album: a })
  for (const a of r.artists.filter((a) => notTop(a.id)).slice(0, 3)) items.push({ kind: 'artist', artist: a })
  const lower = q.toLowerCase()
  for (const p of playlists.filter((p) => p.name.toLowerCase().includes(lower)).slice(0, 3)) items.push({ kind: 'playlist', playlist: p })
  return items
}

async function search(q: string) {
  const r = await get(api.GET('/api/search', { params: { query: { query: q, type: 'All', limit: 24 } } }))
  rememberAlbums([...r.data.albums, ...r.data.tracks.map((t) => t.album)])
  return r.data
}

/** The open panel: its own text, its own search, keys and picking. */
function QuickSearchLive({ onClose }: { onClose: () => void }) {
  const navigate = useNavigate()
  const playlists = usePlaylists()
  const [text, setText] = useState('')
  const typed = text.trim()
  const q = useDebounced(typed, 150)
  // Each answer is kept under its own text, so a late answer for older text never shows as the newer one.
  // The rows of the older text stay (placeholder) until the answer for the current text comes.
  const query = useQuery({
    queryKey: keys.quickSearch(q),
    queryFn: async () => ({ q, r: await search(q) }),
    enabled: !!q,
    placeholderData: keepPreviousData,
  })
  const shown: Answer | undefined = typed && query.data ? { q: query.data.q, items: toItems(query.data.r, query.data.q, playlists) } : undefined
  const ready = !!shown && shown.q === typed && !query.isPlaceholderData
  const error = typed && q === typed && query.isError ? (query.error instanceof Error && query.error.message) || 'Couldn’t reach the server.' : undefined
  const loading = useDelayed(!!typed && !ready && !error, 300)
  const [selected, setSelected] = useState(0)
  // Enter before the answer for the current text: the first row is picked when it comes. Typing again, moving the
  // selection, an error or Try again cancels it. With no results nothing is picked.
  const [enterFor, setEnterFor] = useState<string | null>(null)
  const pending = enterFor === typed && !error
  // A new answer (or the old rows becoming the current text's): the first row is selected.
  const answer = shown ? `${ready}:${shown.q}` : ''
  const [answerShown, setAnswerShown] = useState(answer)
  if (answer !== answerShown) {
    setAnswerShown(answer)
    setSelected(0)
  }
  const pick = (i: number) => {
    if (!shown) return
    const item = shown.items[i]
    onClose()
    if (!item) void navigate(`/search?q=${encodeURIComponent(shown.q)}`)
    else if (item.kind === 'track') engine.playTracks([item.track], 0, { kind: 'search', id: shown.q })
    else if (item.kind === 'album') void navigate(`/albums/${item.album.id}`)
    else if (item.kind === 'artist') void navigate(`/artists/${item.artist.id}`)
    else void navigate(`/playlists/${item.playlist.id}`)
  }
  const pickFirst = pending && ready && !!shown?.items.length
  useEffect(() => {
    if (pickFirst) pick(0)
  })

  const view: QuickView = {
    text,
    items: shown?.items ?? [],
    selected,
    loading,
    none: shown && !shown.items.length && !error ? shown.q : undefined,
    error: error || undefined,
  }
  const last = view.items.length
  const move = (to: number) => {
    setEnterFor(null)
    setSelected(Math.max(0, Math.min(last, to)))
  }
  const onKeyDown = (e: ReactKeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault()
      if (last) move(selected + (e.key === 'ArrowDown' ? 1 : -1))
    } else if (e.key === 'Enter') {
      // The Enter that ends an input method's composition is not a pick.
      if (e.nativeEvent.isComposing || e.keyCode === 229) return
      e.preventDefault()
      if (!typed) return
      if (ready) { if (last) pick(selected) } else if (!error) setEnterFor(typed)
    } else if (e.key === 'Escape') {
      // The Up next panel and others close on Esc too: only the panel closes.
      e.stopPropagation()
    }
  }
  return (
    <QuickSearchPanel view={view} onText={(t) => { setEnterFor(null); setText(t) }} onKeyDown={onKeyDown} onClose={onClose}
      onHover={(i) => { if (i !== selected) move(i) }} onPick={pick} onRetry={() => { setEnterFor(null); void query.refetch() }} />
  )
}

function QuickSearchPanel({ view, onText, onKeyDown, onClose, onHover, onPick, onRetry }: {
  view: QuickView
  onText: (text: string) => void
  onKeyDown: (e: ReactKeyboardEvent<HTMLInputElement>) => void
  onClose: () => void
  onHover: (i: number) => void
  onPick: (i: number) => void
  onRetry: () => void
}) {
  const ref = useRef<HTMLDialogElement>(null)
  const list = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const d = ref.current
    if (!d) return
    if (!d.open) d.showModal()
    d.querySelector('input')?.focus({ preventScroll: true })
  }, [])
  const optionId = (i: number) => `qs-opt-${i}`
  useEffect(() => {
    list.current?.querySelector(`#${optionId(view.selected)}`)?.scrollIntoView({ block: 'nearest' })
  }, [view.selected])
  const indexed = view.items.map((item, index) => ({ item, index }))
  const showList = view.items.length > 0
  // Tab stays inside: the field, and Try again when it shows.
  const trapTab = (e: ReactKeyboardEvent<HTMLDialogElement>) => {
    if (e.key !== 'Tab') return
    e.preventDefault()
    const stops = [...e.currentTarget.querySelectorAll<HTMLElement>('input, button')]
    const at = stops.findIndex((el) => el === document.activeElement)
    const next = stops[(at + (e.shiftKey ? -1 : 1) + stops.length) % stops.length] as HTMLElement | undefined
    next?.focus()
  }
  // Rows keep the focus in the field: the pointer selects and picks.
  const rowProps = (i: number) => ({
    onMouseMove: () => onHover(i),
    onMouseDown: (e: React.MouseEvent) => e.preventDefault(),
    onClick: () => onPick(i),
  })
  return (
    <dialog ref={ref} className="qs" aria-label="Quick search" onKeyDown={trapTab}
      onCancel={(e) => { e.preventDefault(); onClose() }} onClose={onClose}
      onClick={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div className="qs-field">
        <I.Search size={22} />
        <input type="text" placeholder="Search" value={view.text} onChange={(e) => onText(e.target.value)} onKeyDown={onKeyDown}
          role="combobox" aria-expanded={showList} aria-controls="qs-list" aria-autocomplete="list"
          aria-activedescendant={showList ? optionId(view.selected) : undefined} autoComplete="off" spellCheck={false} />
        {view.loading && <Spinner label="Searching" />}
      </div>
      {showList && (
        <div ref={list} className="qs-list" id="qs-list" role="listbox" aria-label="Results">
          {groups.map((g) => {
            const rows = indexed.filter(({ item }) => g.has(item))
            if (!rows.length) return null
            return (
              <div key={g.title} role="group" aria-labelledby={`qs-g-${g.title.replace(' ', '-')}`}>
                <div className="qs-hdr" id={`qs-g-${g.title.replace(' ', '-')}`} role="presentation">{g.title}</div>
                {rows.map(({ item, index }) => <Row key={index} id={optionId(index)} item={item} selected={view.selected === index} {...rowProps(index)} />)}
              </div>
            )
          })}
          <div className="qs-sep" role="presentation" />
          <div className={`qs-row${view.selected === view.items.length ? ' sel' : ''}`} id={optionId(view.items.length)} role="option"
            aria-selected={view.selected === view.items.length} {...rowProps(view.items.length)}>
            <span className="qs-art icon"><I.Search size={20} /></span>
            <span className="qs-t"><b className="ell">Show all results</b></span>
            <span className="qs-act">Open</span>
          </div>
        </div>
      )}
      {view.none !== undefined && (
        <div className="qs-state" role="status">
          <b>No results for “{view.none}”</b>
          <p>Check the spelling, or try an artist, album or track name.</p>
        </div>
      )}
      {view.error && (
        <div className="qs-state" role="alert">
          <p>{view.error}</p>
          <button type="button" className="pill small" onClick={onRetry}>Try again</button>
        </div>
      )}
    </dialog>
  )
}

function Row({ id, item, selected, ...on }: {
  id: string; item: QuickItem; selected: boolean
  onMouseMove: () => void; onMouseDown: (e: React.MouseEvent) => void; onClick: () => void
}) {
  const albums = useAtomValue(albumsAtom)
  const notation = useAtomValue(keyNotationAtom)
  const showKey = useAtomValue(showKeyAtom)
  const showBpm = useAtomValue(showBpmAtom)
  const { art, title, line } = describe(item, albums)
  const track = item.kind === 'track' ? item.track : undefined
  const description = track && [showKey && keyLabel(track, notation), showBpm && bpmLabel(track)].filter(Boolean).join('. ')
  return (
    <div className={`qs-row${selected ? ' sel' : ''}`} id={id} role="option" aria-selected={selected}
      {...(description ? { 'aria-description': description } : {})} {...on}>
      {art}
      <span className="qs-t"><b className="ell">{title}</b><i className="ell">{line}</i></span>
      {track && showKey && <span className={`k num ${notation}`} aria-hidden="true">{keyText(track, notation)}</span>}
      {track && showBpm && <span className="bpm num" aria-hidden="true">{bpmText(track)}</span>}
      <span className="qs-act">{track ? 'Play' : 'Open'}</span>
    </div>
  )
}

function describe(item: QuickItem, albums: Map<string, SimpleAlbum>) {
  switch (item.kind) {
    case 'track': {
      const t = item.track
      const artists = trackArtists(t)
      return {
        art: <Cover artwork={trackArtwork(t, albums)} alt="" size="small" className="qs-art" />,
        title: t.title,
        line: item.top ? `Track · ${artists}` : `${artists} · ${t.album.name}`,
      }
    }
    case 'album': {
      const a = item.album
      const by = artistLine(a.artists, a.type)
      return {
        art: <Cover artwork={a.artworks} alt="" size="small" className="qs-art" />,
        title: a.name,
        line: (item.top ? ['Album', by] : [by, a.releaseYear]).filter(Boolean).join(' · '),
      }
    }
    case 'artist':
      return { art: <span className="qs-art person"><I.Person size={22} /></span>, title: item.artist.name, line: 'Artist' }
    case 'playlist': {
      const n = item.playlist.trackCount
      return { art: <span className="qs-art"><Mosaic artworks={item.playlist.artworks} small /></span>, title: item.playlist.name, line: `${n} ${n === 1 ? 'track' : 'tracks'}` }
    }
  }
}
