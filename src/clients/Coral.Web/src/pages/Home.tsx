import { useAtomValue } from 'jotai'
import { Link } from 'react-router'
import { api, get } from '../api/client'
import { remember } from '../lib/albums'
import { keys, usePlaylists } from '../api/queries'
import { useServer } from '../lib/hooks'
import { userAtom } from '../state/atoms'
import { AlbumCard, PlaylistCard, Section } from '../ui/Cards'
import * as I from '../ui/icons'
import { Page } from '../ui/Shell'
import { EmptyLine, LoadError, Loading } from '../ui/States'

/** Home: Recently added, Most played, New to you, Playlists. The wash takes the playing cover's hue (coral when idle). */
export function Home() {
  const recent = useServer(keys.recentlyAdded, async () => remember(await get(api.GET('/api/albums/recently-added'))))
  const most = useServer(keys.mostPlayedAlbums, async () => remember(await get(api.GET('/api/history/albums/most-played', { params: { query: { limit: 12 } } }))))
  const fresh = useServer(keys.newToYou, async () => {
    const recs = await get(api.GET('/api/history/recommendations/albums', { params: { query: { limit: 12 } } }))
    return remember((recs ?? []).map((r) => r.album))
  })
  const playlists = usePlaylists()
  const admin = useAtomValue(userAtom)?.role === 'Admin'
  const retry = () => { recent.reload(); most.reload(); fresh.reload() }
  const noMusic = recent.data?.length === 0
  // Nothing played yet: New to you keeps its header and explains itself; Most played just isn't there.
  const noPlays = most.data?.length === 0

  return (
    <Page title="Home" wash="plain" washHeight={noMusic ? 620 : 520}>
      <h1 className="page-title">Home</h1>
      <Loading active={!recent.data && !recent.error} text="Loading your library…" />
      {recent.error && <LoadError message={recent.error} retrying={recent.loading} onRetry={retry} />}
      {noMusic && (
        <div className="no-music">
          <div className="illo" aria-hidden="true"><span className="a" /><span className="disc" /><span className="b" /><span className="c" /></div>
          <h2>Add your music</h2>
          <p>Add the folder on the server that has your music. Coral adds new files from it.{!admin && <><br />Ask the server’s admin to add one.</>}</p>
          {admin && <Link to="/settings/folders" className="big" style={{ display: 'inline-flex', alignItems: 'center', textDecoration: 'none' }}>Add a music folder</Link>}
        </div>
      )}
      {!!recent.data?.length && (
        <>
          {/* Shuffle all: the whole library in a random order. Shown once Home knows there is music; it loads nothing itself. */}
          <div className="home-shuffle">
            <button className="pill accent"><I.Shuffle />Shuffle all</button>
          </div>
          <Section title="Recently added" more={{ to: '/albums?sort=added' }}>
            <div className="cards one-row">{recent.data.slice(0, 12).map((a) => <AlbumCard key={a.id} album={a} />)}</div>
          </Section>
          {!!most.data?.length && (
            <Section title="Most played" more={{ to: '/albums?sort=played' }}>
              <div className="cards one-row">{most.data.map((a) => <AlbumCard key={a.id} album={a} />)}</div>
            </Section>
          )}
          {fresh.data?.length ? (
            <Section title="New to you">
              <div className="cards one-row">{fresh.data.map((a) => <AlbumCard key={a.id} album={a} />)}</div>
            </Section>
          ) : noPlays && fresh.data && (
            <Section title="New to you">
              <EmptyLine>Play a few albums. New music like them appears here.</EmptyLine>
            </Section>
          )}
          {!!playlists.length && (
            <Section title="Playlists" more={{ to: '/playlists' }}>
              <div className="cards one-row">{playlists.map((p) => <PlaylistCard key={p.id} playlist={p} />)}</div>
            </Section>
          )}
        </>
      )}
    </Page>
  )
}
