import { useAtom, useAtomValue } from 'jotai'
import { useEffect, useRef, useState, useSyncExternalStore, type CSSProperties, type ReactNode } from 'react'
import { useParams } from 'react-router'
import { api, art, get, type SimpleAlbum, type Track } from '../api/client'
import { keys, loadArtist } from '../api/queries'
import { orderReleases, releaseGroups, type ReleaseGroup, type ReleaseKind } from '../lib/discography'
import { artistLine, kindLabel } from '../lib/format'
import { artistTracks, newestFirst as newest } from '../lib/tracks'
import { useCoverStyle, useServer } from '../lib/hooks'
import { artistMenu, trackMenu } from '../lib/menus'
import * as engine from '../player/engine'
import { contextAtom, currentAtom, discographySortAtom, discographyViewAtom, pausedAtom } from '../state/atoms'
import { AlbumCard, ArtistYear, Section } from '../ui/Cards'
import { Cover } from '../ui/Cover'
import { HeroButtons } from '../ui/Hero'
import * as I from '../ui/icons'
import { SortMenu, ViewSwitch } from '../ui/Library'
import { ReleaseTracks } from '../ui/ReleaseTracks'
import { Page } from '../ui/Shell'
import { TrackRow } from '../ui/TrackRow'
import { PageState } from '../ui/States'

const sorts = [{ value: 'newest', label: 'Newest' }, { value: 'oldest', label: 'Oldest' }, { value: 'title', label: 'Title' }]

// DESIGN REVIEW ONLY: which option draws the tracklist on big screens. 'below' (A, default) or 'side' (B, set
// localStorage coral.design.artist = b). The chosen one stays and this switch goes after approval.
const design: 'below' | 'side' = localStorage.getItem('coral.design.artist') === 'b' ? 'side' : 'below'

const narrowQuery = '(max-width: 767px)'
function useNarrow() {
  return useSyncExternalStore((on) => {
    const mq = window.matchMedia(narrowQuery)
    mq.addEventListener('change', on)
    return () => mq.removeEventListener('change', on)
  }, () => window.matchMedia(narrowQuery).matches)
}

/** The number of columns of a card grid (auto-fill, 150px minimum, gap 24). */
function useColumns() {
  const ref = useRef<HTMLDivElement>(null)
  const [cols, setCols] = useState(6)
  useEffect(() => {
    const el = ref.current
    if (!el) return
    const ro = new ResizeObserver(() => setCols(Math.max(1, Math.floor((el.clientWidth + 24) / 174))))
    ro.observe(el)
    return () => ro.disconnect()
  }, [])
  return { ref, cols }
}

export function Artist() {
  const { id = '' } = useParams()
  // One query with the discography and the album page's "More by": opened from either, the page shows at once.
  const artist = useServer(keys.artist(id), () => loadArtist(id))
  const most = useServer(keys.artistMostPlayed(id), async () => {
    const r = await get(api.GET('/api/history/artists/{artistId}/tracks', { params: { path: { artistId: id }, query: { limit: 10 } } }))
    return (r?.data ?? []).map((p) => p.track)
  })
  const a = artist.data?.id === id ? artist.data : undefined
  const releases = newest(a?.releases ?? [])
  const style = useCoverStyle(art(releases.find((r) => r.artworks)?.artworks, 'small'))
  const current = useAtomValue(currentAtom)
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)
  const [sort, setSort] = useAtom(discographySortAtom)
  const [view, setView] = useAtom(discographyViewAtom)
  const narrow = useNarrow()
  const [filter, setFilter] = useState<'all' | ReleaseKind>('all')
  const [openId, setOpenId] = useState<string | null>(null)

  if (!a) return <Page title="Artist" wash="plain"><PageState load={artist} title="Artist" label="Loading artist" /></Page>
  const playingHere = context?.kind === 'artist' && context.id === a.id
  const play = async (shuffle: boolean) => engine.playTracks(await artistTracks(a.id, releases), 0, { kind: 'artist', id: a.id }, shuffle)
  const mostPlayed: Track[] = most.data ?? []
  const groups = releaseGroups(a)
  const shownGroups = filter === 'all' ? groups : groups.filter((g) => g.id === filter)
  const all = groups.flatMap((g) => g.list)
  const opened = all.find((r) => r.id === openId)
  const toggle = (r: SimpleAlbum) => setOpenId((o) => o === r.id ? null : r.id)
  const rows = narrow || view === 'list'
  const side = design === 'side' && !rows && opened

  const sections = (
    <>
      {groups.length > 1 && (
        <div className="chips" role="group" aria-label="Show">
          {[{ id: 'all' as const, title: 'All' }, ...groups].map((g) => (
            <button key={g.id} className="chip" aria-pressed={filter === g.id} onClick={() => setFilter(g.id)}>{g.title}</button>
          ))}
        </div>
      )}
      {shownGroups.map((g) => (
        <ReleaseSection key={g.id} group={g} sort={sort} rows={rows} capped={filter === 'all' && groups.length > 1} titled={filter === 'all'}
          openId={openId} onOpen={toggle} onSeeAll={() => setFilter(g.id)} inlinePanel={design === 'below'} onClose={() => setOpenId(null)} />
      ))}
    </>
  )

  return (
    <Page title={a.name} narrowTitle="" wash="cover" washHeight={600} coverUrl={art(releases.find((r) => r.artworks)?.artworks, 'small')} style={style}
      actions={<><SortMenu options={sorts} value={sort} onChange={setSort} /><ViewSwitch value={view} onChange={setView} /></>}>
      <div className="hero">
        <div className="art person" aria-hidden="true" style={{ background: 'var(--pill)', boxShadow: 'none' }}><I.Person size={96} /></div>
        <div className="meta">
          <h1>{a.name}</h1>
          <HeroButtons menu={() => artistMenu(a)}
            playing={playingHere && !paused}
            onPlay={() => playingHere ? engine.toggle() : void play(false)}
            onShuffle={() => void play(true)}
            favourite={{ kind: 'artist', id: a.id, initial: a.favorited }}
          />
        </div>
      </div>
      {!!mostPlayed.length && (
        <Section title="Your most played">
          <div role="list" className="most-played">
            {mostPlayed.map((t, i) => (
              <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={t.album.name} menu={() => trackMenu(t)}
                onPlay={() => engine.playTracks(mostPlayed, i, { kind: 'artist', id: a.id })} />
            ))}
          </div>
        </Section>
      )}
      {!!groups.length && (
        <section className="section disco-all">
          <div className="h2"><h2>Discography</h2></div>
          {side ? (
            <div className="disco-split">
              <div className="disco-main">{sections}</div>
              <ReleaseTracks key={opened.id} release={opened} variant="side" onClose={() => setOpenId(null)} />
            </div>
          ) : sections}
        </section>
      )}
    </Page>
  )
}

/** One type of release: its heading (with See all when capped), then cards or rows. */
function ReleaseSection({ group, sort, rows, capped, titled, openId, onOpen, onSeeAll, inlinePanel, onClose }: {
  group: ReleaseGroup; sort: string; rows: boolean; capped: boolean; titled: boolean; openId: string | null
  onOpen: (r: SimpleAlbum) => void; onSeeAll: () => void; inlinePanel: boolean; onClose: () => void
}) {
  const { ref, cols } = useColumns()
  const list = orderReleases(group.list, sort)
  // In All, a long type shows two rows of cards (four rows on narrow screens and in the list view), then See all.
  const limit = rows ? 4 : cols * 2
  const cut = capped && list.length > limit
  const shown = cut ? list.slice(0, limit) : list
  const openAt = shown.findIndex((r) => r.id === openId)
  const items: ReactNode[] = []
  shown.forEach((r, i) => {
    if (rows) {
      items.push(<ReleaseRow key={r.id} album={r} sub={group.sub} open={r.id === openId} onToggle={() => onOpen(r)} />)
      if (r.id === openId) items.push(<ReleaseTracks key={`${r.id}-tracks`} release={r} variant="inline" onClose={onClose} />)
      return
    }
    items.push(<AlbumCard key={r.id} album={r} subtitle={group.sub} onOpen={() => onOpen(r)} open={r.id === openId} />)
    // Option A: the panel goes under the open card's row, with a notch under the card.
    const rowEnd = Math.min(shown.length - 1, Math.floor(openAt / cols) * cols + cols - 1)
    if (inlinePanel && openAt >= 0 && i === rowEnd) {
      const col = openAt % cols
      items.push(
        <div key="panel" className="rt-slot" style={{ '--notch': `calc((100% + 24px) / ${cols} * ${col + 0.5} - 12px)` } as CSSProperties}>
          <ReleaseTracks key={shown[openAt].id} release={shown[openAt]} variant="below" onClose={onClose} />
        </div>,
      )
    }
  })
  return (
    <div className="disco-type">
      {titled && (
        <div className="h3">
          <h3>{group.title}</h3>
          {cut && <button className="link" onClick={onSeeAll}>See all</button>}
        </div>
      )}
      <div ref={ref} className={rows ? 'release-rows' : 'cards wrap'}>{items}</div>
    </div>
  )
}

/** A 64px release row (narrow screens and the list view). A click opens its tracklist under it. */
function ReleaseRow({ album, sub, open, onToggle }: { album: SimpleAlbum; sub: ReleaseGroup['sub']; open: boolean; onToggle: () => void }) {
  const line = sub !== 'artist'
    ? [sub === 'type' ? kindLabel(album.type) : 'Compilation', album.releaseYear || null].filter(Boolean).join(' · ')
    : <ArtistYear artist={artistLine(album.artists, album.type)} year={album.releaseYear} />
  return (
    <button className={`album-row release-row${open ? ' open' : ''}`} aria-expanded={open} onClick={onToggle}>
      <Cover artwork={album.artworks} alt="" size="small" className="" />
      <span>
        <b className="ell">{album.name}</b>
        <i className={typeof line === 'string' ? 'ell' : 'split'}>{line}</i>
      </span>
      <I.ChevronDown />
    </button>
  )
}
