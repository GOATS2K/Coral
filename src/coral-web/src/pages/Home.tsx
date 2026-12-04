import { useAtomValue } from 'jotai'
import { api, get } from '../api/client'
import { remember } from '../lib/albums'
import { useLoad } from '../lib/hooks'
import { playlistsAtom } from '../state/atoms'
import { AlbumCard, PlaylistCard, Section } from '../ui/Cards'
import { Page } from '../ui/Shell'

/** Home: Recently added, Most played, New to you, Playlists. The wash takes the playing cover's hue (coral when idle). */
export function Home() {
  const recent = useLoad(async () => remember(await get(api.GET('/api/albums/recently-added'))), [])
  const most = useLoad(async () => remember(await get(api.GET('/api/history/albums/most-played', { params: { query: { limit: 12 } } }))), [])
  const fresh = useLoad(async () => {
    const recs = await get(api.GET('/api/history/recommendations/albums', { params: { query: { limit: 12 } } }))
    return remember((recs ?? []).map((r) => r.album))
  }, [])
  const playlists = useAtomValue(playlistsAtom)

  return (
    <Page title="Home" wash="plain" washHeight={520}>
      <h1 className="page-title">Home</h1>
      {recent.error && <p className="status">{recent.error}</p>}
      {!!recent.data?.length && (
        <Section title="Recently added" more={{ to: '/albums?sort=added' }}>
          <div className="cards one-row">{recent.data.slice(0, 12).map((a) => <AlbumCard key={a.id} album={a} />)}</div>
        </Section>
      )}
      {!!most.data?.length && (
        <Section title="Most played" more={{ to: '/albums?sort=played' }}>
          <div className="cards one-row">{most.data.map((a) => <AlbumCard key={a.id} album={a} />)}</div>
        </Section>
      )}
      {!!fresh.data?.length && (
        <Section title="New to you">
          <div className="cards one-row">{fresh.data.map((a) => <AlbumCard key={a.id} album={a} />)}</div>
        </Section>
      )}
      {!!playlists.length && (
        <Section title="Playlists" more={{ to: '/playlists' }}>
          <div className="cards one-row">{playlists.map((p) => <PlaylistCard key={p.id} playlist={p} />)}</div>
        </Section>
      )}
    </Page>
  )
}
