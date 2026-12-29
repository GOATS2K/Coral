import { useAtom, useAtomValue } from 'jotai'
import { useEffect, useLayoutEffect, useRef, useState, useSyncExternalStore, type FocusEvent, type KeyboardEvent } from 'react'
import { useLocation, useParams } from 'react-router'
import { api, art, get, type SimpleAlbum, type Track } from '../api/client'
import { keys, loadArtist, prefetchDiscography } from '../api/queries'
import { discographyPages, orderReleases, releaseGroups, type ReleaseGroup, type ReleaseKind } from '../lib/discography'
import { artistLine, plural } from '../lib/format'
import { albumTracks, artistTracks, newestFirst as newest } from '../lib/tracks'
import { useCoverStyle, useServer } from '../lib/hooks'
import { contentScroller, placeOf, useKeepPlace } from '../lib/keepPlace'
import { useNearReleases } from '../lib/nearReleases'
import { useStuck } from '../lib/stuck'
import { useWindowed } from '../lib/windowed'
import { artistMenu, trackMenu } from '../lib/menus'
import * as engine from '../player/engine'
import { artistViewAtom, contextAtom, currentAtom, discographySortAtom, pausedAtom } from '../state/atoms'
import { AlbumCard, Section } from '../ui/Cards'
import { HeroButtons } from '../ui/Hero'
import { SortMenu, ViewSwitch } from '../ui/Library'
import { ReleaseTracks } from '../ui/ReleaseTracks'
import { Page } from '../ui/Shell'
import { PickList } from '../lib/picking'
import { TrackRow } from '../ui/TrackRow'
import { PageState } from '../ui/States'
import { MixCard, MixRows } from './Mixes'
import { sortMixes, useMixTracks } from '../lib/mixes'

const sorts = [{ value: 'newest', label: 'Newest' }, { value: 'oldest', label: 'Oldest' }, { value: 'title', label: 'Title' }]

const narrowQuery = '(max-width: 767px)'
function useNarrow() {
  return useSyncExternalStore((on) => {
    const mq = window.matchMedia(narrowQuery)
    mq.addEventListener('change', on)
    return () => mq.removeEventListener('change', on)
  }, () => window.matchMedia(narrowQuery).matches)
}

/** The number of columns of the artist grid (auto-fill, 180px minimum, gap 24: `.disco-all.grid .cards.wrap`). */
function useColumns() {
  const ref = useRef<HTMLDivElement>(null)
  const [cols, setCols] = useState(6)
  useEffect(() => {
    const el = ref.current
    if (!el) return
    const ro = new ResizeObserver(() => setCols(Math.max(1, Math.floor((el.clientWidth + 24) / (180 + 24)))))
    ro.observe(el)
    return () => ro.disconnect()
  }, [])
  return { ref, cols }
}

const barTop = () => window.matchMedia(narrowQuery).matches ? 0 : 64

/** Own releases sit under their type's heading, so their line starts with the year. Others start with their artists. */
const byLine = (g: ReleaseGroup, r: SimpleAlbum) => g.sub === 'artist' ? artistLine(r.artists, r.type) : g.sub === 'compilation' ? 'Compilation' : undefined

/** What Tab stops at in the list: no tabindex -1 (the small bar's link), nothing hidden or aria-hidden. */
const focusable = 'a[href]:not([tabindex="-1"]), button:not([disabled]):not([tabindex="-1"]), [tabindex="0"]'
const canTakeFocus = (el: HTMLElement) => !el.closest('[aria-hidden="true"]') && el.checkVisibility({ visibilityProperty: true })
/** The top bar and the stuck bar over the list (phones: the bar). */
const barsHeight = () => barTop() + (window.matchMedia(narrowQuery).matches ? 52 : 56)

/** Up and Down move between the track rows of the whole discography. */
function moveBetweenRows(e: KeyboardEvent<HTMLElement>) {
  const row = e.target as HTMLElement
  if ((e.key !== 'ArrowDown' && e.key !== 'ArrowUp') || !row.classList.contains('tr') || e.altKey || e.ctrlKey || e.metaKey) return
  const rows = Array.from(e.currentTarget.querySelectorAll<HTMLElement>('.tr'))
  const next = rows[rows.indexOf(row) + (e.key === 'ArrowDown' ? 1 : -1)]
  if (!next) return
  e.preventDefault()
  // Scrolled by hand with the rows' scroll margin: Firefox leaves it out when the focus scrolls, and the row goes
  // behind the bars.
  next.focus({ preventScroll: true })
  next.scrollIntoView({ block: 'nearest' })
}

/** Each history entry gets its own page, with the place it had. */
export function Artist() {
  const { key } = useLocation()
  return <ArtistPage key={key} place={key} />
}

function ArtistPage({ place }: { place: string }) {
  const { id = '' } = useParams()
  // One query with the discography and the album page's "More by": opened from either, the page shows at once.
  const artist = useServer(keys.artist(id), () => loadArtist(id))
  // The first releases' tracks come with the artist, in one wait.
  useEffect(() => prefetchDiscography(id), [id])
  const most = useServer(keys.artistMostPlayed(id), async () => {
    const r = await get(api.GET('/api/history/artists/{artistId}/tracks', { params: { path: { artistId: id }, query: { limit: 10 } } }))
    return (r?.data ?? []).map((p) => p.track)
  })
  const a = artist.data?.id === id ? artist.data : undefined
  const releases = newest(a?.releases ?? [])
  const style = useCoverStyle(art(releases.find((r) => r.artworks)?.artworks, 'medium'))
  const current = useAtomValue(currentAtom)
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)
  const [sort, setSortNow] = useAtom(discographySortAtom)
  const [view, setViewNow] = useAtom(artistViewAtom)
  const narrow = useNarrow()
  // Back from an album: the picked type and the scroll position of this visit (history entry).
  const [back] = useState(() => placeOf<'all' | ReleaseKind>(place))
  const [filter, setFilterNow] = useState<'all' | ReleaseKind>(back?.state ?? 'all')
  const { mark: barMark, stuck: barIsStuck } = useStuck(barTop)
  const near = useNearReleases()
  const allMixes = useMixTracks().data
  // The release with the focus stays drawn wherever the page scrolls (its box has the same height), so the keys go
  // on scrolling from it, as in Search (#471).
  const [focused, setFocused] = useState<string | null>(null)
  const onFocus = (e: FocusEvent) => setFocused((e.target as HTMLElement).closest<HTMLElement>('.release-block')?.dataset.id ?? null)
  // The window losing the focus blurs too, but its element stays the active one.
  const onBlur = () => { if (!discography.current?.contains(document.activeElement)) setFocused(null) }
  const onKeys = (e: KeyboardEvent<HTMLElement>) => {
    moveBetweenRows(e)
    // Tab from a release that has scrolled away goes on where the page is, so it never jumps back.
    if (e.key !== 'Tab' || e.altKey || e.ctrlKey || e.metaKey || !focused || near.draw.has(focused)) return
    const top = (contentScroller()?.getBoundingClientRect().top ?? 0) + barsHeight()
    const next = Array.from(discography.current?.querySelectorAll<HTMLElement>(focusable) ?? [])
      .find((el) => !el.closest(`[data-id="${focused}"]`) && el.getBoundingClientRect().top >= top && canTakeFocus(el))
    if (!next) return
    e.preventDefault()
    next.focus({ preventScroll: true })
  }
  const hero = useRef<HTMLDivElement>(null)
  const discography = useRef<HTMLElement>(null)
  const { hash } = useLocation()
  const loaded = !!artist.data && artist.data.id === id
  // The album page's "See discography" opens the page at the Discography heading (#discography); back keeps its place.
  useEffect(() => {
    if (loaded && hash === '#discography' && back === undefined) discography.current?.scrollIntoView({ block: 'start' })
  }, [loaded, hash, back])
  useKeepPlace(place, filter)
  // A pill, See all, the sort or the view while the bar is stuck: the page scrolls so the bar stays where it is, stuck
  // (1px past its place), over the start of the new list.
  const keepBar = useRef(false)
  const stuckBefore = (change: () => void) => { keepBar.current = barIsStuck; change() }
  const setFilter = (f: 'all' | ReleaseKind) => stuckBefore(() => setFilterNow(f))
  const setSort = (s: string) => stuckBefore(() => setSortNow(s))
  const setView = (v: typeof view) => stuckBefore(() => setViewNow(v))
  useLayoutEffect(() => {
    if (!keepBar.current) return
    keepBar.current = false
    const mark = discography.current?.querySelector(':scope > .stuck-mark')
    const el = discography.current?.closest('.content')
    if (mark && el) el.scrollTop += mark.getBoundingClientRect().top - el.getBoundingClientRect().top - barTop() + 1
  }, [filter, sort, view])

  if (!a) return <Page title="Artist" wash="plain"><PageState load={artist} title="Artist" label="Loading artist" /></Page>
  const playingHere = context?.kind === 'artist' && context.id === a.id
  // An artist with no releases of their own plays what the page shows (Featured in, Appears in…), in its order.
  const shown = () => shownGroups.flatMap((g) => orderReleases(g.list, sort)).slice(0, 30)
  const tracksToPlay = async () => releases.length ? artistTracks(a.id, releases)
    : (await Promise.all(shown().map((r) => albumTracks(r.id).catch(() => [] as Track[])))).flat()
  const play = async (shuffle: boolean) => engine.playTracks(await tracksToPlay(), 0, { kind: 'artist', id: a.id }, shuffle)
  const mostPlayed: Track[] = most.data ?? []
  const mixes = sortMixes((allMixes ?? []).filter((t) => t.artists.some((x) => x.id === a.id)), sort)
  const mixesIn = (r: SimpleAlbum) => mixes.filter((t) => t.album.id === r.id).length
  // A release that holds nothing but mixes shows under Mixes only
  const groups = releaseGroups(a).map((g) => ({ ...g, list: g.list.filter((r) => !mixesIn(r) || mixesIn(r) < r.trackCount) })).filter((g) => g.list.length)
  const pages = discographyPages(groups)
  const shownGroups = filter === 'all' ? groups : groups.filter((g) => g.id === filter)

  // The pills, sort and view stay under the top bar while the page scrolls.
  const bar = (
    <div className={`disco-bar${barIsStuck ? ' stuck' : ''}`}>
      {groups.length + (mixes.length ? 1 : 0) > 1 && (
        <div className="chips" role="group" aria-label="Show">
          {[{ id: 'all' as const, title: 'All' }, ...groups, ...(mixes.length ? [{ id: 'mixes' as const, title: 'Mixes' }] : [])].map((g) => (
            <button key={g.id} className="chip" aria-pressed={filter === g.id} onClick={() => setFilter(g.id)}>{g.title}</button>
          ))}
        </div>
      )}
      <div className="disco-tools">
        <SortMenu options={sorts} value={sort} onChange={setSort} />
        <ViewSwitch value={view} onChange={setView} />
      </div>
    </div>
  )

  const sections = shownGroups.map((g) => view === 'list' ? (
    <div className="disco-type" key={g.id}>
      {filter === 'all' && <div className="h3"><h3>{g.title}</h3></div>}
      {orderReleases(g.list, sort).map((r) => <ReleaseTracks artistId={a.id} key={r.id} release={r} by={byLine(g, r)} page={pages.get(r.id) ?? 0} narrow={narrow}
        load={near.load.has(r.id)} draw={near.draw.has(r.id) || focused === r.id} observe={near.observe} />)}
    </div>
  ) : (
    <CoverSection key={g.id} group={g} sort={sort} narrow={narrow} picked={filter !== 'all'} capped={filter === 'all' && groups.length > 1}
      onSeeAll={() => setFilter(g.id)} />
  ))

  // "2 albums · 24 EPs · 19 singles": the artist's own releases.
  const own = ([['albums', 'album'], ['eps', 'EP'], ['singles', 'single']] as const)
    .map(([id, one]) => plural(groups.find((g) => g.id === id)?.list.length ?? 0, one)).filter((t) => !t.startsWith('0 ')).join(' · ')

  return (
    <Page title={a.name} restoreScroll={back?.scroll} narrowTitle="" wash="cover" washHeight={600} coverUrl={art(releases.find((r) => r.artworks)?.artworks, 'medium')} style={style}>
      <div ref={hero} className="hero artist-hero">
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
          <PickList.Provider value={mostPlayed}>
          <div role="list" className="most-played">
            {mostPlayed.map((t, i) => (
              <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} subtitle={t.album.name} menu={() => trackMenu(t)}
                onPlay={() => engine.playTracks(mostPlayed, i, { kind: 'artist', id: a.id })} />
            ))}
          </div>
          </PickList.Provider>
        </Section>
      )}
      {!!(groups.length || mixes.length) && (
        <section ref={discography} id="discography" className={`section disco-all ${view}`} onKeyDown={onKeys} onFocus={onFocus} onBlur={onBlur}>
          <div className="h2"><h2>Discography</h2></div>
          <div ref={barMark} className="stuck-mark" />
          {bar}
          {sections}
          {!!mixes.length && (filter === 'all' || filter === 'mixes') && (
            <div className="disco-type">
              {filter === 'all' && <div className="h3"><h3>Mixes</h3></div>}
              {view === 'list' ? <MixRows mixes={mixes} />
                : <div className={narrow && filter === 'all' ? 'cards one-row' : 'cards wrap'}>{mixes.map((m) => <MixCard key={m.id} mix={m} />)}</div>}
            </div>
          )}
        </section>
      )}
    </Page>
  )
}

/**
 * One type of release as covers. A click opens the album page. Big screens: two rows in All, then See all. Phones: one row that scrolls sideways (ten covers) in All, then See all;
 * a picked type is a grid of two columns.
 */
function CoverSection({ group, sort, narrow, picked, capped, onSeeAll }: {
  group: ReleaseGroup; sort: string; narrow: boolean; picked: boolean; capped: boolean; onSeeAll: () => void
}) {
  const { ref, cols } = useColumns()
  const list = orderReleases(group.list, sort)
  const limit = narrow ? 10 : cols * 2
  const cut = capped && list.length > limit
  // A long type's covers come 200 at a time, as on the Albums page.
  const { shown: windowed, sentinel } = useWindowed(list, sort)
  const shown = cut ? list.slice(0, limit) : windowed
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
          <AlbumCard key={r.id} album={r} subtitle={group.sub} subtitleText={group.sub === 'type' ? String(r.releaseYear || '') : undefined} />
        ))}
      </div>
      {!cut && sentinel}
    </div>
  )
}
