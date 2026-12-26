import { useQuery } from '@tanstack/react-query'
import { useAtom, useAtomValue } from 'jotai'
import { useMemo, useState } from 'react'
import { Link } from 'react-router'
import { api, art, get, type Track } from '../api/client'
import { keys } from '../api/queries'
import { trackArtwork } from '../lib/albums'
import { plural, totalLength } from '../lib/format'
import { trackMenu } from '../lib/menus'
import { useMix, useMixes } from '../lib/mixes'
import { PickList } from '../lib/picking'
import { useWindowed } from '../lib/windowed'
import * as engine from '../player/engine'
import { albumsAtom, currentAtom, mixesSortAtom } from '../state/atoms'
import { knownTunes } from '../state/tracklist'
import { HoverCard } from '../ui/Cards'
import { Cover } from '../ui/Cover'
import * as I from '../ui/icons'
import { SortMenu } from '../ui/Library'
import { Page } from '../ui/Shell'
import { LoadError, RowsSkeleton } from '../ui/States'
import { TrackRow, TrackSubtitle } from '../ui/TrackRow'

/** Every track in Mixes, longest first. */
export const useMixTracks = () => useQuery({
  queryKey: [...keys.mixes, 'tracks'],
  queryFn: () => get(api.GET('/api/mixes/tracks', { params: { query: { limit: 600 } } })),
})

const useWithTracklist = () => {
  const list = useMixes()
  return useMemo(() => new Set(list?.mixes.map((m) => m.trackId)), [list])
}

/** "38 of 41 tracks known", a link to the tracklist. */
function Known({ id }: { id: string }) {
  const mix = useMix(id).data
  if (!mix) return <Link to={`/mixes/${id}`}>Tracklist</Link>
  const text = mix.state === 'Ready' ? `${knownTunes(mix.tunes)} of ${plural(mix.tunes.length, 'track')} known` : 'Finding the tracks'
  return <Link to={`/mixes/${id}`} onClick={(e) => e.stopPropagation()}>{text}</Link>
}

export function MixRows({ mixes }: { mixes: Track[] }) {
  const current = useAtomValue(currentAtom)
  const listed = useWithTracklist()
  return (
    <PickList.Provider value={mixes}>
      <div role="list" className="mix-rows">
        {mixes.map((t) => (
          <TrackRow key={t.id} track={t} playing={current?.track.id === t.id} menu={() => trackMenu(t)} onPlay={() => engine.playTracks([t], 0, null)}
            subtitle={<><TrackSubtitle track={t} />{listed.has(t.id) && <> · <Known id={t.id} /></>}</>} />
        ))}
      </div>
    </PickList.Provider>
  )
}

/** A mix as a cover. It opens its tracklist, or its album when it has none. */
export function MixCard({ mix }: { mix: Track }) {
  const albums = useAtomValue(albumsAtom)
  const listed = useWithTracklist().has(mix.id)
  const artwork = trackArtwork(mix, albums)
  const small = art(artwork, 'small')
  return (
    <HoverCard to={listed ? `/mixes/${mix.id}` : `/albums/${mix.album.id}`} menu={() => trackMenu(mix)} urls={small ? [small] : []} kind="album" id={mix.album.id}
      label={mix.title} load={() => Promise.resolve([mix])}>
      <Cover artwork={artwork} alt="" />
      <b className="ell">{mix.title}</b>
      <i className="ell sub">{totalLength(mix.durationInSeconds)}</i>
    </HoverCard>
  )
}

const sorts = [{ value: 'length', label: 'Longest' }, { value: 'title', label: 'Title' }, { value: 'artist', label: 'Artist' }]
const byText = (a = '', b = '') => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true })

export function Mixes() {
  const all = useMixTracks()
  const [sort, setSort] = useAtom(mixesSortAtom)
  const [find, setFind] = useState('')
  const [only, setOnly] = useState(false)
  const listed = useWithTracklist()
  const mixes = useMemo(() => {
    const q = find.trim().toLowerCase()
    const shown = (all.data?.tracks ?? []).filter((t) => (!only || listed.has(t.id)) &&
      (!q || [t.title, t.album.name, ...t.artists.map((a) => a.name)].some((x) => x.toLowerCase().includes(q))))
    return sort === 'title' ? shown.sort((a, b) => byText(a.title, b.title))
      : sort === 'artist' ? shown.sort((a, b) => byText(a.artists[0]?.name, b.artists[0]?.name) || byText(a.title, b.title)) : shown
  }, [all.data, sort, find, only, listed])
  const { shown, sentinel } = useWindowed(mixes, `${sort}|${find}|${only}`)
  return (
    <Page title="Mixes" actions={<SortMenu options={sorts} value={sort} onChange={setSort} />}>
      <h1 className="page-title" style={{ marginBottom: 4 }}>Mixes</h1>
      {all.data && <p className="count num">{all.data.total === 1 ? '1 mix' : `${all.data.total} mixes`}</p>}
      <div className="tab-row">
        <label className="search-field find">
          <I.Search />
          <input type="search" placeholder="Find in mixes" aria-label="Find in mixes" value={find} onChange={(e) => setFind(e.target.value)} />
        </label>
        <div className="chips" role="group" aria-label="Show">
          <button className="chip" aria-pressed={!only} onClick={() => setOnly(false)}>All</button>
          <button className="chip" aria-pressed={only} onClick={() => setOnly(true)}>With a tracklist</button>
        </div>
      </div>
      {all.error && !all.data && <LoadError message={all.error.message} retrying={all.isFetching} onRetry={() => void all.refetch()} />}
      <RowsSkeleton active={all.isLoading} label="Loading mixes" />
      <MixRows mixes={shown} />
      {sentinel}
    </Page>
  )
}
