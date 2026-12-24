import { useAtomValue } from 'jotai'
import { useParams } from 'react-router'
import { api, art, get, type Track } from '../api/client'
import { keys, loadArtist } from '../api/queries'
import { artistTracks, newestFirst as newest } from '../lib/tracks'
import { useCoverStyle, useServer } from '../lib/hooks'
import { artistMenu, trackMenu } from '../lib/menus'
import * as engine from '../player/engine'
import { contextAtom, currentAtom, pausedAtom } from '../state/atoms'
import { AlbumCard, Section } from '../ui/Cards'
import { HeroButtons } from '../ui/Hero'
import * as I from '../ui/icons'
import { Page } from '../ui/Shell'
import { PickList } from '../lib/picking'
import { TrackRow } from '../ui/TrackRow'
import { PageState } from '../ui/States'

export function Artist() {
  const { id = '' } = useParams()
  // One query with the discography and the album page's "More by": opened from either, the page shows at once.
  const artist = useServer(keys.artist(id), () => loadArtist(id))
  const most = useServer(keys.artistMostPlayed(id), async () => {
    const r = await get(api.GET('/api/history/artists/{artistId}/tracks', { params: { path: { artistId: id }, query: { limit: 10 } } }))
    return (r?.data ?? []).map((p) => p.track)
  })
  const a = artist.data?.id === id ? artist.data : undefined
  const releases = newest(a?.releases ?? [])
  const style = useCoverStyle(art(releases.find((r) => r.artworks)?.artworks, 'small'))
  const current = useAtomValue(currentAtom)
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)

  if (!a) return <Page title="Artist" wash="plain"><PageState load={artist} title="Artist" label="Loading artist" /></Page>
  const appears = [...a.featuredIn, ...a.remixerIn, ...a.inCompilation].filter((x, i, all) => all.findIndex((y) => y.id === x.id) === i)
  const playingHere = context?.kind === 'artist' && context.id === a.id
  const play = async (shuffle: boolean) => engine.playTracks(await artistTracks(a.id, releases), 0, { kind: 'artist', id: a.id }, shuffle)
  const mostPlayed: Track[] = most.data ?? []

  return (
    <Page title={a.name} narrowTitle="" wash="cover" washHeight={600} coverUrl={art(releases.find((r) => r.artworks)?.artworks, 'small')} style={style}>
      <div className="hero">
        <div className="art person" aria-hidden="true" style={{ background: 'var(--pill)', boxShadow: 'none' }}><I.Person size={96} /></div>
        <div className="meta">
          <h1>{a.name}</h1>
          <HeroButtons menu={() => artistMenu(a)}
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
          <PickList.Provider value={mostPlayed}>
          <div role="list" className="most-played">
            {mostPlayed.map((t, i) => (
              <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={t.album.name} menu={() => trackMenu(t)}
                onPlay={() => engine.playTracks(mostPlayed, i, { kind: 'artist', id: a.id })} />
            ))}
          </div>
          </PickList.Provider>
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
