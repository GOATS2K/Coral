import { useAtom, useAtomValue } from 'jotai'
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { keepPreviousData, useInfiniteQuery } from '@tanstack/react-query'
import { useLocation, useParams } from 'react-router'
import { api, art, get, type Playlist, type Schemas, type SimpleAlbum, type Track } from '../api/client'
import { remember } from '../lib/albums'
import { plural, totalLength } from '../lib/format'
import { offlineAtom } from '../state/net'
import { useCoverStyle, useServer } from '../lib/hooks'
import { keys, loadExcluded } from '../api/queries'
import { playFromServer, queueBefore, queueMax } from '../lib/playFromServer'
import { useMore, useWindowed } from '../lib/windowed'
import { byRelease } from '../lib/releaseOrder'
import * as engine from '../player/engine'
import {
  albumsAtom, albumsSortAtom, albumsViewAtom, artistsSortAtom, contextAtom, currentAtom, pausedAtom, tracksSortAtom,
} from '../state/atoms'
import { addTracksToPlaylist, goneMenu, playlistMenu, trackMenu } from '../lib/menus'
import { openMenuAt, type MenuSpec } from '../state/menu'
import { go } from '../lib/nav'
import { placeOf, useKeepPlace } from '../lib/keepPlace'
import { AlbumCard, PlaylistCard } from '../ui/Cards'
import { Mosaic } from '../ui/Cover'
import { HeroButtons } from '../ui/Hero'
import * as I from '../ui/icons'
import { AlbumRow, ArtistCell, PlayShuffle, SortMenu, ViewSwitch } from '../ui/Library'
import { Page } from '../ui/Shell'
import { MixPills, MixSeed } from '../ui/MixFilter'
import { isFiltered, MixColumns, mixFilterAtom } from '../state/mixFilter'
import { clearPick, PickList } from '../lib/picking'
import { entriesOf, rowsOf } from '../lib/playlistOrder'
import { movingEntryAtom } from '../state/trackDrag'
import { GoneRow, type GoneTrack } from '../ui/GoneRow'
import { DropLine, usePlaylistDrop } from '../ui/TrackDrag'
import { TrackRow, TrackSubtitle } from '../ui/TrackRow'
import { EmptyLine, LoadError, PageState, RowsSkeleton } from '../ui/States'

const byName = new Intl.Collator(undefined, { sensitivity: 'base', numeric: true }).compare

/** Rows with 40px art, title, artist and duration (Playlist, Favourites, Tracks). */
function TrackList({ tracks, context, all, menuFor, onPlay, positions = [], gone = [], goneMenu: menuForGone, entryIds }: {
  tracks: Track[]; context: { kind: 'playlist' | 'favourites' | 'tracks'; id: string }; all?: Track[]; menuFor?: (t: Track, i: number) => MenuSpec
  onPlay?: (i: number) => void
  /** Each track's place in the stored list, which can have gaps. The greyed rows go between them, with their menu. */
  positions?: number[]; gone?: GoneTrack[]; goneMenu?: (t: GoneTrack) => MenuSpec
  /** The playlist's entries: its rows can move. */
  entryIds?: string[]
}) {
  const current = useAtomValue(currentAtom)
  const playing = useAtomValue(contextAtom)
  const queue = all ?? tracks
  const moving = useAtomValue(movingEntryAtom)
  const here = playing?.kind === context.kind && playing.id === context.id
  const rows = tracks.map((t, i) => (
    <TrackRow key={entryIds?.[i] ?? `${t.id}-${i}`} track={t} playing={current?.track.id === t.id && (here || !playing)} subtitle={<TrackSubtitle track={t} />}
      reorders={!!entryIds} className={moving && moving === entryIds?.[i] ? 'moving' : ''}
      onPlay={() => onPlay ? onPlay(i) : engine.playTracks(queue, i, context)} menu={() => menuFor ? menuFor(t, i) : trackMenu(t)} />
  ))
  // Lowest position first: after the tracks before it and the greyed rows already in.
  if (menuForGone) gone.forEach((g, i) => rows.splice(positions.filter((p) => p < g.position).length + i, 0, <GoneRow key={g.id} track={g} menu={() => menuForGone(g)} />))
  return (
    <PickList.Provider value={tracks}>
    <div role="list" className={`tracks${context.kind === 'playlist' ? ' own-rows' : ''}`}>
      {rows}
      {context.kind === 'playlist' && <DropLine count={rows.length} />}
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
  const style = useCoverStyle(art(p?.artworks.find((a) => a.medium), 'medium'))
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)
  const drop = usePlaylistDrop({ id, name: p?.name ?? '' }, p && rowsOf(p).map((r) => r.id))
  if (!p) return <Page title="Playlist" wash="plain"><PageState load={playlist} title="Playlist" label="Loading playlist" /></Page>
  const entries = entriesOf(p)
  const tracks = entries.map((x) => x.track)
  const { gone } = p
  const seconds = gone.reduce((n, t) => n + t.durationInSeconds, p.durationInSeconds)
  const here = context?.kind === 'playlist' && context.id === p.id
  if (!tracks.length && !gone.length) return <EmptyPlaylist p={p} />
  return (
    <Page title={p.name} narrowTitle="" wash="cover" washHeight={640} coverUrl={art(p.artworks.find((a) => a.medium), 'medium')} style={style} drop={drop}>
      <div className="hero top">
        {tracks.length ? <div className="art mosaic-art"><Mosaic artworks={p.artworks} /></div> : <div className="art note-art" aria-hidden="true"><I.Note size={72} /></div>}
        <div className="meta">
          <h1>{p.name}</h1>
          <span className="details num">{['Playlist', plural(tracks.length + gone.length, 'track'), seconds ? totalLength(seconds) : null].filter(Boolean).join(' · ')}</span>
          <HeroButtons menu={() => playlistMenu(p)} disabled={!tracks.length} playing={here && !paused}
            onPlay={() => here ? engine.toggle() : engine.playTracks(tracks, 0, { kind: 'playlist', id: p.id }, false)}
            onShuffle={() => engine.playTracks(tracks, 0, { kind: 'playlist', id: p.id }, true)} />
        </div>
      </div>
      <TrackList tracks={tracks} context={{ kind: 'playlist', id: p.id }} positions={entries.map((x) => x.position)} entryIds={entries.map((x) => x.id)} gone={gone} goneMenu={(t) => goneMenu(t, p.id)}
        menuFor={(t, i) => trackMenu(t, { playlist: { id: p.id, entryId: entries[i].id } })} />
      {tracks.length > 0 && <PlaylistMoreLikeThis playlist={p} trackCount={tracks.length} />}
    </Page>
  )
}

const recsFirst = 10
const recsMore = 50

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
  const recs = useServer(keys.playlistRecs(playlistId), () => get(api.GET('/api/playlists/{playlistId}/recommendations', { params: { path: { playlistId }, query: { limit: 1000 } } })))
  const [added, setAdded] = useState(new Set<string>())
  const [n, setN] = useState(recsFirst)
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
  const list = recs.data.filter((t) => !hidden.has(t.id))
  const refresh = () => { setAdded(new Set()); setN(recsFirst); recs.reload() }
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
      {list.length > n && <button className="link showmore" onClick={() => setN(n + recsMore)}>Show more</button>}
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
  const drop = usePlaylistDrop(p)
  return (
    <Page title={p.name} narrowTitle="" wash="plain" washHeight={640} style={style} drop={drop}>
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
  const tracks = useServer(keys.favourite('tracks'), () => get(api.GET('/api/favorites/tracks')))
  const albums = useServer(keys.favourite('albums'), async () => remember(await get(api.GET('/api/favorites/albums'))))
  const artists = useServer(keys.favourite('artists'), () => get(api.GET('/api/favorites/artists')))
  const entries = useMemo(() => [...(tracks.data?.tracks ?? [])].sort((a, b) => a.position - b.position), [tracks.data])
  const list = useMemo(() => entries.map((x) => x.track), [entries])
  const gone = tracks.data?.gone ?? []
  // A tab is empty once its list has loaded with nothing in it: the chips stay, Play and Shuffle go.
  const shown = { Tracks: tracks.data && list.length + gone.length, Albums: albums.data?.length, Artists: artists.data?.length }[tab]
  const empty = shown === 0
  return (
    <Page title="Favourites">
      <h1 className="page-title">Favourites</h1>
      <div className="tab-row">
        <div className="chips" role="group" aria-label="Show">
          {(['Tracks', 'Albums', 'Artists'] as const).map((t) => <button key={t} className="chip" aria-pressed={tab === t} onClick={() => setTab(t)}>{t}</button>)}
        </div>
        {!empty && <PlayShuffle tracks={list} context={{ kind: 'favourites', id: 'favourites' }} off={!list.length && gone.length > 0} />}
      </div>
      {empty && <EmptyLine>{favEmpty[tab]}</EmptyLine>}
      {tab === 'Tracks' && <TrackList tracks={list} context={{ kind: 'favourites', id: 'favourites' }} positions={entries.map((x) => x.position)} gone={gone} goneMenu={(t) => goneMenu(t)} />}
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

const trackSorts = [{ value: 'title', label: 'Title' }, { value: 'artist', label: 'Artist' }, { value: 'album', label: 'Album' }, { value: 'modified', label: 'Recently modified' }, { value: 'bpm', label: 'BPM' }, { value: 'key', label: 'Key' }]

const serverSort = { title: 'Title', artist: 'Artist', album: 'Album', modified: 'Modified', bpm: 'Bpm', key: 'Key', alike: 'Alike' } as const satisfies Record<string, Schemas['TrackSort']>
const tracksContext = { kind: 'tracks', id: 'tracks' } as const
/** The server sorts and finds, 200 rows at a time: a big library opens as fast as a small one. */
export function Tracks() {
  const [ownSort, setOwnSort] = useAtom(tracksSortAtom)
  const filter = useAtomValue(mixFilterAtom)
  const filtered = isFiltered(filter)
  // With a tune the ones that sound most like it come first, until another sort is picked. It goes back with the next tune.
  const [picked, setPicked] = useState<{ seed: string; sort: string } | null>(null)
  const seed = filter.seed
  const sort = seed ? (picked?.seed === seed.id ? picked.sort : 'alike') : ownSort
  const setSort = (v: string) => seed ? setPicked({ seed: seed.id, sort: v }) : setOwnSort(v)
  const mix = { keys: filter.keys, bpmFrom: filter.from ?? undefined, bpmTo: filter.to ?? undefined, seed: seed?.id }
  const [find, setFind] = useState('')
  const [query, setQuery] = useState('')
  useEffect(() => {
    const t = setTimeout(() => setQuery(find.trim()), 250)
    return () => clearTimeout(t)
  }, [find])
  const by = serverSort[sort as keyof typeof serverSort] ?? 'Title'
  const mixKey = JSON.stringify(mix)
  // Another sort, Find or filter puts other tracks at the picked rows
  useEffect(() => clearPick(), [by, query, mixKey])
  const pages = useInfiniteQuery({
    queryKey: [...keys.tracks, by, query, mixKey],
    queryFn: ({ pageParam }) => get(api.GET('/api/tracks/page', { params: { query: { ...mix, sort: by, find: query || undefined, offset: pageParam, limit: 200 } } })),
    initialPageParam: 0,
    getNextPageParam: (last, all) => {
      const loaded = all.reduce((n, p) => n + p.tracks.length, 0)
      return last.tracks.length && loaded < last.total ? loaded : undefined
    },
    placeholderData: keepPreviousData,
  })
  const tracks = useMemo(() => pages.data?.pages.flatMap((p) => p.tracks) ?? [], [pages.data])
  const total = pages.data?.pages[0]?.total ?? 0
  // The count line is the library's, as before: kept from the last load with no Find text or filter. With a filter it counts the matches.
  const [libraryTotal, setLibraryTotal] = useState<number | null>(null)
  if (pages.data && !query && !filtered && !pages.isPlaceholderData && libraryTotal !== total) setLibraryTotal(total)
  const { fetchNextPage, hasNextPage, isFetchingNextPage } = pages
  const more = useCallback(() => void fetchNextPage(), [fetchNextPage])
  const sentinel = useMore(hasNextPage && !isFetchingNextPage, more, `${by}|${query}|${mixKey}|${tracks.length}`)
  const error = pages.error ? (pages.error instanceof Error ? pages.error.message : 'Something went wrong.') : undefined
  // The clicked row and the next 500 of the list in its sort and Find, and up to 100 rows before it for Previous.
  // While a new sort or Find loads, the rows shown are the old list's, so a click waits for the new one.
  const play = (i: number, shuffle?: boolean) => {
    if (pages.isPlaceholderData) return
    const from = Math.max(0, i - queueBefore)
    void playFromServer(async () => (await get(api.GET('/api/tracks/page', {
      params: { query: { ...mix, sort: by, find: query || undefined, offset: from, limit: i - from + queueMax } },
    }))).tracks, i - from, tracksContext, shuffle, 'Can’t play. Try again.')
  }
  // Random tracks: the library without long and hidden tracks, or exactly what Find and the filter show.
  const shuffle = () => void playFromServer(
    () => get(api.GET('/api/tracks/shuffle', { params: { query: { ...mix, find: query || undefined, limit: queueMax } } })), 0, tracksContext, false,
    'Can’t shuffle. Try again.')
  return (
    <Page title="Tracks">
      <h1 className="page-title" style={{ marginBottom: 4 }}>Tracks</h1>
      {(filtered ? pages.data : libraryTotal !== null) && <p className="count num">{plural(filtered ? total : libraryTotal!, 'track')}</p>}
      <MixSeed />
      <div className="tracks-bar">
        <div className="tab-row">
          <label className="search-field find">
            <I.Search />
            <input type="search" placeholder="Find in tracks" aria-label="Find in tracks" value={find} onChange={(e) => setFind(e.target.value)} />
          </label>
          <div className="mix-tools">
            <MixPills />
            <SortMenu options={seed ? [{ value: 'alike', label: 'Most alike' }, ...trackSorts] : trackSorts} value={sort} onChange={setSort} named />
          </div>
          <PlayShuffle tracks={tracks} context={tracksContext} onPlay={() => play(0, false)}
            onShuffle={shuffle} />
        </div>
      </div>
      {error && !pages.data && <LoadError message={error} retrying={pages.isFetching} onRetry={() => void pages.refetch()} />}
      <RowsSkeleton active={!pages.data && !error} label="Loading tracks" />
      <MixColumns.Provider value={filtered || sort === 'bpm' || sort === 'key'}>
        <TrackList tracks={tracks} context={tracksContext} onPlay={(i) => play(i)} />
      </MixColumns.Provider>
      {filtered && pages.data && !tracks.length && <EmptyLine>No tracks match.</EmptyLine>}
      {sentinel}
    </Page>
  )
}

// MARK: Artists

const artistSorts = [{ value: 'name', label: 'Name' }, { value: 'albums', label: 'Most releases' }]

export function Artists() {
  const [sort, setSort] = useAtom(artistsSortAtom)
  const list = useServer(keys.artists, async () => (await get(api.GET('/api/artists', { params: { query: { limit: 100_000, sort: 'Name' } } }))).data)
  // Sorted here: the server puts capitals before small letters. 'albums' is the stored value of Most releases.
  const artists = useMemo(() => [...(list.data ?? [])].sort((a, b) => (sort === 'albums' ? b.releaseCount - a.releaseCount : 0) || byName(a.name, b.name)), [list.data, sort])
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

const albumSorts = [
  { value: 'added', label: 'Recently added' }, { value: 'modified', label: 'Recently modified' }, { value: 'title', label: 'Title' }, { value: 'artist', label: 'Artist' }, { value: 'year', label: 'Year' },
]

/** An album found on another page before the full list has it goes by its added date until then. To the second: the server leaves out the fraction of a whole second, and as text "46Z" comes after "46.5Z". */
const modified = (a: SimpleAlbum) => (a.modifiedAt ?? a.createdAt).slice(0, 19)

function sortAlbums(list: SimpleAlbum[], sort: string) {
  return [...list].sort((a, b) =>
    sort === 'title' ? byName(a.name, b.name)
      : sort === 'artist' ? byName(a.artists[0]?.name ?? '', b.artists[0]?.name ?? '') || byName(a.name, b.name)
        : sort === 'year' ? byRelease()(a, b)
          : sort === 'modified' ? (modified(a) === modified(b) ? byName(a.name, b.name) : modified(a) < modified(b) ? 1 : -1)
            : b.createdAt.localeCompare(a.createdAt))
}

type AlbumsPlace = { key: string; n: number }

export function Albums() {
  // Its own name: two pages can share a history key, and the artist page would read this page's place as its own.
  const entry = `albums ${useLocation().key}`
  const all = useAtomValue(albumsAtom)
  const [sort, setSort] = useAtom(albumsSortAtom)
  const [view, setView] = useAtom(albumsViewAtom)
  const listKey = `${sort}|${view}`
  const [back] = useState(() => { const p = placeOf<AlbumsPlace>(entry); return p?.state.key === listKey ? p : undefined })
  const albums = useMemo(() => sortAlbums([...all.values()], sort), [all, sort])
  const { shown, n, sentinel } = useWindowed(albums, listKey, back?.state.n)
  useKeepPlace<AlbumsPlace>(entry, { key: listKey, n })
  return (
    <Page title="Albums" restoreScroll={back?.scroll} actions={<><SortMenu options={albumSorts} value={sort} onChange={setSort} /><ViewSwitch value={view} onChange={setView} /></>}>
      <h1 className="page-title">Albums</h1>
      {view === 'grid'
        ? <div className="cards wrap tall">{shown.map((a) => <AlbumCard key={a.id} album={a} />)}</div>
        : <div className="album-rows">{shown.map((a) => <AlbumRow key={a.id} album={a} />)}</div>}
      {sentinel}
    </Page>
  )
}
