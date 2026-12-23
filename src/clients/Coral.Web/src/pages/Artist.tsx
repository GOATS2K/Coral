import { useAtom, useAtomValue } from 'jotai'
import { useEffect, useRef, useState, useSyncExternalStore } from 'react'
import { useParams } from 'react-router'
import { api, art, get, type SimpleAlbum, type Track } from '../api/client'
import { keys, loadArtist } from '../api/queries'
import { orderReleases, releaseGroups, type ReleaseGroup, type ReleaseKind } from '../lib/discography'
import { artistLine } from '../lib/format'
import { artistTracks, newestFirst as newest } from '../lib/tracks'
import { useCoverStyle, useServer } from '../lib/hooks'
import { useStuck } from '../lib/stuck'
import { artistMenu, trackMenu } from '../lib/menus'
import * as engine from '../player/engine'
import { artistViewAtom, contextAtom, currentAtom, discographySortAtom, pausedAtom } from '../state/atoms'
import { AlbumCard, Section } from '../ui/Cards'
import { HeroButtons } from '../ui/Hero'
import { plural } from '../lib/format'
import { SortMenu, ViewSwitch } from '../ui/Library'
import { ReleaseTracks } from '../ui/ReleaseTracks'
import { Page } from '../ui/Shell'
import { TrackRow } from '../ui/TrackRow'
import { PageState } from '../ui/States'

const sorts = [{ value: 'newest', label: 'Newest' }, { value: 'oldest', label: 'Oldest' }, { value: 'title', label: 'Title' }]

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

const barTop = () => window.matchMedia(narrowQuery).matches ? 0 : 64

/** Own releases sit under their type's heading, so their line starts with the year. Others start with their artists. */
const byLine = (g: ReleaseGroup, r: SimpleAlbum) => g.sub === 'artist' ? artistLine(r.artists, r.type) : g.sub === 'compilation' ? 'Compilation' : undefined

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
  const [view, setView] = useAtom(artistViewAtom)
  const narrow = useNarrow()
  const [filter, setFilter] = useState<'all' | ReleaseKind>('all')
  const [openId, setOpenId] = useState<string | null>(null)
  const { mark: barMark, stuck: barIsStuck } = useStuck(barTop)

  if (!a) return <Page title="Artist" wash="plain"><PageState load={artist} title="Artist" label="Loading artist" /></Page>
  const playingHere = context?.kind === 'artist' && context.id === a.id
  const play = async (shuffle: boolean) => engine.playTracks(await artistTracks(a.id, releases), 0, { kind: 'artist', id: a.id }, shuffle)
  const mostPlayed: Track[] = most.data ?? []
  const groups = releaseGroups(a)
  const shownGroups = filter === 'all' ? groups : groups.filter((g) => g.id === filter)
  const opened = view === 'grid' ? groups.flatMap((g) => g.list).find((r) => r.id === openId) : undefined
  const openedGroup = opened && groups.find((g) => g.list.includes(opened))
  const toggle = (r: SimpleAlbum) => setOpenId((o) => o === r.id ? null : r.id)
  const side = !narrow && opened

  // The pills, sort and view stay under the top bar while the page scrolls.
  const bar = (
    <div className={`disco-bar${barIsStuck ? ' stuck' : ''}`}>
      {groups.length > 1 && (
        <div className="chips" role="group" aria-label="Show">
          {[{ id: 'all' as const, title: 'All' }, ...groups].map((g) => (
            <button key={g.id} className="chip" aria-pressed={filter === g.id} onClick={() => setFilter(g.id)}>{g.title}</button>
          ))}
        </div>
      )}
      <div className="disco-tools">
        <SortMenu options={sorts} value={sort} onChange={setSort} />
        <ViewSwitch value={view} onChange={(v) => { setView(v); setOpenId(null) }} />
      </div>
    </div>
  )

  const sections = shownGroups.map((g) => view === 'list' ? (
    <div className="disco-type" key={g.id}>
      {filter === 'all' && <div className="h3"><h3>{g.title}</h3></div>}
      {orderReleases(g.list, sort).map((r) => <ReleaseTracks artistId={a.id} key={r.id} release={r} variant="block" by={byLine(g, r)} />)}
    </div>
  ) : (
    <CoverSection key={g.id} group={g} sort={sort} narrow={narrow} picked={filter !== 'all'} capped={filter === 'all' && groups.length > 1}
      openId={openId} onOpen={toggle} onSeeAll={() => setFilter(g.id)} />
  ))

  // "2 albums · 24 EPs · 19 singles": the artist's own releases.
  const own = ([['albums', 'album'], ['eps', 'EP'], ['singles', 'single']] as const)
    .map(([id, one]) => plural(groups.find((g) => g.id === id)?.list.length ?? 0, one)).filter((t) => !t.startsWith('0 ')).join(' · ')

  return (
    <Page title={a.name} narrowTitle="" wash="cover" washHeight={600} coverUrl={art(releases.find((r) => r.artworks)?.artworks, 'small')} style={style}>
      <div className="hero artist-hero">
        <div className="meta">
          <h1>{a.name}</h1>
          <span className="details num">{own}</span>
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
        <section className={`section disco-all ${view}`}>
          <div className="h2"><h2>Discography</h2></div>
          <div ref={barMark} className="stuck-mark" />
          {bar}
          {side ? (
            <div className="disco-split">
              <div className="disco-main">{sections}</div>
              <ReleaseTracks artistId={a.id} key={opened.id} release={opened} variant="side" by={byLine(openedGroup, opened)} onClose={() => setOpenId(null)} />
            </div>
          ) : sections}
        </section>
      )}
      {narrow && opened && openedGroup && (
        <ReleaseTracks artistId={a.id} key={opened.id} release={opened} variant="sheet" by={byLine(openedGroup, opened)} onClose={() => setOpenId(null)} />
      )}
    </Page>
  )
}

/**
 * One type of release as covers. A click opens its tracks: beside the covers on big screens, in a sheet on phones.
 * Big screens: two rows in All, then See all. Phones: one row that scrolls sideways (ten covers) in All, then See all;
 * a picked type is a grid of two columns.
 */
function CoverSection({ group, sort, narrow, picked, capped, openId, onOpen, onSeeAll }: {
  group: ReleaseGroup; sort: string; narrow: boolean; picked: boolean; capped: boolean; openId: string | null
  onOpen: (r: SimpleAlbum) => void; onSeeAll: () => void
}) {
  const { ref, cols } = useColumns()
  const list = orderReleases(group.list, sort)
  const limit = narrow ? 10 : cols * 2
  const cut = capped && list.length > limit
  const shown = cut ? list.slice(0, limit) : list
  const row = narrow && !picked
  return (
    <div className="disco-type">
      {!picked && (
        <div className="h3">
          <h3>{group.title}</h3>
          {cut && <button className="link" onClick={onSeeAll}>See all</button>}
        </div>
      )}
      <div ref={ref} className={row ? 'cards one-row' : 'cards wrap'}>
        {shown.map((r) => (
          <AlbumCard key={r.id} album={r} subtitle={group.sub} subtitleText={group.sub === 'type' ? String(r.releaseYear || '') : undefined}
            onOpen={() => onOpen(r)} open={r.id === openId} />
        ))}
      </div>
    </div>
  )
}
