import { getDefaultStore, useAtomValue } from 'jotai'
import { Fragment, useState } from 'react'
import { Link, Navigate, useParams } from 'react-router'
import { api, art, get, type Album as AlbumDto } from '../api/client'
import { remember, rememberAlbums } from '../lib/albums'
import { andList, isCompilation, plural, totalLength } from '../lib/format'
import { releaseDate, type ReleaseDateText } from '../lib/releaseDate'
import { albumOrder, byDisc } from '../lib/tracks'
import { useCoverStyle, useServer } from '../lib/hooks'
import { keys, loadArtist } from '../api/queries'
import { albumMenu, trackMenu } from '../lib/menus'
import * as engine from '../player/engine'
import { contextAtom, currentAtom, pausedAtom, userAtom } from '../state/atoms'
import { AlbumCard, Section } from '../ui/Cards'
import { ArtistChooser } from '../ui/ArtistChooser'
import { Cover } from '../ui/Cover'
import { openCover } from '../ui/CoverEditor'
import { folderOffered } from '../lib/tagEditing'
import { HeroButtons } from '../ui/Hero'
import { Page } from '../ui/Shell'
import { PickList } from '../lib/picking'
import { TrackRow, TrackSubtitle } from '../ui/TrackRow'
import { PageState } from '../ui/States'
import { MixOffer } from '../ui/Tracklist'

/** The genre more than half the tracks share, or null. */
function mainGenre(a: AlbumDto) {
  const counts = new Map<string, number>()
  // Until every server splits multi-value tags, count the part before the first ';', '/' or ','.
  for (const t of a.tracks) {
    const g = t.genre?.name.split(/[;/,]/)[0].trim()
    if (g) counts.set(g, (counts.get(g) ?? 0) + 1)
  }
  const top = [...counts].sort((x, y) => y[1] - x[1])[0]
  return top && top[1] > a.tracks.length / 2 ? top[0] : null
}

/** "Rap · 14 May 2021 · 19 tracks · 1 h 13 min". A line that doesn't fit wraps after a dot; only the genre can break. */
function Details({ album: a }: { album: AlbumDto }) {
  const genre = mainGenre(a)
  const date = releaseDate(a)
  const length = a.tracks.reduce((s, t) => s + t.durationInSeconds, 0)
  return (
    <span className="details num">
      {genre && <>{genre}{'\u00a0· '}</>}
      {date && <><span className="whole"><ReleaseDate date={date} /> ·</span>{' '}</>}
      <span className="whole">{plural(a.tracks.length, 'track')}{length > 0 && ' ·'}</span>
      {length > 0 && <>{' '}<span className="whole">{totalLength(length)}</span></>}
    </span>
  )
}

/** Screen readers get the month's full name. <bdi>: a right-to-left date leaves the rest of the line in its order. */
function ReleaseDate({ date }: { date: ReleaseDateText }) {
  if (date.short === date.full) return <bdi>{date.short}</bdi>
  return <><bdi aria-hidden="true">{date.short}</bdi><bdi className="spoken-only">{date.full}</bdi></>
}

/** The album's cover, large; admins can replace it (Folder only when the album is alone in its folder). */
async function coverOf(a: AlbumDto, dropped?: File) {
  const trackIds = a.tracks.map((t) => t.id)
  const admin = getDefaultStore().get(userAtom)?.role === 'Admin'
  openCover({ title: a.name, artwork: a.artworks, dropped, trackIds, folderOffered: admin && await folderOffered(trackIds).catch(() => false) })
}

export function Album() {
  const { id = '' } = useParams()
  const album = useServer(keys.album(id), async () => {
    const a = await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId: id } } }))
    rememberAlbums([a])
    return a
  })
  const similar = useServer(keys.albumSimilar(id), async () => {
    const recs = await get(api.GET('/api/albums/{albumId}/recommendations', { params: { path: { albumId: id } } }))
    return remember((recs ?? []).map((r) => r.album))
  })
  const a = album.data?.id === id ? album.data : undefined
  const mainArtist = a?.artists[0]
  // "More by" reads the artist page's query, so the artist page then opens at once.
  const artist = useServer(keys.artist(mainArtist?.id ?? ''), () => loadArtist(mainArtist?.id ?? ''), { enabled: !!mainArtist })
  const style = useCoverStyle(art(a?.artworks, 'small'))
  const current = useAtomValue(currentAtom)
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)
  const [chooser, setChooser] = useState(false)

  // An old id (the album was joined, split or retagged) answers with the album it leads to: show it under its own id
  if (album.data && album.data.id !== id) return <Navigate to={`/albums/${album.data.id}`} replace />
  if (!a) return <Page title="Album" wash="plain"><PageState load={album} title="Album" label="Loading album" /></Page>

  const tracks = albumOrder(a.tracks)
  const discs = byDisc(tracks)
  const compilation = isCompilation(a)
  const playingHere = context?.kind === 'album' && context.id === a.id
  // "More by <artist>": at most 4 other releases.
  const more = (artist.data?.releases ?? []).filter((r) => r.id !== a.id).slice(0, 4)
  const isPlaying = (trackId: string) => current?.track.id === trackId && (playingHere || current.track.album.id === a.id)

  return (
    <Page title={a.name} narrowTitle="" wash="cover" washHeight={640} coverUrl={art(a.artworks, 'small')} style={style}>
      <div className="hero top">
        <button type="button" className="art hero-cover" aria-label={`Cover of ${a.name}`} onClick={() => void coverOf(a)}
          onDragOver={(e) => { if (e.dataTransfer.types.includes('Files')) { e.preventDefault(); e.currentTarget.classList.add('over') } }} onDragLeave={(e) => e.currentTarget.classList.remove('over')}
          onDrop={(e) => { e.preventDefault(); e.currentTarget.classList.remove('over'); void coverOf(a, e.dataTransfer.files[0]) }}>
          <Cover artwork={a.artworks} alt="" className="hero-art" />
        </button>
        <div className="meta">
          <h1>{a.name}</h1>
          {compilation ? <span className="by">Various Artists</span> : a.artists.length > 1 ? (
            <button className="by link" aria-haspopup="dialog" onClick={() => setChooser(true)}>{andList(a.artists.map((x) => x.name))}</button>
          ) : (
            <span className="by">{a.artists.map((ar) => <Link key={ar.id} to={`/artists/${ar.id}`}>{ar.name}</Link>)}</span>
          )}
          {chooser && <ArtistChooser artists={a.artists} onClose={() => setChooser(false)} />}
          <Details album={a} />
          <HeroButtons menu={() => albumMenu(a)}
            playing={playingHere && !paused}
            onPlay={() => playingHere ? engine.toggle() : engine.playTracks(tracks, 0, { kind: 'album', id: a.id }, false)}
            onShuffle={() => engine.playTracks(tracks, 0, { kind: 'album', id: a.id }, true)}
            favourite={{ kind: 'album', id: a.id, initial: a.favorited }}
          />
        </div>
      </div>
      <MixOffer tracks={tracks} />
      <PickList.Provider value={tracks}>
      <div className="tracks">
        {discs.map((d) => (
          <Fragment key={d.disc}>
            {/* "Disc N" only when the album has more than one disc. */}
            {discs.length > 1 && <h3 className="disc">Disc {d.disc}</h3>}
            <div role="list">
              {d.tracks.map((t) => {
                const i = tracks.indexOf(t)
                return (
                  <TrackRow key={t.id} track={t} number={t.trackNumber ?? 0} playing={isPlaying(t.id)} menu={() => trackMenu(t, { albumId: a.id })}
                    subtitle={compilation || t.artists.some((x) => x.role === 'Main' && !a.artists.some((y) => y.id === x.id)) ? <TrackSubtitle track={t} /> : undefined}
                    onPlay={() => engine.playTracks(tracks, i, { kind: 'album', id: a.id })} />
                )
              })}
            </div>
          </Fragment>
        ))}
      </div>
      </PickList.Provider>
      {!!similar.data?.length && (
        <Section title="Sonically similar">
          <div className="cards one-row">{similar.data.map((s) => <AlbumCard key={s.id} album={s} />)}</div>
        </Section>
      )}
      {!compilation && mainArtist && more.length > 0 && <>
        {/* A rule between Sonically similar and More by. */}
        {!!similar.data?.length && <hr className="section-rule" aria-hidden="true" />}
        <Section title={`More by ${mainArtist.name}`} more={{ to: `/artists/${mainArtist.id}#discography`, label: 'See discography' }}>
          <div className="cards one-row">{more.map((s) => <AlbumCard key={s.id} album={s} subtitle="type" />)}</div>
        </Section>
      </>}
    </Page>
  )
}
