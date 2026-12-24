import { getDefaultStore, useAtom, useAtomValue } from 'jotai'
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { keepPreviousData, useInfiniteQuery } from '@tanstack/react-query'
import { useLocation, useNavigate, useParams } from 'react-router'
import { api, art, get, type Playlist, type Schemas, type SimpleAlbum, type Track } from '../api/client'
import { remember } from '../lib/albums'
import { plural, totalLength } from '../lib/format'
import { offlineAtom } from '../state/net'
import { useCoverStyle, useServer } from '../lib/hooks'
import { keys, loadArtist, loadExcluded } from '../api/queries'
import { useMore, useWindowed } from '../lib/windowed'
import { newestFirst } from '../lib/tracks'
import { byRelease } from '../lib/releaseOrder'
import * as engine from '../player/engine'
import {
  albumsAtom, albumsSortAtom, albumsViewAtom, artistsSortAtom, contextAtom, currentAtom, discographySortAtom, discographyViewAtom,
  pausedAtom, queueAtom, tracksSortAtom,
} from '../state/atoms'
import { addTracksToPlaylist, playlistMenu, trackMenu } from '../lib/menus'
import { openMenuAt, type MenuSpec } from '../state/menu'
import { showToast } from '../state/toast'
import { go } from '../lib/nav'
import { AlbumCard, PlaylistCard } from '../ui/Cards'
import { Mosaic } from '../ui/Cover'
import { HeroButtons } from '../ui/Hero'
import * as I from '../ui/icons'
import { AlbumRow, ArtistCell, PlayShuffle, SortMenu, ViewSwitch } from '../ui/Library'
import { Page } from '../ui/Shell'
import { clearPick, PickList } from '../lib/picking'
import { TrackRow, TrackSubtitle } from '../ui/TrackRow'
import { EmptyLine, LoadError, PageState, RowsSkeleton } from '../ui/States'

const byName = (a: string, b: string) => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true })

/** Rows with 40px art, title, artist and duration (Playlist, Favourites, Tracks). */
function TrackList({ tracks, context, all, menuFor, onPlay }: {
  tracks: Track[]; context: { kind: 'playlist' | 'favourites' | 'tracks'; id: string }; all?: Track[]; menuFor?: (t: Track, i: number) => MenuSpec
  onPlay?: (i: number) => void
}) {
  const current = useAtomValue(currentAtom)
  const playing = useAtomValue(contextAtom)
  const queue = all ?? tracks
  const here = playing?.kind === context.kind && playing.id === context.id
  return (
    <PickList.Provider value={tracks}>
    <div role="list" className="tracks">
      {tracks.map((t, i) => (
        <TrackRow key={`${t.id}-${i}`} track={t} playing={current?.track.id === t.id && (here || !playing)} subtitle={<TrackSubtitle track={t} />}
          onPlay={() => onPlay ? onPlay(i) : engine.playTracks(queue, i, context)} menu={() => menuFor ? menuFor(t, i) : trackMenu(t)} />
      ))}
    </div>
    </PickList.Provider>
  )
}

// MARK: Playlist

export function Playlist() {
  const { id = '' } = useParams()
  // A change made here (add, Undo, remove, rename) refreshes this query. The old playlist stays until the answer comes, so the page keeps its scroll.
  const playlist = useServer(keys.playlist(id), () => get(api.GET('/api/playlists/{playlistId}', { params: { path: { playlistId: id } } })))
  const p = playlist.data?.id === id ? playlist.data : undefined
  const style = useCoverStyle(art(p?.artworks.find((a) => a.small), 'small'))
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)
  if (!p) return <Page title="Playlist" wash="plain"><PageState load={playlist} title="Playlist" label="Loading playlist" /></Page>
  const entries = [...p.tracks].sort((a, b) => a.position - b.position)
  const tracks = entries.map((x) => x.track)
  const here = context?.kind === 'playlist' && context.id === p.id
  if (!tracks.length) return <EmptyPlaylist p={p} />
  return (
    <Page title={p.name} narrowTitle="" wash="cover" washHeight={640} coverUrl={art(p.artworks.find((a) => a.small), 'small')} style={style}>
      <div className="hero top">
        <div className="art mosaic-art"><Mosaic artworks={p.artworks} /></div>
        <div className="meta">
          <h1>{p.name}</h1>
          <span className="details num">{['Playlist', plural(p.trackCount, 'track'), p.durationInSeconds ? totalLength(p.durationInSeconds) : null].filter(Boolean).join(' · ')}</span>
          <HeroButtons menu={() => playlistMenu(p)} playing={here && !paused}
            onPlay={() => here ? engine.toggle() : engine.playTracks(tracks, 0, { kind: 'playlist', id: p.id }, false)}
            onShuffle={() => engine.playTracks(tracks, 0, { kind: 'playlist', id: p.id }, true)} />
        </div>
      </div>
      <TrackList tracks={tracks} context={{ kind: 'playlist', id: p.id }}
        menuFor={(t, i) => trackMenu(t, { playlist: { id: p.id, entryId: entries[i].id } })} />
      <PlaylistMoreLikeThis playlist={p} trackCount={tracks.length} />
    </Page>
  )
}

const recsStep = 10
const recsMax = 50

/** The element that scrolls the page: the content pane, or the document. */
function scroller(el: Element): Element {
  for (let p = el.parentElement; p; p = p.parentElement) {
    const y = getComputedStyle(p).overflowY
    if ((y === 'auto' || y === 'scroll') && p.scrollHeight > p.clientHeight) return p
  }
  return document.scrollingElement ?? document.documentElement
}

/**
 * More like this under a playlist's tracks. It loads on its own, once per playlist, so a slow or failed answer never
 * holds the playlist back; until it answers the section is hidden. A click plays the suggestion as a new queue.
 * + adds it through Add to playlist's path (the page reloads, the toast has Undo) and it stays ✓ until refresh.
 * When the playlist grows or shrinks above, the clicked + circle stays where it was on screen.
 */
function PlaylistMoreLikeThis({ playlist, trackCount }: { playlist: Playlist; trackCount: number }) {
  const offline = useAtomValue(offlineAtom)
  const excluded = useServer(keys.excluded, loadExcluded).data
  const hidden = useMemo(() => new Set(excluded?.map((e) => e.track.id)), [excluded])
  const current = useAtomValue(currentAtom)
  const playlistId = playlist.id
  const recs = useServer(keys.playlistRecs(playlistId), () => get(api.GET('/api/playlists/{playlistId}/recommendations', { params: { path: { playlistId } } })))
  const [added, setAdded] = useState(new Set<string>())
  const [n, setN] = useState(recsStep)
  // The clicked button and where it was, kept until the track list above changes length.
  const anchor = useRef<{ el: Element; top: number; count: number } | null>(null)
  const count = useRef(trackCount)
  useLayoutEffect(() => {
    count.current = trackCount
    const a = anchor.current
    if (!a || a.count === trackCount) return
    anchor.current = null
    if (!a.el.isConnected) return
    const moved = a.el.getBoundingClientRect().top - a.top
    if (moved) scroller(a.el).scrollTop += moved
  }, [trackCount])
  if (offline || !recs.data) return null
  const list = recs.data.filter((t) => !hidden.has(t.id)).slice(0, recsMax)
  const refresh = () => { setAdded(new Set()); setN(recsStep); recs.reload() }
  const keep = (el: Element) => { anchor.current = { el, top: el.getBoundingClientRect().top, count: count.current } }
  const mark = (id: string, on: boolean) => setAdded((s) => {
    const next = new Set(s)
    if (on) next.add(id)
    else next.delete(id)
    return next
  })
  const add = async (t: Track, el: HTMLElement) => {
    if (added.has(t.id)) return
    mark(t.id, true)
    keep(el)
    const ok = await addTracksToPlaylist(playlistId, playlist.name, [t], () => {
      if (el.isConnected) keep(el)
      mark(t.id, false)
    })
    if (!ok) { anchor.current = null; mark(t.id, false) }
  }
  return (
    <section className="recs" aria-labelledby="recs-title">
      <div className="h2">
        <h2 id="recs-title">More like this</h2>
        <button className="ib glass" aria-label="New recommendations" title="New recommendations" onClick={refresh}><I.Refresh size={18} /></button>
      </div>
      {!list.length && <EmptyLine>Coral hasn’t analysed these tracks yet.</EmptyLine>}
      <PickList.Provider value={list.slice(0, n)}>
      <div role="list" className="tracks">
        {list.slice(0, n).map((t) => {
          const done = added.has(t.id)
          const label = done ? `${t.title} added` : `Add ${t.title} to this playlist`
          return (
            <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={<TrackSubtitle track={t} />} clickToPlay
              onPlay={() => engine.playTracks([t], 0, null, undefined, playlistId)} menu={() => trackMenu(t)}
              trail={(
                <button className={`ib glass rec-add${done ? ' added' : ''}`} aria-label={label} title={label}
                  onClick={(e) => void add(t, e.currentTarget)}>
                  {done ? <I.Check size={16} /> : <I.Plus size={16} />}
                </button>
              )} />
          )
        })}
      </div>
      </PickList.Provider>
      {list.length > n && n < recsMax && <button className="pill text showmore" onClick={() => setN(n + recsStep)}>Show more</button>}
    </section>
  )
}

/** "+ Add music": the sidebar Search field, where every result's ··· has Add to playlist; the Search page where there's no sidebar. */
function addMusic() {
  const field = document.querySelector<HTMLInputElement>('.sidebar .search-field input')
  if (field && field.offsetParent) field.focus()
  else go('/search')
}

/** An empty playlist: the note tile on the coral wash, + Add music, and the ··· circle. */
function EmptyPlaylist({ p }: { p: Playlist }) {
  const style = useCoverStyle(undefined)
  return (
    <Page title={p.name} narrowTitle="" wash="plain" washHeight={640} style={style}>
      <div className="hero top">
        <div className="art note-art" aria-hidden="true"><I.Note size={72} /></div>
        <div className="meta">
          <h1>{p.name}</h1>
          <span className="details num">Playlist · 0 tracks</span>
          <div className="buttons">
            <button className="pill accent" onClick={addMusic}><I.Plus />Add music</button>
            <button className="ib lg glass" aria-label="More options" aria-haspopup="menu" onClick={(e) => openMenuAt(playlistMenu(p), e.currentTarget, null, e.detail === 0)}><I.More /></button>
          </div>
        </div>
      </div>
      <p className="empty-line playlist-empty">Or use Add to playlist in any track’s ··· menu.</p>
    </Page>
  )
}

// MARK: Favourites

type FavTab = 'Tracks' | 'Albums' | 'Artists'

const favEmpty: Record<FavTab, string> = {
  Tracks: 'No favourite tracks yet. Click ♡ in the player, on Now playing or in any track’s ··· menu.',
  Albums: 'No favourite albums yet. Click ♡ on any album.',
  Artists: 'No favourite artists yet. Click ♡ on any artist.',
}

export function Favourites() {
  const [tab, setTab] = useState<FavTab>('Tracks')
  const tracks = useServer(keys.favourite('tracks'), async () => (await get(api.GET('/api/favorites/tracks'))).tracks.sort((a, b) => a.position - b.position).map((x) => x.track))
  const albums = useServer(keys.favourite('albums'), async () => remember(await get(api.GET('/api/favorites/albums'))))
  const artists = useServer(keys.favourite('artists'), () => get(api.GET('/api/favorites/artists')))
  const list = tracks.data ?? []
  // A tab is empty once its list has loaded with nothing in it: the chips stay, Play and Shuffle go.
  const shown = { Tracks: tracks.data, Albums: albums.data, Artists: artists.data }[tab]
  const empty = shown?.length === 0
  return (
    <Page title="Favourites">
      <h1 className="page-title">Favourites</h1>
      <div className="tab-row">
        <div className="chips" role="group" aria-label="Show">
          {(['Tracks', 'Albums', 'Artists'] as const).map((t) => <button key={t} className="chip" aria-pressed={tab === t} onClick={() => setTab(t)}>{t}</button>)}
        </div>
        {!empty && <PlayShuffle tracks={list} context={{ kind: 'favourites', id: 'favourites' }} />}
      </div>
      {empty && <EmptyLine>{favEmpty[tab]}</EmptyLine>}
      {tab === 'Tracks' && <TrackList tracks={list} context={{ kind: 'favourites', id: 'favourites' }} />}
      {tab === 'Albums' && <div className="cards wrap">{(albums.data ?? []).map((a) => <AlbumCard key={a.id} album={a} />)}</div>}
      {tab === 'Artists' && (
        <div className="artist-grid">{[...(artists.data ?? [])].sort((a, b) => byName(a.name, b.name)).map((a) => <ArtistCell key={a.id} id={a.id} name={a.name} releases={a.releaseCount} favorited={a.favorited} />)}</div>
      )}
    </Page>
  )
}

// MARK: Recently played

function dayGroup(when: Date, now: Date) {
  const start = new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime()
  const day = 86_400_000
  const t = when.getTime()
  if (t >= start) return 'Today'
  if (t >= start - day) return 'Yesterday'
  const weekStart = start - ((now.getDay() + 6) % 7) * day
  if (t >= weekStart) return 'Earlier this week'
  if (t >= new Date(now.getFullYear(), now.getMonth(), 1).getTime()) return 'Earlier this month'
  // Then one group per month: "November", or "November 2025" when it isn't this year.
  return when.toLocaleDateString('en-GB', when.getFullYear() === now.getFullYear() ? { month: 'long' } : { month: 'long', year: 'numeric' })
}

export function Recent() {
  const recent = useServer(keys.recent, () => get(api.GET('/api/history/recent', { params: { query: { limit: 100 } } })))
  const all = useAtomValue(albumsAtom)
  const items = recent.data
  const groups = useMemo(() => {
    const now = new Date()
    const out = new Map<string, NonNullable<typeof items>>()
    for (const r of items ?? []) {
      const g = dayGroup(new Date(r.lastPlayedAt), now)
      out.set(g, [...(out.get(g) ?? []), r])
    }
    return [...out]
  }, [items])
  return (
    <Page title="Recently played">
      <h1 className="page-title">Recently played</h1>
      {recent.error && <LoadError message={recent.error} retrying={recent.loading} onRetry={recent.reload} />}
      {groups.map(([title, items]) => (
        <section className="section" key={title}>
          <div className="h2"><h2>{title}</h2></div>
          <div className="cards wrap">
            {items.map((r) => r.kind === 'Playlist'
              ? <PlaylistCard key={`p${r.id}`} playlist={{ id: r.id, name: r.name, artworks: r.artworks, trackCount: 0, durationInSeconds: 0, description: '', createdAt: '', updatedAt: '' }} subtitle="Playlist" />
              : <AlbumCard key={`a${r.id}`} album={all.get(r.id) ?? { id: r.id, name: r.name, artists: [], artworks: r.artworks[0] ?? null, type: 'Album', releaseYear: 0, createdAt: '', favorited: false }} subtitleText={r.subtitle} />)}
          </div>
        </section>
      ))}
    </Page>
  )
}

// MARK: Tracks

const trackSorts = [{ value: 'title', label: 'Title' }, { value: 'artist', label: 'Artist' }, { value: 'album', label: 'Album' }]

const serverSort = { title: 'Title', artist: 'Artist', album: 'Album' } as const satisfies Record<string, Schemas['TrackSort']>
const tracksContext = { kind: 'tracks', id: 'tracks' } as const
/** The queue holds at most this many tracks from Tracks on, loaded in one request. */
const queueMax = 500
/** And up to this many before the clicked row, for Previous. */
const queueBefore = 100

let tracksPlays = 0
/**
 * Plays what the server answers from `start` (`shuffle` as playTracks). Another play started while it loads wins: a
 * later Tracks click counts up, and any other play replaces the queue's first entry. Then this answer is dropped.
 */
async function playFromServer(load: () => Promise<Track[]>, start: number, shuffle: boolean | undefined, failed: string) {
  const n = ++tracksPlays
  const store = getDefaultStore()
  const first = () => store.get(queueAtom)[0]?.key
  const before = first()
  const latest = () => n === tracksPlays && first() === before
  try {
    const tracks = await load()
    if (latest()) engine.playTracks(tracks, start, tracksContext, shuffle)
  } catch (e) {
    console.warn('[tracks] play', e)
    if (latest()) showToast({ text: failed })
  }
}

/** The server sorts and finds, 200 rows at a time: a big library opens as fast as a small one. */
export function Tracks() {
  const [sort, setSort] = useAtom(tracksSortAtom)
  const [find, setFind] = useState('')
  const [query, setQuery] = useState('')
  useEffect(() => {
    const t = setTimeout(() => setQuery(find.trim()), 250)
    return () => clearTimeout(t)
  }, [find])
  const by = serverSort[sort as keyof typeof serverSort] ?? 'Title'
  // Another sort or Find puts other tracks at the picked rows
  useEffect(() => clearPick(), [by, query])
  const pages = useInfiniteQuery({
    queryKey: [...keys.tracks, by, query],
    queryFn: ({ pageParam }) => get(api.GET('/api/tracks/page', { params: { query: { sort: by, find: query || undefined, offset: pageParam, limit: 200 } } })),
    initialPageParam: 0,
    getNextPageParam: (last, all) => {
      const loaded = all.reduce((n, p) => n + p.tracks.length, 0)
      return last.tracks.length && loaded < last.total ? loaded : undefined
    },
    placeholderData: keepPreviousData,
  })
  const tracks = useMemo(() => pages.data?.pages.flatMap((p) => p.tracks) ?? [], [pages.data])
  const total = pages.data?.pages[0]?.total ?? 0
  // The count line is the library's, as before: kept from the last load with no Find text.
  const [libraryTotal, setLibraryTotal] = useState<number | null>(null)
  if (pages.data && !query && !pages.isPlaceholderData && libraryTotal !== total) setLibraryTotal(total)
  const { fetchNextPage, hasNextPage, isFetchingNextPage } = pages
  const more = useCallback(() => void fetchNextPage(), [fetchNextPage])
  const sentinel = useMore(hasNextPage && !isFetchingNextPage, more, `${by}|${query}|${tracks.length}`)
  const error = pages.error ? (pages.error instanceof Error ? pages.error.message : 'Something went wrong.') : undefined
  // The clicked row and the next 500 of the list in its sort and Find, and up to 100 rows before it for Previous.
  // While a new sort or Find loads, the rows shown are the old list's, so a click waits for the new one.
  const play = (i: number, shuffle?: boolean) => {
    if (pages.isPlaceholderData) return
    const from = Math.max(0, i - queueBefore)
    void playFromServer(async () => (await get(api.GET('/api/tracks/page', {
      params: { query: { sort: by, find: query || undefined, offset: from, limit: i - from + queueMax } },
    }))).tracks, i - from, shuffle, 'Can’t play. Try again.')
  }
  // Random tracks: the library without long and hidden tracks, or exactly what Find shows.
  const shuffle = () => void playFromServer(
    () => get(api.GET('/api/tracks/shuffle', { params: { query: { find: query || undefined, limit: queueMax } } })), 0, false,
    'Can’t shuffle. Try again.')
  return (
    <Page title="Tracks" actions={<SortMenu options={trackSorts} value={sort} onChange={setSort} />}>
      <h1 className="page-title" style={{ marginBottom: 4 }}>Tracks</h1>
      {libraryTotal !== null && <p className="count num">{plural(libraryTotal, 'track')}</p>}
      <div className="tab-row">
        <label className="search-field find">
          <I.Search />
          <input type="search" placeholder="Find in tracks" aria-label="Find in tracks" value={find} onChange={(e) => setFind(e.target.value)} />
        </label>
        <PlayShuffle tracks={tracks} context={tracksContext} onPlay={() => play(0, false)}
          onShuffle={shuffle} />
      </div>
      {error && !pages.data && <LoadError message={error} retrying={pages.isFetching} onRetry={() => void pages.refetch()} />}
      <RowsSkeleton active={!pages.data && !error} label="Loading tracks" />
      <TrackList tracks={tracks} context={tracksContext} onPlay={(i) => play(i)} />
      {sentinel}
    </Page>
  )
}

// MARK: Artists

const artistSorts = [{ value: 'name', label: 'Name' }, { value: 'albums', label: 'Most releases' }]

export function Artists() {
  const [sort, setSort] = useAtom(artistsSortAtom)
  // The server sorts: Most releases is releaseCount, highest first, ties by name. 'albums' is the stored value.
  const list = useServer(keys.artists(sort), async () => (await get(api.GET('/api/artists', { params: { query: { limit: 100_000, sort: sort === 'albums' ? 'Releases' : 'Name' } } }))).data)
  const artists = list.data ?? []
  const { shown, sentinel } = useWindowed(artists, sort)
  return (
    <Page title="Artists" actions={<SortMenu options={artistSorts} value={sort} onChange={setSort} />}>
      <h1 className="page-title">Artists</h1>
      {list.error && <LoadError message={list.error} retrying={list.loading} onRetry={list.reload} />}
      <div className="artist-grid">{shown.map((a) => <ArtistCell key={a.id} id={a.id} name={a.name} releases={a.releaseCount} favorited={a.favorited} />)}</div>
      {sentinel}
    </Page>
  )
}

// MARK: Albums

const albumSorts = [{ value: 'added', label: 'Recently added' }, { value: 'title', label: 'Title' }, { value: 'artist', label: 'Artist' }, { value: 'year', label: 'Year' }]

function sortAlbums(list: SimpleAlbum[], sort: string) {
  return [...list].sort((a, b) =>
    sort === 'title' ? byName(a.name, b.name)
      : sort === 'artist' ? byName(a.artists[0]?.name ?? '', b.artists[0]?.name ?? '') || byName(a.name, b.name)
        : sort === 'year' ? byRelease()(a, b)
          : b.createdAt.localeCompare(a.createdAt))
}

export function Albums() {
  const all = useAtomValue(albumsAtom)
  const [sort, setSort] = useAtom(albumsSortAtom)
  const [view, setView] = useAtom(albumsViewAtom)
  const albums = useMemo(() => sortAlbums([...all.values()], sort), [all, sort])
  const { shown, sentinel } = useWindowed(albums, `${sort}|${view}`)
  return (
    <Page title="Albums" actions={<><SortMenu options={albumSorts} value={sort} onChange={setSort} /><ViewSwitch value={view} onChange={setView} /></>}>
      <h1 className="page-title">Albums</h1>
      {view === 'grid'
        ? <div className="cards wrap tall">{shown.map((a) => <AlbumCard key={a.id} album={a} />)}</div>
        : <div className="album-rows">{shown.map((a) => <AlbumRow key={a.id} album={a} />)}</div>}
      {sentinel}
    </Page>
  )
}

// MARK: Discography

const discographySorts = [{ value: 'newest', label: 'Newest' }, { value: 'oldest', label: 'Oldest' }, { value: 'title', label: 'Title' }]

export function Discography() {
  const { id = '' } = useParams()
  // The artist page's query: opened from there it shows at once.
  const artist = useServer(keys.artist(id), () => loadArtist(id))
  const [sort, setSort] = useAtom(discographySortAtom)
  const [view, setView] = useAtom(discographyViewAtom)
  const a = artist.data?.id === id ? artist.data : undefined
  const latest = newestFirst(a?.releases ?? []).find((r) => r.artworks)
  const style = useCoverStyle(art(latest?.artworks, 'small'))
  const order = (list: SimpleAlbum[]) => sort === 'title' ? [...list].sort((x, y) => byName(x.name, y.name)) : sort === 'oldest' ? [...list].sort(byRelease(false)) : newestFirst(list)
  const releases = a?.releases ?? []
  // Own releases by type, then other artists' releases, each listed once.
  const seen = new Set(releases.map((r) => r.id))
  const fresh = (list: SimpleAlbum[]) => list.filter((r) => !seen.has(r.id) && seen.add(r.id))
  const eps = ['EP', 'MiniAlbum']
  const sections = [
    { id: 'albums', title: 'Albums', list: releases.filter((r) => !eps.includes(r.type ?? '') && r.type !== 'Single'), sub: 'type' as const },
    { id: 'eps', title: 'EPs', list: releases.filter((r) => eps.includes(r.type ?? '')), sub: 'type' as const },
    { id: 'singles', title: 'Singles', list: releases.filter((r) => r.type === 'Single'), sub: 'type' as const },
    { id: 'featured', title: 'Featured in', list: fresh(a?.featuredIn ?? []), sub: 'artist' as const },
    { id: 'remixer', title: 'Remixer in', list: fresh(a?.remixerIn ?? []), sub: 'artist' as const },
    { id: 'appears', title: 'Appears in', list: fresh(a?.inCompilation ?? []), sub: 'compilation' as const },
  ].filter((s) => s.list.length)
  // The pills filter. All (the default) shows every type under its heading; one type shows only its cards.
  // The choice lives in this history entry, so opening the page starts at All and back/forward restores it.
  const location = useLocation()
  const navigate = useNavigate()
  const wanted = (location.state as { discoFilter?: string } | null)?.discoFilter
  const filter = sections.some((s) => s.id === wanted) ? wanted : 'all'
  const choose = (f: string) => {
    if (f !== filter) void navigate(location, { replace: true, state: { ...(location.state as object | null), discoFilter: f } })
  }
  const cards = (s: (typeof sections)[number]) => view === 'grid'
    ? <div className="cards wrap">{order(s.list).map((r) => <AlbumCard key={r.id} album={r} subtitle={s.sub} />)}</div>
    : <div className="album-rows">{order(s.list).map((r) => <AlbumRow key={r.id} album={r} subtitle={s.sub} />)}</div>
  const one = sections.find((s) => s.id === filter)
  return (
    <Page title="Discography" wash="cover" washHeight={600} coverUrl={art(latest?.artworks, 'small')} style={style}
      actions={<><SortMenu options={discographySorts} value={sort} onChange={setSort} /><ViewSwitch value={view} onChange={setView} /></>}>
      <h1 className="page-title" style={{ marginBottom: 24 }}>Discography</h1>
      {artist.error && <LoadError message={artist.error} retrying={artist.loading} onRetry={artist.reload} />}
      {sections.length > 1 && (
        <div className="chips" role="group" aria-label="Show">
          {[{ id: 'all', title: 'All' }, ...sections].map((s) => (
            <button key={s.id} className="chip" aria-pressed={filter === s.id} onClick={() => choose(s.id)}>{s.title}</button>
          ))}
        </div>
      )}
      {one ? cards(one) : sections.map((s) => (
        <section className="section disco" key={s.id}>
          <div className="h2"><h2>{s.title}</h2></div>
          {cards(s)}
        </section>
      ))}
    </Page>
  )
}
