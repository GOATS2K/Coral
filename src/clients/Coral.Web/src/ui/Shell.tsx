import { useAtomValue } from 'jotai'
import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties, type HTMLAttributes, type ReactNode } from 'react'
import { Link, NavLink, useLocation, useNavigate } from 'react-router'
import { usePlaylists } from '../api/queries'
import { userAtom } from '../state/atoms'
import { scrollNearEdge } from '../state/trackDrag'
import { AccountAvatar, SettingsAvatar } from './Avatar'
import * as I from './icons'
import { MiniPlayer } from './Player'
import { SearchField } from './SearchField'
import { OfflineCard } from './States'
import { useRailTip } from './Tip'
import { PinnedRow, PlaylistRow } from './TrackDrag'

const nav = [
  { to: '/', label: 'Home', Icon: I.Home, end: true },
  { to: '/artists', label: 'Artists', Icon: I.Person },
  { to: '/albums', label: 'Albums', Icon: I.Albums },
  { to: '/playlists', label: 'Playlists', Icon: I.Playlists },
]

/** The sidebar and the rail also have Mixes, under Artists, and Tracks, between Albums and Playlists. The tab bar is full: there the Playlists page has their cards. */
const sideNav = [...nav.slice(0, 2), { to: '/mixes', label: 'Mixes', Icon: I.Waveform }, nav[2], { to: '/tracks', label: 'Tracks', Icon: I.Tracks }, ...nav.slice(3)]

/** Only the most specific row lights: a pinned playlist's page lights its row, not Playlists. */
function usePinnedOpen() {
  const { pathname } = useLocation()
  return usePlaylists().some((p) => pathname === `/playlists/${p.id}`)
}

/** Favourites, Recently played and the playlists. The rail shows only their pictures. */
function PinnedRows() {
  const playlists = usePlaylists()
  return (
    <>
      <PinnedRow to="/favourites"><span className="pl-icon fav"><I.Heart filled size={16} /></span><span className="ell">Favourites</span></PinnedRow>
      <PinnedRow to="/recent"><span className="pl-icon"><I.Clock /></span><span className="ell">Recently played</span></PinnedRow>
      {playlists.map((p) => <PlaylistRow key={p.id} p={p} />)}
    </>
  )
}

export function Sidebar() {
  const user = useAtomValue(userAtom)
  const pinned = usePinnedOpen()

  return (
    <nav className="sidebar" aria-label="Library">
      <Link to="/" className="brand" style={{ textDecoration: 'none' }}><img src="/logo.png" alt="" />Coral</Link>
      <SearchField hint />
      <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
        {sideNav.map(({ to, label, Icon, end }) => (
          <NavLink key={to} to={to} end={end || (to === '/playlists' && pinned)} className="nav">
            {({ isActive }) => <><Icon size={22} active={isActive} />{label}</>}
          </NavLink>
        ))}
      </div>
      <div className="side-sep" />
      <div className="side-list" onDragOver={(e) => scrollNearEdge(e)}><PinnedRows /></div>
      <div className="account">
        <AccountAvatar />
        <span className="ell">{user?.username}</span>
        <NavLink to="/settings" className="ib dim gear" aria-label="Settings" style={{ marginLeft: 'auto' }}><I.Gear size={20} /></NavLink>
      </div>
    </nav>
  )
}

/** The narrow sidebar: the same items in the same order. In a low window the names go, and then it all scrolls as one (index.css). */
export function Rail() {
  const pinned = usePinnedOpen()
  const { tip, over } = useRailTip()
  return (
    <nav className="rail" aria-label="Library" {...over}>
      <img src="/logo.png" alt="Coral" />
      <div className="rail-items" onDragOver={(e) => scrollNearEdge(e)}>
        <div className="rail-nav">
          {[{ to: '/search', label: 'Search', Icon: I.Search, end: false }, ...sideNav].map(({ to, label, Icon, end }) => (
            <NavLink key={to} to={to} end={end || (to === '/playlists' && pinned)}>
              {({ isActive }) => <><Icon size={22} active={isActive} /><span>{label}</span></>}
            </NavLink>
          ))}
        </div>
        <div className="side-sep" />
        <div className="rail-list" onDragOver={(e) => scrollNearEdge(e)}><PinnedRows /></div>
      </div>
      <SettingsAvatar className="rail-account" />
      {tip}
    </nav>
  )
}

/** Narrow: the iOS floating tab bar, the search circle and the mini player pill. */
export function NarrowChrome() {
  // Now playing is a full page at narrow widths: no tab bar, mini player or fade over it.
  if (useLocation().pathname === '/now-playing') return null
  return (
    <>
      <div className="fade-bottom" aria-hidden="true" />
      <MiniPlayer />
      <nav className="tabbar" aria-label="Library">
        {nav.map(({ to, label, Icon, end }) => (
          <NavLink key={to} to={to} end={end}>
            {({ isActive }) => <><Icon size={22} active={isActive} /><span>{label}</span></>}
          </NavLink>
        ))}
      </nav>
      <NavLink to="/search" className="search-circle" aria-label="Search"><I.Search size={22} /></NavLink>
    </>
  )
}

const topLevel = ['/', '/artists', '/albums', '/playlists', '/search']

export type WashKind = 'none' | 'plain' | 'cover'

/** Browsers without the Navigation API don't say, so there Forward always looks ready. */
const canGoForward = () => (window as { navigation?: { canGoForward: boolean } }).navigation?.canGoForward ?? true

/**
 * A page inside the content column: the Wash (plain, or with the blurred upside-down cover for Album, Artist and
 * Queue), the dot grid, and the top bar that frosts once content scrolls under it.
 * restoreScroll: where a new title starts (back to a page that remembers its place); else the top.
 */
export function Page({ title, wash = 'none', washHeight = 520, coverUrl, style, actions, children, narrowTitle, restoreScroll, drop, shared }: {
  title?: string; wash?: WashKind; washHeight?: number; coverUrl?: string; style?: CSSProperties; actions?: ReactNode; children: ReactNode; narrowTitle?: string
  restoreScroll?: number
  /** What takes tracks dragged onto the page (an open playlist). */
  drop?: HTMLAttributes<HTMLDivElement>
  /** A shared album: Coral's name in the bar, and nowhere to go back to. */
  shared?: boolean
}) {
  const ref = useRef<HTMLDivElement>(null)
  const [scrolled, setScrolled] = useState(false)
  const navigate = useNavigate()
  const location = useLocation()
  useLayoutEffect(() => {
    const el = ref.current?.closest('.content')
    if (!el) return
    el.scrollTop = restoreScroll ?? 0
    const on = () => setScrolled(el.scrollTop > 4)
    on()
    el.addEventListener('scroll', on, { passive: true })
    return () => el.removeEventListener('scroll', on)
    // Only a new title moves the scroll; restoreScroll is read then.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [title])
  useEffect(() => { if (title) document.title = `${title} · Coral` }, [title])
  // Light mode: the cover glow fades out by the bottom of the header, so the track list sits on the plain wash.
  useEffect(() => {
    const page = ref.current
    if (!page || wash !== 'cover') return
    const place = () => {
      const top = page.getBoundingClientRect().top
      const hero = page.querySelector('.hero')
      const list = page.querySelector('.tracks')
      const end = hero ? hero.getBoundingClientRect().bottom : list?.getBoundingClientRect().top
      if (end !== undefined) page.style.setProperty('--glow-end', `${Math.round(end - top)}px`)
    }
    const ro = new ResizeObserver(place)
    ro.observe(page)
    return () => ro.disconnect()
  }, [wash])
  return (
    <div ref={ref} {...drop} className={`page${wash !== 'none' ? ' on-wash' : ''}`} style={{ ...style, '--wash-h': `${washHeight}px` } as CSSProperties}>
      {wash !== 'none' && (
        <div className="wash-clip" aria-hidden="true">
          <div className="wash" />
          {wash === 'cover' && coverUrl && <div className="wash-art"><img src={coverUrl} alt="" /></div>}
        </div>
      )}
      <div className="dots" aria-hidden="true" />
      <div className={`topbar${scrolled ? ' scrolled' : ''}`}>
        {shared ? <span className="share-brand"><img src="/logo.png" alt="" />Coral</span> : <>
          <button className="ib" aria-label="Back" onClick={() => void navigate(-1)}><I.Back /></button>
          <button className="ib" aria-label="Forward" disabled={!canGoForward()} onClick={() => void navigate(1)}><I.Forward /></button>
        </>}
        <div className="actions">{actions}</div>
      </div>
      <div className="narrow-title">
        {shared && <span className="share-brand"><img src="/logo.png" alt="" />Coral</span>}
        {!shared && !topLevel.includes(location.pathname) && <button className="ib back" aria-label="Back" onClick={() => void navigate(-1)}><I.Back /></button>}
        {narrowTitle !== undefined ? narrowTitle : title}
        {actions && <div className="narrow-actions">{actions}</div>}
        {title === 'Home' && <SettingsAvatar className="avatar-link" />}
      </div>
      <div style={{ position: 'relative' }}><OfflineCard />{children}</div>
    </div>
  )
}
