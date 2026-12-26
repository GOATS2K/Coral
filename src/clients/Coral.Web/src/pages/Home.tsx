import { useAtomValue } from 'jotai'
import { useState } from 'react'
import { api, get } from '../api/client'
import { remember } from '../lib/albums'
import { keys, usePlaylists } from '../api/queries'
import { useServer } from '../lib/hooks'
import { useScanCard } from '../lib/scans'
import { userAtom } from '../state/atoms'
import { AddFolder } from '../ui/AddFolder'
import { AlbumCard, PlaylistCard, Section } from '../ui/Cards'
import { AnalysisNotice } from '../ui/AnalysisNotice'
import { ScanCard } from '../ui/ScanCard'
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
  const { card, ready } = useScanCard(admin)
  const [adding, setAdding] = useState(false)
  const retry = () => { recent.reload(); most.reload(); fresh.reload() }
  const noMusic = recent.data?.length === 0
  // Nothing played yet: New to you keeps its header and explains itself; Most played just isn't there.
  const noPlays = most.data?.length === 0

  return (
    <Page title="Home" wash="plain" washHeight={noMusic ? 620 : 520}>
      <h1 className="page-title">Home</h1>
      <Loading active={!recent.data && !recent.error} text="Loading your library…" />
      {recent.error && <LoadError message={recent.error} retrying={recent.loading} onRetry={retry} />}
      {card && <ScanCard {...card} />}
      {noMusic && ready && !card && (
        <div className="no-music">
          <div className="illo" aria-hidden="true"><span className="a" /><span className="disc" /><span className="b" /><span className="c" /></div>
          <h2>Add your music</h2>
          <p>Add the folder on the server that has your music. Coral adds new files from it.{!admin && <><br />Ask the server’s admin to add one.</>}</p>
          {admin && <button className="big" onClick={() => setAdding(true)}>Add a music folder</button>}
        </div>
      )}
      {!!recent.data?.length && (
        <>
          <AnalysisNotice hidden={!!card} />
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
      {adding && <AddFolder onClose={() => setAdding(false)} />}
    </Page>
  )
}
