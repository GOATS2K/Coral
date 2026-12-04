import { useAtomValue } from 'jotai'
import { useParams } from 'react-router'
import { api, art, get, type SimpleAlbum, type Track } from '../api/client'
import { rememberAlbums } from '../lib/albums'
import { useCoverStyle, useLoad } from '../lib/hooks'
import * as engine from '../player/engine'
import { contextAtom, currentAtom, pausedAtom } from '../state/atoms'
import { AlbumCard, Section } from '../ui/Cards'
import { HeroButtons } from '../ui/Hero'
import * as I from '../ui/icons'
import { Page } from '../ui/Shell'
import { TrackRow } from '../ui/TrackRow'

const newest = (a: SimpleAlbum[]) => [...a].sort((x, y) => (y.releaseYear || 0) - (x.releaseYear || 0) || y.createdAt.localeCompare(x.createdAt))

/** Everything the artist released, newest first (iOS R33). */
async function releaseTracks(releases: SimpleAlbum[]) {
  const details = await Promise.all(newest(releases).slice(0, 30).map((a) =>
    get(api.GET('/api/albums/{albumId}', { params: { path: { albumId: a.id } } })).catch(() => null)))
  return details.flatMap((d) => d ? [...d.tracks].sort((x, y) => x.discNumber - y.discNumber || x.trackNumber - y.trackNumber) : [])
}

export function Artist() {
  const { id = '' } = useParams()
  const artist = useLoad(async () => {
    const a = await get(api.GET('/api/artists/{artistId}', { params: { path: { artistId: id } } }))
    rememberAlbums([...a.releases, ...a.featuredIn, ...a.remixerIn, ...a.inCompilation])
    return a
  }, [id])
  const most = useLoad(async () => {
    const r = await get(api.GET('/api/history/artists/{artistId}/tracks', { params: { path: { artistId: id }, query: { limit: 10 } } }))
    return (r?.data ?? []).map((p) => p.track)
  }, [id])
  const a = artist.data?.id === id ? artist.data : undefined
  const releases = newest(a?.releases ?? [])
  const style = useCoverStyle(art(releases.find((r) => r.artworks)?.artworks, 'small'))
  const current = useAtomValue(currentAtom)
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)

  if (!a) return <Page title="Artist" wash="plain">{artist.error && <p className="status">{artist.error}</p>}</Page>
  const appears = [...a.featuredIn, ...a.remixerIn, ...a.inCompilation].filter((x, i, all) => all.findIndex((y) => y.id === x.id) === i)
  const playingHere = context?.kind === 'artist' && context.id === a.id
  const play = async (shuffle: boolean) => engine.playTracks(await releaseTracks(releases), 0, { kind: 'artist', id: a.id }, shuffle)
  const mostPlayed: Track[] = most.data ?? []

  return (
    <Page title={a.name} narrowTitle="" wash="cover" washHeight={600} coverUrl={art(releases.find((r) => r.artworks)?.artworks, 'small')} style={style}>
      <div className="hero">
        <div className="art person" aria-hidden="true" style={{ background: 'var(--pill)', boxShadow: 'none' }}><I.Person size={96} /></div>
        <div className="meta">
          <h1>{a.name}</h1>
          <HeroButtons
            playing={playingHere && !paused}
            onPlay={() => playingHere ? engine.toggle() : void play(false)}
            onShuffle={() => void play(true)}
            favourite={{ kind: 'artist', id: a.id, initial: a.favorited }}
          />
        </div>
      </div>
      {!!releases.length && (
        <Section title="Releases" more={{ to: `/artists/${a.id}/discography`, label: 'See discography' }}>
          <div className="cards one-row">{releases.map((r) => <AlbumCard key={r.id} album={r} subtitle="type" />)}</div>
        </Section>
      )}
      {!!mostPlayed.length && (
        <Section title="Your most played">
          <div role="list" className="most-played">
            {mostPlayed.map((t, i) => (
              <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={t.album.name}
                onPlay={() => engine.playTracks(mostPlayed, i, { kind: 'artist', id: a.id })} />
            ))}
          </div>
        </Section>
      )}
      {!!appears.length && (
        <Section title="Appears on">
          <div className="cards one-row">{appears.map((r) => <AlbumCard key={r.id} album={r} />)}</div>
        </Section>
      )}
    </Page>
  )
}
