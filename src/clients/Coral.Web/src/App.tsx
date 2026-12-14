import { getDefaultStore, useAtom, useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useState, type ReactNode } from 'react'
import { BrowserRouter, Navigate, Route, Routes, useNavigate } from 'react-router'
import { api, APIError, get, setUnauthorizedHandler, type User } from './api/client'
import { loadAlbums } from './lib/albums'
import { startHub, stopHub } from './remote/hub'
import { device, savedDeviceId, saveDeviceId, signedOutKey } from './lib/device'
import { Album } from './pages/Album'
import { Artist } from './pages/Artist'
import { CantReachPage, SignIn, Setup } from './pages/Auth'
import { Home } from './pages/Home'
import { NowPlayingPage } from './pages/NowPlaying'
import { Albums, Artists, Discography, Favourites, Playlist, Recent, Tracks } from './pages/Library'
import { Playlists } from './pages/Playlists'
import { Queue } from './pages/Queue'
import { Search } from './pages/Search'
import { Account, Appearance, HiddenTracks, ManageArtists, MusicFolders, Sessions, Settings, SoundAnalysis } from './pages/Settings'
import { currentAtom, isLightAtom, nowPlayingOpenAtom, playlistsAtom, systemDarkAtom, userAtom } from './state/atoms'
import { NowPlayingPanel } from './ui/NowPlaying'
import { PlayerBar } from './ui/Player'
import { MenuHost } from './ui/MenuHost'
import { ToastHost } from './ui/Toast'
import { PlaylistDialogs } from './ui/PlaylistDialogs'
import { ArtistMergeDialogs } from './ui/ArtistMerge'
import { setNavigator } from './lib/nav'
import { loadExcludedTracks } from './lib/recommendations'
import { usePlayingStyle } from './lib/hooks'
import { NarrowChrome, Page, Rail, Sidebar } from './ui/Shell'

/** Follows the system appearance unless the user picked one; sets data-theme on <html>. */
function useTheme() {
  const setSystemDark = useSetAtom(systemDarkAtom)
  const light = useAtomValue(isLightAtom)
  useEffect(() => {
    const mq = window.matchMedia('(prefers-color-scheme: dark)')
    const on = () => setSystemDark(mq.matches)
    on()
    mq.addEventListener('change', on)
    return () => mq.removeEventListener('change', on)
  }, [setSystemDark])
  useEffect(() => { document.documentElement.dataset.theme = light ? 'light' : 'dark' }, [light])
}

/** A route whose screen has no board yet: kept blank until the design session draws it. */
function Pending({ title }: { title: string }) {
  return <Page title={title}><h1 className="page-title">{title}</h1></Page>
}

function Shell() {
  const style = usePlayingStyle()
  const open = useAtomValue(nowPlayingOpenAtom)
  const playing = useAtomValue(currentAtom) !== null
  const setPlaylists = useSetAtom(playlistsAtom)
  const navigate = useNavigate()
  useEffect(() => setNavigator((to) => void navigate(to)), [navigate])
  useEffect(() => {
    void loadAlbums().catch((e: unknown) => console.warn('[app] albums', e))
    void get(api.GET('/api/playlists')).then((p) => setPlaylists(p ?? []), (e: unknown) => console.warn('[app] playlists', e))
    void loadExcludedTracks()
  }, [setPlaylists])
  return (
    <div id="shell" style={style} className={playing ? undefined : 'no-player'}>
      <div className="app">
        <Sidebar />
        <Rail />
        <div className="content">
          <Routes>
            <Route path="/" element={<Home />} />
            <Route path="/albums/:id" element={<Album />} />
            <Route path="/artists/:id" element={<Artist />} />
            <Route path="/playlists" element={<Playlists />} />
            <Route path="/search" element={<Search />} />
            <Route path="/queue" element={<Queue />} />
            <Route path="/albums" element={<Albums />} />
            <Route path="/artists" element={<Artists />} />
            <Route path="/artists/:id/discography" element={<Discography />} />
            <Route path="/playlists/:id" element={<Playlist />} />
            <Route path="/favourites" element={<Favourites />} />
            <Route path="/recent" element={<Recent />} />
            <Route path="/tracks" element={<Tracks />} />
            <Route path="/settings" element={<Settings />} />
            <Route path="/settings/account" element={<Account />} />
            <Route path="/settings/appearance" element={<Appearance />} />
            <Route path="/settings/sessions" element={<Sessions />} />
            <Route path="/settings/hidden-tracks" element={<HiddenTracks />} />
            <Route path="/settings/folders" element={<AdminOnly><MusicFolders /></AdminOnly>} />
            <Route path="/settings/sound-analysis" element={<AdminOnly><SoundAnalysis /></AdminOnly>} />
            <Route path="/settings/artists" element={<AdminOnly><ManageArtists /></AdminOnly>} />
            <Route path="/now-playing" element={<NowPlayingPage />} />
            <Route path="*" element={<Pending title="Not found" />} />
          </Routes>
        </div>
        {open && playing && <NowPlayingPanel style={style} />}
      </div>
      <PlayerBar />
      <NarrowChrome />
      <ToastHost />
      <MenuHost />
      <PlaylistDialogs />
      <ArtistMergeDialogs />
    </div>
  )
}

type Session = { setup: boolean; user: User | null; unreachable?: boolean }

async function loadSession(): Promise<Session> {
  try {
    const status = await get(api.GET('/api/Auth/status'))
    if (status.requiresSetup) return { setup: true, user: null }
    // Local network: sign in as the owner without a password, unless the user signed out (then the login screen stays).
    if (!status.isAuthenticated && status.localSignInAvailable && !localStorage.getItem(signedOutKey)) {
      try {
        saveDeviceId((await get(api.POST('/api/Auth/local', { body: { device, deviceId: savedDeviceId() } }))).deviceId)
        return { setup: false, user: await get(api.GET('/api/Auth/me')) }
      } catch (e) {
        console.info('[app] local sign-in unavailable', e)
      }
    }
    return { setup: false, user: status.isAuthenticated ? await get(api.GET('/api/Auth/me')) : null }
  } catch (e) {
    console.warn('[app] status', e)
    // No server behind /api (Round W10): the can't-reach state until it answers.
    return { setup: false, user: null, unreachable: e instanceof APIError && e.status === 0 }
  }
}

// A 401 anywhere signs the app out.
/** Server settings pages are admin only: anyone else opening one directly goes back to Settings (Overseer finding). */
function AdminOnly({ children }: { children: ReactNode }) {
  const user = useAtomValue(userAtom)
  return user?.role === 'Admin' ? children : <Navigate to="/settings" replace />
}

setUnauthorizedHandler(() => getDefaultStore().set(userAtom, null))

export default function App() {
  useTheme()
  const [user, setUser] = useAtom(userAtom)
  const [setup, setSetup] = useState(false)
  const [down, setDown] = useState(false)
  const [tick, setTick] = useState(0)
  const recheck = () => setTick((t) => t + 1)

  useEffect(() => {
    let live = true
    void loadSession().then((s) => {
      if (!live) return
      setSetup(s.setup)
      setDown(!!s.unreachable)
      setUser(s.user)
    })
    return () => { live = false }
  }, [tick, setUser])

  // Play on: connected while signed in.
  useEffect(() => {
    if (!user) return
    startHub()
    return stopHub
  }, [user])

  if (user === undefined) return null
  if (down) return <CantReachPage onBack={recheck} />
  if (setup) return <Setup onDone={recheck} />
  if (!user) return <SignIn onSignedIn={recheck} />
  return <BrowserRouter><Shell /></BrowserRouter>
}
