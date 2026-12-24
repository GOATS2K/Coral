import { useAtomValue } from 'jotai'
import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { api, get, type Schemas } from '../api/client'
import { rememberAlbums } from '../lib/albums'
import { artistLine } from '../lib/format'
import { keys } from '../api/queries'
import { useServer } from '../lib/hooks'
import { trackMenu } from '../lib/menus'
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

export function Search() {
  const [params, setParams] = useSearchParams()
  const q = useDebounced((params.get('q') ?? '').trim(), 200)
  const filter = (params.get('type') as Filter | null) ?? 'All'
  const result = useServer(keys.search(q, filter), async () => {
    const r = await get(api.GET('/api/search', { params: { query: { query: q, type: filter, limit: filter === 'All' ? 24 : 100 } } }))
    rememberAlbums([...r.data.albums, ...r.data.tracks.map((t) => t.album)])
    return r
  }, { enabled: !!q })
  const current = useAtomValue(currentAtom)
  const r = result.data?.data
  const setFilter = (f: Filter) => {
    const next = new URLSearchParams(params)
    if (f === 'All') next.delete('type'); else next.set('type', f)
    setParams(next, { replace: true })
  }
  const tracks = r?.tracks ?? []
  // Nothing at all for the term: no chips, just the centred message. A filter with nothing keeps its chips.
  const none = !!r && !r.topResult && !r.tracks.length && !r.albums.length && !r.artists.length
  const shownQuery = params.get('q')?.trim() ?? ''

  return (
    <Page title="Search">
      {/* Below 1024 there is no sidebar field: the page carries its own (index.css, .page-search). */}
      <SearchField className="page-search" focusIfVisible />
      {(q || r) && !(none && filter === 'All') && (
        <div className="chips" role="group" aria-label="Show">
          {filters.map((f) => <button key={f} className="chip" aria-pressed={filter === f} onClick={() => setFilter(f)}>{f}</button>)}
        </div>
      )}
      {none && q === shownQuery && (
        <div className="search-none" role="status">
          <h2>No results for “{q}”</h2>
          <p>Check the spelling, or try an artist, album or track name.</p>
        </div>
      )}
      {result.error && <LoadError message={result.error} retrying={result.loading} onRetry={result.reload} />}
      {r && filter === 'All' && (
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
                  <div className="h2"><h2>Tracks</h2><button className="link" onClick={() => setFilter('Tracks')}>See all</button></div>
                  <div role="list" style={{ margin: '0 -12px' }}>
                    {tracks.slice(0, 4).map((t, i) => (
                      <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={<TrackSubtitle track={t} album />} menu={() => trackMenu(t)}
                        onPlay={() => engine.playTracks(tracks, i, { kind: 'search', id: q })} />
                    ))}
                  </div>
                </section>
              )}
            </div>
          )}
          {r.albums.length > 0 && (
            <Section title="Albums">
              <div className="cards one-row">{r.albums.map((a) => <AlbumCard key={a.id} album={a} />)}</div>
            </Section>
          )}
          {r.artists.length > 0 && (
            <Section title="Artists">
              <div className="cards one-row">{r.artists.map((a) => <ArtistCard key={a.id} artist={a} />)}</div>
            </Section>
          )}
        </>
      )}
      {r && filter === 'Tracks' && (
        <PickList.Provider value={tracks}>
        <div role="list" className="tracks">
          {tracks.map((t, i) => (
            <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={<TrackSubtitle track={t} album />} menu={() => trackMenu(t)}
              onPlay={() => engine.playTracks(tracks, i, { kind: 'search', id: q })} />
          ))}
        </div>
        </PickList.Provider>
      )}
      {r && filter === 'Albums' && <div className="cards wrap">{r.albums.map((a) => <AlbumCard key={a.id} album={a} />)}</div>}
      {r && filter === 'Artists' && <div className="cards wrap">{r.artists.map((a) => <ArtistCard key={a.id} artist={a} />)}</div>}
    </Page>
  )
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
