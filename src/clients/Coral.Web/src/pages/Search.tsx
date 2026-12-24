import { useAtomValue } from 'jotai'
import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { Link, useLocation, useSearchParams } from 'react-router'
import { api, get, type Schemas, type SimpleAlbum, type Track } from '../api/client'
import { rememberAlbums } from '../lib/albums'
import { artistLine, plural } from '../lib/format'
import { keys } from '../api/queries'
import { useServer } from '../lib/hooks'
import { contentScroller, placeOf, useKeepPlace } from '../lib/keepPlace'
import { trackMenu } from '../lib/menus'
import { playMatches, useMatches, type MatchFilter } from '../lib/searchMatches'
import * as engine from '../player/engine'
import { currentAtom } from '../state/atoms'
import { AlbumCard, Section } from '../ui/Cards'
import { Cover } from '../ui/Cover'
import * as I from '../ui/icons'
import { SearchField } from '../ui/SearchField'
import { Page } from '../ui/Shell'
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

/** What Search keeps of a visit: the list it was on and how many pages of it were loaded. */
type Visit = { list: string; pages: number }

export function Search() {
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
  const [pages, setPages] = useState({ list, pages: back?.state.pages ?? 1 })
  useKeepPlace<Visit>(entry, { list, pages: pages.list === list ? pages.pages : 1 })
  const onPages = useCallback((n: number) => setPages({ list, pages: n }), [list])

  const tracks = r?.tracks ?? []
  // Nothing at all for the term: no chips, just the centred message. A filter with nothing keeps its chips.
  const none = !!r && !r.topResult && !r.tracks.length && !r.albums.length && !r.artists.length
  const shownQuery = params.get('q')?.trim() ?? ''

  return (
    <Page title="Search" restoreScroll={back?.scroll}>
      {/* Below 1024 there is no sidebar field: the page carries its own (index.css, .page-search). */}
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
                        onPlay={() => playMatches(q, i, tracks, r.totalTracks)} />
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
      {q && filter !== 'All' && <Matches key={list} q={q} type={filter} open={back?.state.pages ?? 1} onPages={onPages} />}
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

/** A filter: the count, then every match, more as it scrolls. */
function Matches({ q, type, open, onPages }: { q: string; type: MatchFilter; open: number; onPages: (n: number) => void }) {
  const list = useRef<HTMLDivElement>(null)
  const { rows, total, pages, sentinel, last } = useMatches<MatchItem>(q, type, list, open)
  const current = useAtomValue(currentAtom)
  useEffect(() => onPages(pages), [pages, onPages])
  const error = last.data ? undefined : last.error?.message
  const retry = () => void last.refetch()
  if (total === 0) return <NoResults q={q} />
  return (
    <>
      {total !== undefined && <p className="count num">{plural(total, noun[type])}</p>}
      <div ref={list} {...(type === 'Tracks' ? { role: 'list', className: 'tracks' } : { className: 'cards wrap' })}>
        {type === 'Tracks' && (rows as Row<Schemas['TrackDto']>[]).map(({ item: t, index }) => (
          <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={<TrackSubtitle track={t} album />} menu={() => trackMenu(t)}
            onPlay={() => playMatches(q, index, inOrder(rows as Row<Track>[]), total ?? 0)} />
        ))}
        {type === 'Albums' && (rows as Row<SimpleAlbum>[]).map(({ item }) => <AlbumCard key={item.id} album={item} />)}
        {type === 'Artists' && (rows as Row<Schemas['SimpleArtistDto']>[]).map(({ item }) => <ArtistCard key={item.id} artist={item} />)}
      </div>
      {error && <LoadError message={error} retrying={last.isFetching} onRetry={retry} />}
      {sentinel}
    </>
  )
}

type MatchItem = Schemas['TrackDto'] | SimpleAlbum | Schemas['SimpleArtistDto']
type Row<T> = { item: T; index: number }

/** The loaded tracks up to the first gap (a match that showed twice), so each one's place is the server's. */
function inOrder(rows: Row<Track>[]) {
  const gap = rows.findIndex((r, i) => r.index !== i)
  return (gap < 0 ? rows : rows.slice(0, gap)).map((r) => r.item)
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

function ArtistCard({ artist }: { artist: Schemas['SimpleArtistDto'] }) {
  return (
    <Link to={`/artists/${artist.id}`} className="card">
      <div className="person"><I.Person size={56} /></div>
      <b className="ell">{artist.name}</b>
      <i>Artist</i>
    </Link>
  )
}
