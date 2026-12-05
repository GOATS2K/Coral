import { useAtomValue } from 'jotai'
import { useEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react'
import { Link, NavLink, useLocation, useNavigate } from 'react-router'
import { playlistsAtom, userAtom } from '../state/atoms'
import { Mosaic } from './Cover'
import * as I from './icons'
import { MiniPlayer } from './Player'
import { OfflineCard } from './States'

const nav = [
  { to: '/', label: 'Home', Icon: I.Home, end: true },
  { to: '/artists', label: 'Artists', Icon: I.Person },
  { to: '/albums', label: 'Albums', Icon: I.Albums },
  { to: '/playlists', label: 'Playlists', Icon: I.Playlists },
]

export function Sidebar() {
  const user = useAtomValue(userAtom)
  const playlists = useAtomValue(playlistsAtom)
  const navigate = useNavigate()
  const location = useLocation()
  const params = new URLSearchParams(location.search)
  // The field shows the search page's query; elsewhere it's empty.
  const query = location.pathname === '/search' ? params.get('q') ?? '' : ''

  // Only the most specific row lights (README 43a2d9e): a pinned playlist's page lights its row, not Playlists.
  const pinned = playlists.some((p) => location.pathname === `/playlists/${p.id}`)

  const search = (q: string) => {
    void navigate(q ? `/search?q=${encodeURIComponent(q)}` : '/search', { replace: location.pathname === '/search' })
  }

  return (
    <nav className="sidebar" aria-label="Library">
      <Link to="/" className="brand" style={{ textDecoration: 'none' }}><img src="/logo.png" alt="" />Coral</Link>
      <label className="search-field">
        <I.Search />
        <input type="search" placeholder="Search" value={query} aria-label="Search"
          onChange={(e) => search(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && location.pathname !== '/search' && search(query)} />
        {query && <button className="clear" aria-label="Clear search" onClick={() => search('')}><I.Close size={12} /></button>}
      </label>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
        {nav.map(({ to, label, Icon, end }) => (
          <NavLink key={to} to={to} end={end || (to === '/playlists' && pinned)} className="nav">
            {({ isActive }) => <><Icon size={22} active={isActive} />{label}</>}
          </NavLink>
        ))}
      </div>
      <div className="side-sep" />
      <div className="side-list">
        <NavLink to="/favourites" className="pl"><span className="pl-icon fav"><I.Heart filled size={16} /></span><span className="ell">Favourites</span></NavLink>
        <NavLink to="/recent" className="pl"><span className="pl-icon"><I.Clock /></span><span className="ell">Recently played</span></NavLink>
        {playlists.map((p) => (
          <NavLink key={p.id} to={`/playlists/${p.id}`} className="pl"><Mosaic artworks={p.artworks} small /><span className="ell">{p.name}</span></NavLink>
        ))}
      </div>
      <div className="account">
        <span className="avatar" aria-hidden="true">{user?.username[0]?.toUpperCase()}</span>
        <span className="ell">{user?.username}</span>
        <NavLink to="/settings" className="ib dim gear" aria-label="Settings" style={{ marginLeft: 'auto' }}><I.Gear size={20} /></NavLink>
      </div>
    </nav>
  )
}

export function Rail() {
  const user = useAtomValue(userAtom)
  return (
    <nav className="rail" aria-label="Library">
      <img src="/logo.png" alt="Coral" />
      {[...nav, { to: '/search', label: 'Search', Icon: I.Search, end: false }].map(({ to, label, Icon, end }) => (
        <NavLink key={to} to={to} end={end} aria-label={label}>
          {({ isActive }) => <><Icon size={22} active={isActive} /><span>{label}</span></>}
        </NavLink>
      ))}
      <span className="avatar" aria-hidden="true">{user?.username[0]?.toUpperCase()}</span>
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

/**
 * A page inside the content column: the Wash (plain, or with the blurred upside-down cover for Album, Artist and
 * Queue), the dot grid, and the top bar that frosts once content scrolls under it.
 */
export function Page({ title, wash = 'none', washHeight = 520, coverUrl, style, actions, children, narrowTitle }: {
  title?: string; wash?: WashKind; washHeight?: number; coverUrl?: string; style?: CSSProperties; actions?: ReactNode; children: ReactNode; narrowTitle?: string
}) {
  const ref = useRef<HTMLDivElement>(null)
  const [scrolled, setScrolled] = useState(false)
  const navigate = useNavigate()
  const location = useLocation()
  const user = useAtomValue(userAtom)
  useEffect(() => {
    const el = ref.current?.closest('.content')
    if (!el) return
    el.scrollTop = 0
    const on = () => setScrolled(el.scrollTop > 4)
    on()
    el.addEventListener('scroll', on, { passive: true })
    return () => el.removeEventListener('scroll', on)
  }, [title])
  useEffect(() => { if (title) document.title = `${title} · Coral` }, [title])
  // Light mode: the cover glow fades out by the bottom of the header, so the track list sits on the plain wash (README e86bfb2).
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
    <div ref={ref} className={`page${wash !== 'none' ? ' on-wash' : ''}`} style={{ ...style, '--wash-h': `${washHeight}px` } as CSSProperties}>
      {wash !== 'none' && (
        <div className="wash-clip" aria-hidden="true">
          <div className="wash" />
          {wash === 'cover' && coverUrl && <img className="wash-art" src={coverUrl} alt="" />}
        </div>
      )}
      <div className="dots" aria-hidden="true" />
      <div className={`topbar${scrolled ? ' scrolled' : ''}`}>
        <button className="ib" aria-label="Back" onClick={() => void navigate(-1)}><I.Back /></button>
        <button className="ib" aria-label="Forward" onClick={() => void navigate(1)}><I.Forward /></button>
        <div className="actions">{actions}</div>
      </div>
      <div className="narrow-title">
        {!topLevel.includes(location.pathname) && <button className="ib back" aria-label="Back" onClick={() => void navigate(-1)}><I.Back /></button>}
        {narrowTitle !== undefined ? narrowTitle : title}
        {actions && <div className="narrow-actions">{actions}</div>}
        {title === 'Home' && <Link to="/settings" className="avatar" aria-label="Settings">{user?.username[0]?.toUpperCase()}</Link>}
      </div>
      <div style={{ position: 'relative' }}><OfflineCard />{children}</div>
    </div>
  )
}
