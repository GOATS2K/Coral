import { useAtomValue } from 'jotai'
import { Fragment } from 'react'
import { Link } from 'react-router'
import { api, get, type SimpleAlbum } from '../api/client'
import { keys } from '../api/queries'
import { rememberAlbums } from '../lib/albums'
import { artistLine, isCompilation, kindLabel, plural, totalLength } from '../lib/format'
import { useServer } from '../lib/hooks'
import { trackMenu } from '../lib/menus'
import { albumOrder, byDisc } from '../lib/tracks'
import * as engine from '../player/engine'
import { contextAtom, currentAtom, pausedAtom } from '../state/atoms'
import { Cover } from './Cover'
import * as I from './icons'
import { TrackRow, TrackSubtitle } from './TrackRow'

/**
 * A release's tracklist on the artist page, with Play, Shuffle and Go to album.
 * below: a panel under the card's grid row (option A). side: the column beside the grid (option B).
 * inline: under a release row (narrow widths and the list view, both options).
 */
export function ReleaseTracks({ release, variant, onClose }: { release: SimpleAlbum; variant: 'below' | 'side' | 'inline'; onClose: () => void }) {
  const album = useServer(keys.album(release.id), async () => {
    const a = await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId: release.id } } }))
    rememberAlbums([a])
    return a
  })
  const current = useAtomValue(currentAtom)
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)
  const a = album.data?.id === release.id ? album.data : undefined
  const tracks = a ? albumOrder(a.tracks) : []
  const discs = byDisc(tracks)
  const compilation = a ? isCompilation(a) : false
  const ctx = { kind: 'album' as const, id: release.id }
  const playingHere = context?.kind === 'album' && context.id === release.id
  const length = tracks.reduce((s, t) => s + t.durationInSeconds, 0)
  const by = release.type === 'Compilation' ? 'Compilation' : release.artists.length ? artistLine(release.artists, release.type) : kindLabel(release.type)
  const details = [variant === 'side' ? by : kindLabel(release.type), release.releaseYear || null, a && plural(tracks.length, 'track'), length ? totalLength(length) : null]
    .filter(Boolean).join(' · ')

  const buttons = (
    <div className="rt-buttons">
      <button className="pill accent" onClick={() => playingHere ? engine.toggle() : engine.playTracks(tracks, 0, ctx, false)} disabled={!a}>
        {playingHere && !paused ? <><I.Pause />Pause</> : <><I.Play />Play</>}
      </button>
      <button className="pill" onClick={() => engine.playTracks(tracks, 0, ctx, true)} disabled={!a}><I.Shuffle />Shuffle</button>
      <Link className="pill text" to={`/albums/${release.id}`}>Go to album</Link>
    </div>
  )

  return (
    <section className={`release-tracks ${variant}`} aria-label={release.name}>
      {variant !== 'inline' && (
        <div className="rt-head">
          {variant === 'side' && <Cover artwork={release.artworks} alt="" className="rt-art" />}
          <div className="rt-title">
            <h3 className="ell">{release.name}</h3>
            <span className="details num ell">{details}</span>
          </div>
          <button className="ib glass" aria-label="Close" onClick={onClose}><I.Close /></button>
        </div>
      )}
      {buttons}
      <div className="rt-list">
        {discs.map((d) => (
          <Fragment key={d.disc}>
            {discs.length > 1 && <h4 className="disc">Disc {d.disc}</h4>}
            {d.tracks.map((t) => {
              const i = tracks.indexOf(t)
              return (
                <TrackRow key={t.id} track={t} number={t.trackNumber ?? 0} playing={current?.track.id === t.id}
                  menu={() => trackMenu(t)}
                  subtitle={a && (compilation || t.artists.some((x) => x.role === 'Main' && !a.artists.some((y) => y.id === x.id))) ? <TrackSubtitle track={t} /> : undefined}
                  onPlay={() => engine.playTracks(tracks, i, ctx)} />
              )
            })}
          </Fragment>
        ))}
      </div>
    </section>
  )
}
