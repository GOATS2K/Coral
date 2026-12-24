import { useAtomValue } from 'jotai'
import { memo, useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type FocusEvent, type KeyboardEvent, type ReactNode } from 'react'
import { Link, NavigationType, useLocation, useNavigationType, useSearchParams } from 'react-router'
import { api, get, type Schemas, type SimpleAlbum, type Track } from '../api/client'
import { rememberAlbums } from '../lib/albums'
import { artistLine, plural } from '../lib/format'
import { keys } from '../api/queries'
import { useServer } from '../lib/hooks'
import { contentScroller, placeOf, useKeepPlace } from '../lib/keepPlace'
import { trackMenu } from '../lib/menus'
import type { Run } from '../lib/playFromServer'
import { useRowWindow, type RowMetrics } from '../lib/rowWindow'
import { playMatches, useMatches, type MatchFilter } from '../lib/searchMatches'
import * as engine from '../player/engine'
import { currentAtom } from '../state/atoms'
import { AlbumCard, Section } from '../ui/Cards'
import { Cover } from '../ui/Cover'
import * as I from '../ui/icons'
import { SearchField } from '../ui/SearchField'
import { Page } from '../ui/Shell'
import { PickList } from '../lib/picking'
import { TrackRow, TrackSubtitle } from '../ui/TrackRow'
import { LoadError } from '../ui/States'

type Filter = 'All' | 'Tracks' | 'Albums' | 'Artists'
const filters: Filter[] = ['All', 'Tracks', 'Albums', 'Artists']

function useDebounced<T>(value: T, ms: number) {
  const [v, setV] = useState(value)
  useEffect(() => {
    const t = setTimeout(() => setV(value), ms)
    return () => clearTimeout(t)
  }, [value, ms])
  return v
}

/** What Search keeps of a visit: the list it was on, how many pages of it were loaded and how its rows lay out. */
type Visit = { list: string; pages: number; rows?: RowMetrics }

/**
 * Each visit gets its own page, with the place it had: Search can open from Search (the player's title, Quick search,
 * Back). Typing and the filters replace the history entry, so they stay in the visit and the field keeps the focus.
 */
export function Search() {
  const { key } = useLocation()
  const how = useNavigationType()
  const [at, setAt] = useState({ key, visit: key })
  if (at.key !== key) setAt({ key, visit: how === NavigationType.Replace ? at.visit : key })
  return <SearchVisit key={at.visit} />
}

function SearchVisit() {
  const [params, setParams] = useSearchParams()
  const { key: entry } = useLocation()
  const q = useDebounced((params.get('q') ?? '').trim(), 200)
  const filter = (params.get('type') as Filter | null) ?? 'All'
  const list = `${filter}|${q}`
  const [back] = useState(() => { const p = placeOf<Visit>(entry); return p?.state.list === list ? p : undefined })
  const result = useServer(keys.search(q, 'All'), async () => {
    const r = await get(api.GET('/api/search', { params: { query: { query: q, type: 'All', limit: 24 } } }))
    rememberAlbums([...r.data.albums, ...r.data.tracks.map((t) => t.album)])
    return r
  }, { enabled: !!q && filter === 'All' })
  const current = useAtomValue(currentAtom)
  const r = filter === 'All' ? result.data?.data : undefined
  const setFilter = (f: Filter) => {
    const next = new URLSearchParams(params)
    if (f === 'All') next.delete('type'); else next.set('type', f)
    setParams(next, { replace: true })
  }
  // Another text or filter is another list: it starts at the top. The first one starts where Page put it.
  const first = useRef(list)
  useEffect(() => {
    if (first.current === list) return
    first.current = ''
    contentScroller()?.scrollTo({ top: 0 })
  }, [list])
  const [visit, setVisit] = useState<Visit>(back?.state ?? { list, pages: 1 })
  useKeepPlace<Visit>(entry, visit.list === list ? visit : { list, pages: 1 })

  const tracks = r?.tracks ?? []
  // Nothing at all for the term: no chips, just the centred message. A filter with nothing keeps its chips.
  const none = !!r && !r.topResult && !r.tracks.length && !r.albums.length && !r.artists.length
  const shownQuery = params.get('q')?.trim() ?? ''

  return (
    <Page title="Search" restoreScroll={back?.scroll}>
      {/* The narrow sidebar has no field: the page carries its own (index.css, .page-search). */}
      <SearchField className="page-search" focusIfVisible />
      {q && !none && (
        <div className="chips" role="group" aria-label="Show">
          {filters.map((f) => <button key={f} className="chip" aria-pressed={filter === f} onClick={() => setFilter(f)}>{f}</button>)}
        </div>
      )}
      {none && q === shownQuery && <NoResults q={q} />}
      {filter === 'All' && result.error && <LoadError message={result.error} retrying={result.loading} onRetry={result.reload} />}
      {r && (
        <>
          {(r.topResult || tracks.length > 0) && (
            <div className="search-top">
              {r.topResult && (
                <section>
                  <div className="h2"><h2>Top result</h2></div>
                  <TopResult top={r.topResult} q={q} />
                </section>
              )}
              {tracks.length > 0 && (
                <section>
                  <div className="h2"><h2>Tracks</h2>{r.totalTracks > 4 && <button className="link" onClick={() => setFilter('Tracks')}>See all</button>}</div>
                  <div role="list" style={{ margin: '0 -12px' }}>
                    {tracks.slice(0, 4).map((t, i) => (
                      <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={<TrackSubtitle track={t} album />} menu={() => trackMenu(t)}
                        onPlay={() => playMatches(q, i, { first: 0, tracks }, r.totalTracks)} />
                    ))}
                  </div>
                </section>
              )}
            </div>
          )}
          {r.albums.length > 0 && (
            <CardRow title="Albums" total={r.totalAlbums} onAll={() => setFilter('Albums')}>
              {r.albums.map((a) => <AlbumCard key={a.id} album={a} />)}
            </CardRow>
          )}
          {r.artists.length > 0 && (
            <CardRow title="Artists" total={r.totalArtists} onAll={() => setFilter('Artists')}>
              {r.artists.map((a) => <ArtistCard key={a.id} artist={a} />)}
            </CardRow>
          )}
        </>
      )}
      {q && filter !== 'All' && <Matches key={list} list={list} q={q} type={filter} back={back?.state.list === list ? back.state : undefined} onVisit={setVisit} />}
    </Page>
  )
}

function NoResults({ q }: { q: string }) {
  return (
    <div className="search-none" role="status">
      <h2>No results for “{q}”</h2>
      <p>Check the spelling, or try an artist, album or track name.</p>
    </div>
  )
}

/** One row of cards. "See all" shows when there are more matches than the row holds at its width. */
function CardRow({ title, total, onAll, children }: { title: string; total: number; onAll: () => void; children: ReactNode }) {
  const row = useRef<HTMLDivElement>(null)
  const [holds, setHolds] = useState(Infinity)
  useLayoutEffect(() => {
    const el = row.current
    if (!el) return
    const measure = () => {
      const card = el.firstElementChild
      if (!card) return
      const style = getComputedStyle(el)
      const gap = parseFloat(style.columnGap) || 0
      const width = el.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight)
      // Half a pixel for widths the browser rounds.
      setHolds(Math.floor((width + gap + 0.5) / (card.getBoundingClientRect().width + gap)))
    }
    measure()
    const size = new ResizeObserver(measure)
    size.observe(el)
    return () => size.disconnect()
  }, [])
  return (
    <Section title={title} more={total > holds ? { onClick: onAll } : undefined}>
      <div className="cards one-row" ref={row}>{children}</div>
    </Section>
  )
}

const noun = { Tracks: 'track', Albums: 'album', Artists: 'artist' } as const

/** A filter: the count, then every match, more as it scrolls. Only the rows near the screen are in the page. */
function Matches({ list, q, type, back, onVisit }: { list: string; q: string; type: MatchFilter; back?: Visit; onVisit: (v: Visit) => void }) {
  const box = useRef<HTMLDivElement>(null)
  const [view, setView] = useState<{ first: number; last: number } | null>(null)
  const { rows, total, pages, sentinel, last } = useMatches<MatchItem>(q, type, view, back?.pages ?? 1)
  const near = useRowWindow(box, rows.length, back?.rows)
  if (near.view !== view) setView(near.view)
  // The row with the focus stays in the page wherever the list scrolls, at its own place: the keys scroll from it.
  const [focused, setFocused] = useState<string | null>(null)
  const kept = useMemo(() => focused === null ? -1 : rows.findIndex((r) => r.item.id === focused), [rows, focused])
  const drawn = rows.slice(near.from, near.to)
  if (kept >= 0 && kept < near.from) drawn.unshift(rows[kept])
  else if (kept >= near.to) drawn.push(rows[kept])
  const away = kept >= 0 && (kept < near.from || kept >= near.to) ? near.place(kept) : undefined
  const styleOf = (id: string) => id === focused ? away : undefined
  const children = () => Array.from(box.current?.children ?? [])
  const childOf = (el: Element) => children().findIndex((c) => c.contains(el))
  const onFocus = (e: FocusEvent) => setFocused(drawn[childOf(e.target)]?.item.id ?? null)
  // The window losing the focus blurs too, but its element stays the active one.
  const onBlur = () => { if (!box.current?.contains(document.activeElement)) setFocused(null) }
  // Tab from a row that has scrolled away goes on where the list is, so it never jumps back.
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key !== 'Tab' || e.altKey || e.ctrlKey || e.metaKey || kept < 0 || !near.view || (kept >= near.view.first && kept <= near.view.last)) return
    const top = contentScroller()?.getBoundingClientRect().top ?? 0
    const next = children().find((c) => !c.contains(document.activeElement) && c.getBoundingClientRect().top >= top + topBar)
    const target = next?.matches(focusable) ? next : next?.querySelector(focusable)
    if (!(target instanceof HTMLElement)) return
    e.preventDefault()
    target.focus({ preventScroll: true })
  }
  const current = useAtomValue(currentAtom)
  const { metrics } = near
  useEffect(() => onVisit({ list, pages, rows: metrics }), [list, pages, metrics, onVisit])
  const error = last.data ? undefined : last.error?.message
  const retry = () => void last.refetch()
  // One function for every row, so a new page or a scroll draws none of the old rows again.
  const now = useRef({ rows, total })
  useEffect(() => { now.current = { rows, total } }, [rows, total])
  const play = useCallback((index: number) => playMatches(q, index, around(now.current.rows as Row<Track>[], index), now.current.total ?? 0), [q])
  const picks = useMemo(() => (type === 'Tracks' ? rows.map((r) => r.item as Track) : []), [type, rows])
  if (total === 0) return <NoResults q={q} />
  return (
    <>
      {total !== undefined && <p className="count num">{plural(total, noun[type])}</p>}
      {/* Ctrl/⌘- and Shift-click pick among the matches loaded */}
      <PickList.Provider value={picks}>
      <div ref={box} style={near.style} onFocus={onFocus} onBlur={onBlur} onKeyDown={onKeyDown} {...(type === 'Tracks' ? { role: 'list', className: 'tracks' } : { className: 'cards wrap' })}>
        {type === 'Tracks' && (drawn as Row<Schemas['TrackDto']>[]).map(({ item: t, index }) => (
          <TrackMatch key={t.id} track={t} index={index} of={total ?? 0} playing={current?.track.id === t.id} onPlay={play} style={styleOf(t.id)} />
        ))}
        {type === 'Albums' && (drawn as Row<SimpleAlbum>[]).map(({ item }) => <AlbumMatch key={item.id} album={item} style={styleOf(item.id)} />)}
        {type === 'Artists' && (drawn as Row<Schemas['SimpleArtistDto']>[]).map(({ item }) => <ArtistMatch key={item.id} artist={item} style={styleOf(item.id)} />)}
      </div>
      </PickList.Provider>
      {error && <LoadError message={error} retrying={last.isFetching} onRetry={retry} />}
      {sentinel}
    </>
  )
}

// A list can have thousands of rows: each draws once, and again only when it changes.
const TrackMatch = memo(function TrackMatch({ track, index, of, playing, onPlay, style }: { style?: CSSProperties; track: Track; index: number; of: number; playing: boolean; onPlay: (index: number) => void }) {
  return (
    <TrackRow track={track} playing={playing} subtitle={<TrackSubtitle track={track} album />} menu={() => trackMenu(track)} onPlay={() => onPlay(index)}
      rowProps={{ 'aria-setsize': of, 'aria-posinset': index + 1, style }} />
  )
})
const AlbumMatch = memo(AlbumCard)
const ArtistMatch = memo(ArtistCard)

type MatchItem = Schemas['TrackDto'] | SimpleAlbum | Schemas['SimpleArtistDto']
type Row<T> = { item: T; index: number }

/** What Tab stops at in a row or card, and the height of the top bar that lies over the list. */
const focusable = 'a[href], button, [tabindex="0"]', topBar = 64

/** The loaded tracks around a place, up to a gap (a match that showed twice), so each one's place is the server's. */
function around(rows: Row<Track>[], index: number): Run {
  const at = rows.findIndex((r) => r.index === index)
  let first = at, end = at + 1
  while (first > 0 && rows[first - 1].index === rows[first].index - 1) first--
  while (end < rows.length && rows[end].index === rows[end - 1].index + 1) end++
  return { first: rows[first].index, tracks: rows.slice(first, end).map((r) => r.item) }
}

/** Top result has no Play button (iOS rule). A track plays alone, as on iOS. An artist or album opens its page. */
function TopResult({ top, q }: { top: Schemas['SearchTopResult'], q: string }) {
  if (top.kind === 'Artist' && top.artist) {
    return (
      <Link to={`/artists/${top.artist.id}`} className="top-result">
        <div className="person"><I.Person size={44} /></div>
        <span><b className="ell">{top.artist.name}</b><i>Artist</i></span>
      </Link>
    )
  }
  if (top.kind === 'Album' && top.album) {
    return (
      <Link to={`/albums/${top.album.id}`} className="top-result">
        <Cover artwork={top.album.artworks} alt={`Cover of ${top.album.name}`} className="tile" size="small" />
        <span><b className="ell">{top.album.name}</b><i className="ell">{['Album', artistLine(top.album.artists, top.album.type)].filter(Boolean).join(' · ')}</i></span>
      </Link>
    )
  }
  if (top.kind === 'Track' && top.track) {
    const t = top.track
    return (
      <button type="button" className="top-result" aria-label={`Top result: ${t.title}, Track`}
        onClick={() => engine.playTracks([t], 0, { kind: 'search', id: q })}>
        <Cover artwork={t.album.artworks} alt={`Cover of ${t.album.name}`} className="tile" size="small" />
        <span><b className="ell">{t.title}</b><i className="ell">Track · {t.artists.map((a) => a.name).join(', ')}</i></span>
      </button>
    )
  }
  return null
}

function ArtistCard({ artist, style }: { artist: Schemas['SimpleArtistDto']; style?: CSSProperties }) {
  return (
    <Link to={`/artists/${artist.id}`} className="card" style={style}>
      <div className="person"><I.Person size={56} /></div>
      <b className="ell">{artist.name}</b>
      <i>Artist</i>
    </Link>
  )
}
