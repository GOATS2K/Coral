import { useQuery } from '@tanstack/react-query'
import { useAtomValue, useSetAtom } from 'jotai'
import { Fragment, useEffect } from 'react'
import { api, APIError, art, get, type Album, type Track } from '../api/client'
import { keys } from '../api/queries'
import { trackArtists } from '../lib/albums'
import { andList, isCompilation } from '../lib/format'
import { useCoverStyle, usePlayingStyle } from '../lib/hooks'
import { sharedTrackMenu } from '../lib/menus'
import { albumOrder, byDisc } from '../lib/tracks'
import * as engine from '../player/engine'
import { albumOf } from '../player/shared'
import { albumsAtom, cantPlayAtom, currentAtom, pausedAtom } from '../state/atoms'
import type { MenuSpec } from '../state/menu'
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

/** How often an open page asks for its album: it shows new tags and files, and stops when the link is disabled. */
const checkEvery = 10_000

/** Null: the link is wrong, disabled or over. */
async function loadShared(token: string): Promise<{ album: Album; downloads: boolean } | null> {
  try {
    const a = await get(api.GET('/api/shared/{token}', { params: { path: { token } } }))
    return { album: albumOf(token, a), downloads: a.downloads }
  } catch (e) {
    if (e instanceof APIError && e.status === 404) return null
    throw e
  }
}

function download(path: string) {
  const a = document.createElement('a')
  a.href = path
  a.download = ''
  a.click()
}

/** What someone with a link sees: the album page and the player, with no way to the rest of the library. */
export function SharedAlbum({ token, nowPlaying }: { token: string; nowPlaying?: boolean }) {
  const style = usePlayingStyle()
  const playing = useAtomValue(currentAtom) !== null
  const cantPlay = useAtomValue(cantPlayAtom)
  const setAlbums = useSetAtom(albumsAtom)
  // Also in the background: music plays on in a hidden tab
  const load = useQuery({ queryKey: keys.sharedAlbum(token), queryFn: () => loadShared(token), refetchInterval: checkEvery, refetchIntervalInBackground: true })
  const { data: shared, refetch } = load
  const gone = shared === null
  useEffect(() => { if (shared) setAlbums(new Map([[token, shared.album]])) }, [shared, token, setAlbums])
  useEffect(() => {
    if (!gone) return
    engine.reset()
    document.title = 'Coral'
  }, [gone])
  // A track that can't play may be the first sign of a disabled link
  useEffect(() => { if (cantPlay) void refetch() }, [cantPlay, refetch])

  const files = `/api/shared/${token}`
  const menu = (t: Track, playing?: boolean) =>
    sharedTrackMenu(t, { download: shared?.downloads ? () => download(`${files}/tracks/${t.id}/file`) : undefined, playing })
  return (
    <div id="shell" style={style} className={`shared${playing ? '' : ' no-player'}`}>
      <div className="app"><div className="content">
        {gone ? <Ended />
          : !shared ? <Page title="Album" wash="plain" shared><PageState load={{ error: load.error?.message, loading: load.isFetching, reload: () => void refetch() }} title="Album" label="Loading album" /></Page>
          : nowPlaying ? <NowPlayingPage shared={{ home: `/share/${token}`, menu }} />
          : <Shared album={shared.album} onDownload={shared.downloads ? () => download(`${files}/file`) : undefined} menu={menu} />}
      </div></div>
      <PlayerBar shared={(t) => menu(t, true)} />
      {!nowPlaying && <MiniPlayer to={`/share/${token}/now-playing`} />}
      <ToastHost />
      <MenuHost />
    </div>
  )
}

function Ended() {
  return (
    <Page narrowTitle="" shared>
      <div className="share-ended">
        <h1>This shared album is no longer available.</h1>
      </div>
    </Page>
  )
}

function Shared({ album: a, onDownload, menu }: { album: Album; onDownload?: () => void; menu: (t: Track) => MenuSpec }) {
  const cover = art(a.artworks, 'medium')
  const style = useCoverStyle(cover)
  const current = useAtomValue(currentAtom)
  const paused = useAtomValue(pausedAtom)

  const tracks = albumOrder(a.tracks)
  const discs = byDisc(tracks)
  const compilation = isCompilation(a)
  const artists = compilation ? 'Various Artists' : andList(a.artists.map((x) => x.name))
  const here = current?.track.album.id === a.id
  const play = (i: number, shuffle?: boolean) => engine.playTracks(tracks, i, { kind: 'album', id: a.id }, shuffle)
  return (
    <Page title={`${a.name} by ${artists}`} narrowTitle="" wash="cover" washHeight={640} coverUrl={cover} style={style} shared>
      <div className="hero top">
        <Cover artwork={a.artworks} alt={`Cover of ${a.name}`} className="art" />
        <div className="meta">
          <h1>{a.name}</h1>
          <span className="by">{artists}</span>
          <Details album={a} />
          <HeroButtons playing={here && !paused} onPlay={() => here ? engine.toggle() : play(0, false)} onShuffle={() => play(0, true)}
            extra={onDownload && <button className="pill" onClick={onDownload}><I.ArrowDown />Download</button>} />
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
