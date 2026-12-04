import { useAtomValue } from 'jotai'
import { Link } from 'react-router'
import { api, get } from '../api/client'
import { plural } from '../lib/format'
import { useLoad } from '../lib/hooks'
import { playlistsAtom } from '../state/atoms'
import { PlaylistCard, Section } from '../ui/Cards'
import * as I from '../ui/icons'
import { Page } from '../ui/Shell'

export function Playlists() {
  const playlists = useAtomValue(playlistsAtom)
  const summary = useLoad(() => get(api.GET('/api/favorites/summary')), [])
  const s = summary.data
  const favDetail = s ? [plural(s.tracks, 'track'), plural(s.albums, 'album'), plural(s.artists, 'artist')].join(' · ') : undefined

  return (
    <Page title="Playlists" actions={<>
      <button className="ib" aria-label="Sort" style={{ background: 'none' }}><I.Sort size={20} /></button>
      <button className="new"><I.Plus size={18} />New playlist</button>
    </>}>
      <h1 className="page-title">Playlists</h1>
      <div className="lib-tiles">
        <Tile to="/favourites" icon={<span className="pl-icon fav" style={{ color: '#fff' }}><I.Heart filled size={22} /></span>} title="Favourites" detail={favDetail} />
        <Tile to="/recent" icon={<span className="pl-icon"><I.Clock size={22} /></span>} title="Recently played" />
        <Tile to="/tracks" icon={<span className="pl-icon"><I.Note size={22} /></span>} title="Tracks" />
      </div>
      {!!playlists.length && (
        <Section title="Your playlists">
          <div className="cards wrap">{playlists.map((p) => <PlaylistCard key={p.id} playlist={p} />)}</div>
        </Section>
      )}
    </Page>
  )
}

function Tile({ to, icon, title, detail }: { to: string; icon: React.ReactNode; title: string; detail?: string }) {
  return (
    <Link to={to} className="lib-tile">
      {icon}
      <span style={{ display: 'flex', flexDirection: 'column', minWidth: 0 }}>
        <b className="ell">{title}</b>
        {detail && <i className="ell">{detail}</i>}
      </span>
      <span className="chev"><I.Chevron size={18} /></span>
    </Link>
  )
}
