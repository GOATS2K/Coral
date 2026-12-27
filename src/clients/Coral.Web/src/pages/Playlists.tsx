import { useAtom } from 'jotai'
import { useMemo } from 'react'
import { Link } from 'react-router'
import { api, get } from '../api/client'
import { plural } from '../lib/format'
import { keys, usePlaylists } from '../api/queries'
import { useServer } from '../lib/hooks'
import { EmptyLine } from '../ui/States'
import { playlistsSortAtom } from '../state/atoms'
import { openDialog } from '../state/dialog'
import { SortMenu } from '../ui/Library'
import { PlaylistCard, Section } from '../ui/Cards'
import * as I from '../ui/icons'
import { Page } from '../ui/Shell'

const playlistSorts = [{ value: 'changed', label: 'Recently changed' }, { value: 'added', label: 'Recently added' }, { value: 'name', label: 'Name' }]

export function Playlists() {
  const all = usePlaylists()
  const [sort, setSort] = useAtom(playlistsSortAtom)
  const playlists = useMemo(() => [...all].sort((a, b) =>
    sort === 'name' ? a.name.localeCompare(b.name, undefined, { sensitivity: 'base', numeric: true })
      : sort === 'added' ? b.createdAt.localeCompare(a.createdAt) : b.updatedAt.localeCompare(a.updatedAt)), [all, sort])
  const summary = useServer(keys.favourite('summary'), () => get(api.GET('/api/favorites/summary')))
  const s = summary.data
  const favDetail = s ? [plural(s.tracks, 'track'), plural(s.albums, 'album'), plural(s.artists, 'artist')].join(' · ') : undefined

  return (
    // With no playlists there's nothing to sort, and the New playlist row is the one call to action (Refactoring UI rules).
    <Page title="Playlists" actions={playlists.length ? <>
      <SortMenu options={playlistSorts} value={sort} onChange={setSort} />
      <button className="new" onClick={() => openDialog({ kind: 'new', openAfter: true })}><I.Plus size={18} /><span className="label">New playlist</span></button>
    </> : undefined}>
      <h1 className="page-title">Playlists</h1>
      <div className="lib-tiles">
        <Tile to="/favourites" icon={<span className="pl-icon fav" style={{ color: '#fff' }}><I.Heart filled size={22} /></span>} title="Favourites" detail={favDetail} />
        <Tile to="/recent" icon={<span className="pl-icon"><I.Clock size={22} /></span>} title="Recently played" />
        <Tile to="/tracks" className="tracks-tile" icon={<span className="pl-icon"><I.Note size={22} /></span>} title="Tracks" />
        <Tile to="/mixes" className="tracks-tile" icon={<span className="pl-icon"><I.Waveform size={22} /></span>} title="Mixes" />
      </div>
      <Section title="Your playlists">
        {playlists.length ? (
          <div className="cards wrap">{playlists.map((p) => <PlaylistCard key={p.id} playlist={p} />)}</div>
        ) : (
          <>
            <button className="new-row" onClick={() => openDialog({ kind: 'new', openAfter: true })}><span className="tile"><I.Plus size={22} /></span>New playlist</button>
            <EmptyLine>Make a playlist here, or with Add to playlist in any track’s ··· menu.</EmptyLine>
          </>
        )}
      </Section>
    </Page>
  )
}

function Tile({ to, icon, title, detail, className }: { to: string; icon: React.ReactNode; title: string; detail?: string; className?: string }) {
  return (
    <Link to={to} className={`lib-tile${className ? ` ${className}` : ''}`}>
      {icon}
      <span style={{ display: 'flex', flexDirection: 'column', minWidth: 0 }}>
        <b className="ell">{title}</b>
        {detail && <i className="ell">{detail}</i>}
      </span>
      <span className="chev"><I.Chevron size={18} /></span>
    </Link>
  )
}
