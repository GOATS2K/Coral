import { getDefaultStore, useAtom, useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useState, type ReactNode } from 'react'
import { BrowserRouter, Navigate, Route, Routes, useNavigate, useParams } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { api, APIError, get, setUnauthorizedHandler, type User } from './api/client'
import { mixesChanged, clearUserData, keys, loadExcluded, scanFinished, scanMoved, usePlaylists } from './api/queries'
import { panelLimits, sideLimits } from './lib/barWidths'
import { onLibrary } from './lib/libraryHub'
import { clearScans, scanListener } from './lib/scans'
import { loadAlbums } from './lib/albums'
import { startHub, stopHub } from './remote/hub'
import { device, savedDeviceId, saveDeviceId, signedOutKey } from './lib/device'
import { endSession } from './lib/signOut'
import { Album } from './pages/Album'
import { Artist } from './pages/Artist'
import { CantReachPage, SignIn, Setup } from './pages/Auth'
import { Home } from './pages/Home'
import { Mixes } from './pages/Mixes'
import { NowPlayingPage } from './pages/NowPlaying'
import { Albums, Artists, Favourites, Playlist, Recent, Tracks } from './pages/Library'
import { Playlists } from './pages/Playlists'
import { Queue } from './pages/Queue'
import { Search } from './pages/Search'
import { SharedAlbum } from './pages/SharedAlbum'
import { Account, Appearance, HiddenTracks, ManageArtists, MusicFolders, Sessions, Settings, SharedLinks, SoundAnalysis } from './pages/Settings'
import { currentAtom, isLightAtom, nowPlayingOpenAtom, panelWidthAtom, sideWidthAtom, systemDarkAtom, userAtom } from './state/atoms'
import { sharedToken } from './player/shared'
import { NowPlayingPanel } from './ui/NowPlaying'
import { PlayerBar } from './ui/Player'
import { Edge } from './ui/Edge'
import { MenuHost } from './ui/MenuHost'
import { MixPage, MixPanel } from './ui/Tracklist'
import { shownMixAtom, upNextPickedAtom } from './state/tracklist'
import { mixMoved, useFoundMixes, usePlayingMix } from './lib/mixes'
import { HeldScanOffer } from './ui/GpuOffer'
import { ToastHost } from './ui/Toast'
import { PlaylistDialogs } from './ui/PlaylistDialogs'
import { TrackDetailsDialog } from './ui/TrackDetails'
import { QuickSearch } from './ui/QuickSearch'
import { ArtistMergeDialogs } from './ui/ArtistMerge'
import { TagEditor } from './ui/TagEditor'
import { ShareAlbumDialog } from './ui/ShareAlbum'
import { setNavigator } from './lib/nav'
import { usePlayingStyle } from './lib/hooks'
import { NarrowChrome, Page, Rail, Sidebar } from './ui/Shell'
import { DragChip } from './ui/TrackDrag'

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

/** A route whose screen is not built yet: it stays blank. */
function Pending({ title }: { title: string }) {
  return <Page title={title}><h1 className="page-title">{title}</h1></Page>
}

function Shell() {
  const style = usePlayingStyle()
  const open = useAtomValue(nowPlayingOpenAtom)
  const playing = useAtomValue(currentAtom) !== null
  const navigate = useNavigate()
  useEffect(() => setNavigator((to) => void navigate(to)), [navigate])
  // Loaded once after sign-in and kept in the cache: covers by id, the sidebar's playlists, hidden tracks.
  useQuery({ queryKey: keys.allAlbums, queryFn: loadAlbums })
  usePlaylists()
  useQuery({ queryKey: keys.excluded, queryFn: loadExcluded })
  usePlayingMix()
  useFoundMixes()
  // A scan finished anywhere (another client, the file watcher): every library page refreshes. After the hub was
  // down, a scan may have finished unheard: the same refresh, once. While a scan runs, its saved tracks show on Home.
  useEffect(() => onLibrary({ progress: scanMoved, complete: () => void scanFinished(), reconnected: () => void scanFinished(), mix: (id) => void mixesChanged(id), mixMoved }), [])
  useEffect(() => {
    const stop = onLibrary(scanListener)
    return () => { stop(); clearScans() }
  }, [])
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
            <Route path="/artists/:id/discography" element={<ToArtist />} />
            <Route path="/playlists/:id" element={<Playlist />} />
            <Route path="/favourites" element={<Favourites />} />
            <Route path="/recent" element={<Recent />} />
            <Route path="/mixes" element={<Mixes />} />
            <Route path="/mixes/:id" element={<MixPage />} />
            <Route path="/tracks" element={<Tracks />} />
            <Route path="/settings" element={<Settings />} />
            <Route path="/settings/account" element={<Account />} />
            <Route path="/settings/appearance" element={<Appearance />} />
            <Route path="/settings/sessions" element={<Sessions />} />
            <Route path="/settings/hidden-tracks" element={<HiddenTracks />} />
            <Route path="/settings/folders" element={<AdminOnly><MusicFolders /></AdminOnly>} />
            <Route path="/settings/sound-analysis" element={<AdminOnly><SoundAnalysis /></AdminOnly>} />
            <Route path="/settings/shared-links" element={<AdminOnly><SharedLinks /></AdminOnly>} />
            <Route path="/settings/artists" element={<AdminOnly><ManageArtists /></AdminOnly>} />
            <Route path="/now-playing" element={<NowPlayingPage />} />
            <Route path="*" element={<Pending title="Not found" />} />
          </Routes>
        </div>
        {open && playing && <SidePanel style={style} />}
        <Edge side="left" atom={sideWidthAtom} limits={sideLimits} label="Width of the sidebar" />
        {open && playing && <Edge side="right" atom={panelWidthAtom} limits={panelLimits} label="Width of Up next" />}
      </div>
      <PlayerBar />
      <NarrowChrome />
      <ToastHost />
      <DragChip />
      <MenuHost />
      <PlaylistDialogs />
      <TrackDetailsDialog />
      <ArtistMergeDialogs />
      <TagEditor />
      <ShareAlbumDialog />
      <HeldScanOffer />
      <QuickSearch />
    </div>
  )
}

/** `local`: with no user, whether the server lets this device in without a password. Unset: not known, SignIn asks. */
type Session = { setup: boolean; user: User | null; local?: boolean; unreachable?: boolean }

async function loadSession(): Promise<Session> {
  try {
    const status = await get(api.GET('/api/Auth/status'))
    if (status.requiresSetup) return { setup: true, user: null }
    // Signed out: the login screen stays until the user signs in. The server may have missed the sign-out, so the
    // cookie still works: ask it again.
    if (localStorage.getItem(signedOutKey)) {
      if (status.isAuthenticated) void endSession()
      return { setup: false, user: null, local: status.localSignInAvailable }
    }
    // Local network: sign in as the owner without a password.
    if (!status.isAuthenticated && status.localSignInAvailable) {
      try {
        saveDeviceId((await get(api.POST('/api/Auth/local', { body: { device, deviceId: savedDeviceId() } }))).deviceId)
        return { setup: false, user: await get(api.GET('/api/Auth/me')) }
      } catch (e) {
        console.info('[app] local sign-in unavailable', e)
        // The status said yes and the server refused: Sign in would be refused too.
        return { setup: false, user: null, local: e instanceof APIError && e.status === 403 ? false : undefined }
      }
    }
    if (!status.isAuthenticated) return { setup: false, user: null, local: false }
    return { setup: false, user: await get(api.GET('/api/Auth/me')) }
  } catch (e) {
    console.warn('[app] status', e)
    // No server behind /api: the can't-reach state until it answers.
    return { setup: false, user: null, unreachable: e instanceof APIError && e.status === 0 }
  }
}

/** Server settings pages are admin only: anyone else opening one directly goes back to Settings. */
function AdminOnly({ children }: { children: ReactNode }) {
  const user = useAtomValue(userAtom)
  return user?.role === 'Admin' ? children : <Navigate to="/settings" replace />
}

// A 401 anywhere signs the app out.
setUnauthorizedHandler(() => getDefaultStore().set(userAtom, null))

/** A shared album needs no session: it opens before the app asks for one, and never becomes one of the user's devices. */
export default function App() {
  useTheme()
  return sharedToken ? <SharedApp token={sharedToken} /> : <SignedInApp />
}

function SharedApp({ token }: { token: string }) {
  return (
    <BrowserRouter>
      <Routes>
        <Route path="/share/:token/now-playing" element={<SharedAlbum token={token} nowPlaying />} />
        <Route path="*" element={<SharedAlbum token={token} />} />
      </Routes>
    </BrowserRouter>
  )
}

function SignedInApp() {
  const [user, setUser] = useAtom(userAtom)
  const [setup, setSetup] = useState(false)
  const [local, setLocal] = useState<boolean>()
  const [down, setDown] = useState(false)
  const [tick, setTick] = useState(0)
  const recheck = () => setTick((t) => t + 1)

  useEffect(() => {
    let live = true
    void loadSession().then((s) => {
      if (!live) return
      setSetup(s.setup)
      setLocal(s.local)
      setDown(!!s.unreachable)
      setUser(s.user)
    })
    return () => { live = false }
  }, [tick, setUser])

  // Signed out (Sign out or a 401): the cache and the user's atoms go, so nothing of this user shows for the next.
  useEffect(() => {
    if (user === null) clearUserData()
  }, [user])

  // Play on: connected while signed in.
  useEffect(() => {
    if (!user) return
    startHub()
    return stopHub
  }, [user])

  if (user === undefined) return null
  if (down) return <CantReachPage onBack={recheck} />
  if (setup) return <Setup onDone={recheck} />
  if (!user) return <SignIn local={local} onSignedIn={recheck} />
  return (
    <BrowserRouter>
      <Shell />
    </BrowserRouter>
  )
}

/** The old Discography page: its releases are on the artist page now. */
function ToArtist() {
  const { id = '' } = useParams()
  return <Navigate to={`/artists/${id}`} replace />
}

/** While a mix with lines plays, the panel shows its tracklist, or Up next once that is picked. */
function SidePanel({ style }: { style: React.CSSProperties }) {
  const mix = useAtomValue(shownMixAtom)
  const [picked, pick] = useAtom(upNextPickedAtom)
  const id = mix?.track.id ?? null
  useEffect(() => { if (picked && picked !== id) pick(null) }, [picked, id, pick])
  return mix && picked !== id ? <MixPanel mix={mix} style={style} /> : <NowPlayingPanel style={style} />
}
