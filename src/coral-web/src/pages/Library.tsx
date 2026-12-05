import { useAtom, useAtomValue } from 'jotai'
import { useMemo, useState } from 'react'
import { useLocation, useNavigate, useParams } from 'react-router'
import { api, art, get, type Playlist, type SimpleAlbum, type Track } from '../api/client'
import { remember, rememberAlbums, trackArtists } from '../lib/albums'
import { plural, totalLength } from '../lib/format'
import { useCoverStyle, useLoad } from '../lib/hooks'
import { useWindowed } from '../lib/windowed'
import * as engine from '../player/engine'
import {
  albumsAtom, albumsSortAtom, albumsViewAtom, artistsSortAtom, contextAtom, currentAtom, discographySortAtom, discographyViewAtom,
  pausedAtom, tracksSortAtom,
} from '../state/atoms'
import { playlistMenu, trackMenu } from '../lib/menus'
import { openMenuAt, type MenuSpec } from '../state/menu'
import { go } from '../lib/nav'
import { AlbumCard, PlaylistCard } from '../ui/Cards'
import { Mosaic } from '../ui/Cover'
import { HeroButtons } from '../ui/Hero'
import * as I from '../ui/icons'
import { AlbumRow, ArtistCell, type ReleaseCount, PlayShuffle, SortMenu, ViewSwitch } from '../ui/Library'
import { Page } from '../ui/Shell'
import { TrackRow, TrackSubtitle } from '../ui/TrackRow'
import { EmptyLine, LoadError, PageState, RowsSkeleton } from '../ui/States'

const byName = (a: string, b: string) => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true })
const newest = (x: SimpleAlbum, y: SimpleAlbum) => (y.releaseYear || 0) - (x.releaseYear || 0) || y.createdAt.localeCompare(x.createdAt)

/** Rows with 40px art, title, artist and duration (Playlist, Favourites, Tracks). */
function TrackList({ tracks, context, all, menuFor }: {
  tracks: Track[]; context: { kind: 'playlist' | 'favourites' | 'tracks'; id: string }; all?: Track[]; menuFor?: (t: Track, i: number) => MenuSpec
}) {
  const current = useAtomValue(currentAtom)
  const playing = useAtomValue(contextAtom)
  const queue = all ?? tracks
  const here = playing?.kind === context.kind && playing.id === context.id
  return (
    <div role="list" className="tracks">
      {tracks.map((t, i) => (
        <TrackRow key={`${t.id}-${i}`} track={t} playing={current?.track.id === t.id && (here || !playing)} subtitle={<TrackSubtitle track={t} />}
          onPlay={() => engine.playTracks(queue, i, context)} menu={() => menuFor ? menuFor(t, i) : trackMenu(t)} />
      ))}
    </div>
  )
}

// MARK: Playlist

export function Playlist() {
  const { id = '' } = useParams()
  const playlist = useLoad(() => get(api.GET('/api/playlists/{playlistId}', { params: { path: { playlistId: id } } })), [id])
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
        menuFor={(t, i) => trackMenu(t, { playlist: { id: p.id, entryId: entries[i].id, onRemoved: playlist.reload } })} />
    </Page>
  )
}

/** "+ Add music": the sidebar Search field, where every result's ··· has Add to playlist; the Search page where there's no sidebar. */
function addMusic() {
  const field = document.querySelector<HTMLInputElement>('.sidebar .search-field input')
  if (field && field.offsetParent) field.focus()
  else go('/search')
}

/** An empty playlist (rulings after W6, iOS R19): the note tile on the coral wash, + Add music, and the ··· circle. */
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
      <p className="empty-line playlist-empty">You can also add tracks with Add to playlist in any track’s ··· menu.</p>
    </Page>
  )
}

// MARK: Favourites

type FavTab = 'Tracks' | 'Albums' | 'Artists'

const favEmpty: Record<FavTab, string> = {
  Tracks: 'Tracks you favourite show up here. Click ♡ in the player, on Now playing or in any track’s ··· menu.',
  Albums: 'Albums you favourite show up here. Click ♡ on any album.',
  Artists: 'Artists you favourite show up here. Click ♡ on any artist.',
}

export function Favourites() {
  const [tab, setTab] = useState<FavTab>('Tracks')
  const tracks = useLoad(async () => (await get(api.GET('/api/favorites/tracks'))).tracks.sort((a, b) => a.position - b.position).map((x) => x.track), [])
  const albums = useLoad(async () => remember(await get(api.GET('/api/favorites/albums'))), [])
  const artists = useLoad(() => get(api.GET('/api/favorites/artists')), [])
  const all = useAtomValue(albumsAtom)
  const counts = useAlbumCounts(all)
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
        <div className="artist-grid">{[...(artists.data ?? [])].sort((a, b) => byName(a.name, b.name)).map((a) => <ArtistCell key={a.id} id={a.id} name={a.name} releases={counts.get(a.id)} favorited={a.favorited} />)}</div>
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
  // Then one group per month: "November", or "November 2025" when it isn't this year (W3 rulings).
  return when.toLocaleDateString('en-GB', when.getFullYear() === now.getFullYear() ? { month: 'long' } : { month: 'long', year: 'numeric' })
}

export function Recent() {
  const recent = useLoad(() => get(api.GET('/api/history/recent', { params: { query: { limit: 100 } } })), [])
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

export function Tracks() {
  const all = useLoad(() => get(api.GET('/api/tracks')), [])
  const [sort, setSort] = useAtom(tracksSortAtom)
  const [find, setFind] = useState('')
  const tracks = useMemo(() => {
    const q = find.trim().toLowerCase()
    const list = (all.data ?? []).filter((t) => !q || t.title.toLowerCase().includes(q) || t.album.name.toLowerCase().includes(q) || t.artists.some((a) => a.name.toLowerCase().includes(q)))
    const key = (t: Track) => sort === 'artist' ? trackArtists(t) : sort === 'album' ? t.album.name : t.title
    return list.sort((a, b) => byName(key(a), key(b)) || byName(a.title, b.title))
  }, [all.data, find, sort])
  const { shown, sentinel } = useWindowed(tracks, `${find}|${sort}`)
  return (
    <Page title="Tracks" actions={<SortMenu options={trackSorts} value={sort} onChange={setSort} />}>
      <h1 className="page-title" style={{ marginBottom: 4 }}>Tracks</h1>
      {all.data && <p className="count num">{plural(all.data.length, 'track')}</p>}
      <div className="tab-row">
        <label className="search-field find">
          <I.Search />
          <input type="search" placeholder="Find in tracks" aria-label="Find in tracks" value={find} onChange={(e) => setFind(e.target.value)} />
        </label>
        <PlayShuffle tracks={tracks} context={{ kind: 'tracks', id: 'tracks' }} />
      </div>
      {all.error && <LoadError message={all.error} retrying={all.loading} onRetry={all.reload} />}
      <RowsSkeleton active={!all.data && !all.error} label="Loading tracks" />
      <TrackList tracks={shown} all={tracks} context={{ kind: 'tracks', id: 'tracks' }} />
      {sentinel}
    </Page>
  )
}

// MARK: Artists

/** Album counts per artist, from the full album list. */
/** Per artist, from the album list's Main artists (iOS LibraryArtist.countText, README c4638c3/08cd14a): own releases are non-compilations. */
function useAlbumCounts(albums: Map<string, SimpleAlbum>) {
  return useMemo(() => {
    const m = new Map<string, ReleaseCount>()
    for (const a of albums.values()) {
      for (const ar of a.artists) {
        const c = m.get(ar.id) ?? { own: 0, all: 0 }
        m.set(ar.id, { own: c.own + (a.type === 'Compilation' ? 0 : 1), all: c.all + 1 })
      }
    }
    return m
  }, [albums])
}

const artistSorts = [{ value: 'name', label: 'Name' }, { value: 'albums', label: 'Most releases' }]

export function Artists() {
  const list = useLoad(async () => (await get(api.GET('/api/artists', { params: { query: { limit: 100_000 } } }))).data, [])
  const counts = useAlbumCounts(useAtomValue(albumsAtom))
  const [sort, setSort] = useAtom(artistsSortAtom)
  const artists = useMemo(() => [...(list.data ?? [])].sort((a, b) =>
    sort === 'albums' ? (counts.get(b.id)?.own ?? 0) - (counts.get(a.id)?.own ?? 0) || byName(a.name, b.name) : byName(a.name, b.name)), [list.data, counts, sort])
  const { shown, sentinel } = useWindowed(artists, sort)
  return (
    <Page title="Artists" actions={<SortMenu options={artistSorts} value={sort} onChange={setSort} />}>
      <h1 className="page-title">Artists</h1>
      {list.error && <LoadError message={list.error} retrying={list.loading} onRetry={list.reload} />}
      <div className="artist-grid">{shown.map((a) => <ArtistCell key={a.id} id={a.id} name={a.name} releases={counts.get(a.id)} favorited={a.favorited} />)}</div>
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
        : sort === 'year' ? (b.releaseYear || 0) - (a.releaseYear || 0) || byName(a.name, b.name)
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
  const artist = useLoad(async () => {
    const a = await get(api.GET('/api/artists/{artistId}', { params: { path: { artistId: id } } }))
    rememberAlbums([...a.releases, ...a.featuredIn, ...a.remixerIn, ...a.inCompilation])
    return a
  }, [id])
  const [sort, setSort] = useAtom(discographySortAtom)
  const [view, setView] = useAtom(discographyViewAtom)
  const a = artist.data?.id === id ? artist.data : undefined
  const latest = [...(a?.releases ?? [])].sort(newest).find((r) => r.artworks)
  const style = useCoverStyle(art(latest?.artworks, 'small'))
  const order = (list: SimpleAlbum[]) => sort === 'title' ? [...list].sort((x, y) => byName(x.name, y.name)) : sort === 'oldest' ? [...list].sort(newest).reverse() : [...list].sort(newest)
  const releases = a?.releases ?? []
  // Round W14 (README 91fca83, iOS R87): own releases by type, then other artists' releases, each listed once.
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
  // Round W14: the pills filter. All (the default) shows every type under its heading; one type shows only its cards.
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
