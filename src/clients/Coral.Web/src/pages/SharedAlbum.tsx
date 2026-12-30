import { useAtomValue } from 'jotai'
import { Fragment, useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { api, art, get, type Track } from '../api/client'
import { keys } from '../api/queries'
import { rememberAlbums, trackArtists } from '../lib/albums'
import { andList, isCompilation } from '../lib/format'
import { useCoverStyle, usePlayingStyle, useServer } from '../lib/hooks'
import { sharedTrackMenu } from '../lib/menus'
import { albumOrder, byDisc } from '../lib/tracks'
import * as engine from '../player/engine'
import { currentAtom, pausedAtom } from '../state/atoms'
import type { MenuSpec } from '../state/menu'
import { hasEnded, sharesAtom } from '../state/share'
import { showToast } from '../state/toast'
import { Cover } from '../ui/Cover'
import { HeroButtons } from '../ui/Hero'
import * as I from '../ui/icons'
import { MenuHost } from '../ui/MenuHost'
import { MiniPlayer, PlayerBar } from '../ui/Player'
import { Page } from '../ui/Shell'
import { PageState } from '../ui/States'
import { ToastHost } from '../ui/Toast'
import { TrackRow } from '../ui/TrackRow'
import { Details } from './Album'
import { NowPlayingPage } from './NowPlaying'

/** What someone with a link sees: the album page and the player, with no way to the rest of the library. */
export function SharedAlbum({ nowPlaying }: { nowPlaying?: boolean }) {
  const { id = '' } = useParams()
  const style = usePlayingStyle()
  const playing = useAtomValue(currentAtom) !== null
  const share = useAtomValue(sharesAtom)[id]
  const [now] = useState(Date.now)
  const open = share && !hasEnded(share, now)
  const menu = (t: Track, playing?: boolean) => sharedTrackMenu(t, { downloads: !!share?.downloads, playing })
  // The album ends: no similar tracks from the library after it
  useEffect(() => engine.setAutoplay(false), [])
  return (
    <div id="shell" style={style} className={`shared${playing ? '' : ' no-player'}`}>
      <div className="app"><div className="content">
        {!open ? <Ended /> : nowPlaying ? <NowPlayingPage shared={{ home: `/share/${id}`, menu }} /> : <Shared id={id} downloads={share.downloads} menu={menu} />}
      </div></div>
      <PlayerBar shared={(t) => menu(t, true)} />
      {!nowPlaying && <MiniPlayer to={`/share/${id}/now-playing`} />}
      <ToastHost />
      <MenuHost />
    </div>
  )
}

function Ended() {
  return (
    <Page title="Shared album" narrowTitle="" shared>
      <div className="share-ended">
        <h1>This shared album is no longer available.</h1>
      </div>
    </Page>
  )
}

function Shared({ id, downloads, menu }: { id: string; downloads: boolean; menu: (t: Track) => MenuSpec }) {
  const album = useServer(keys.album(id), async () => {
    const a = await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId: id } } }))
    rememberAlbums([a])
    return a
  })
  const a = album.data
  const cover = art(a?.artworks, 'medium')
  const style = useCoverStyle(cover)
  const current = useAtomValue(currentAtom)
  const paused = useAtomValue(pausedAtom)
  if (!a) return <Page title="Album" wash="plain" shared><PageState load={album} title="Album" label="Loading album" /></Page>

  const tracks = albumOrder(a.tracks)
  const discs = byDisc(tracks)
  const compilation = isCompilation(a)
  const here = current?.track.album.id === a.id
  const play = (i: number, shuffle?: boolean) => engine.playTracks(tracks, i, { kind: 'album', id: a.id }, shuffle)
  return (
    <Page title={a.name} narrowTitle="" wash="cover" washHeight={640} coverUrl={cover} style={style} shared>
      <div className="hero top">
        <Cover artwork={a.artworks} alt={`Cover of ${a.name}`} className="art" />
        <div className="meta">
          <h1>{a.name}</h1>
          <span className="by">{compilation ? 'Various Artists' : andList(a.artists.map((x) => x.name))}</span>
          <Details album={a} />
          <HeroButtons playing={here && !paused} onPlay={() => here ? engine.toggle() : play(0, false)} onShuffle={() => play(0, true)}
            extra={downloads && <button className="pill" onClick={() => showToast({ text: 'The prototype has no downloads.' })}><I.ArrowDown />Download</button>} />
        </div>
      </div>
      <div className="tracks">
        {discs.map((d) => (
          <Fragment key={d.disc}>
            {discs.length > 1 && <h3 className="disc">Disc {d.disc}</h3>}
            <div role="list">
              {d.tracks.map((t) => (
                <TrackRow key={t.id} track={t} number={t.trackNumber ?? 0} playing={current?.track.id === t.id} clickToPlay noDrag menu={() => menu(t)}
                  subtitle={compilation || t.artists.some((x) => x.role === 'Main' && !a.artists.some((y) => y.id === x.id)) ? trackArtists(t) : undefined}
                  onPlay={() => play(tracks.indexOf(t))} />
              ))}
            </div>
          </Fragment>
        ))}
      </div>
    </Page>
  )
}
