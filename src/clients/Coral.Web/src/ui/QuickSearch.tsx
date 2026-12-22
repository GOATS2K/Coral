import { useAtomValue } from 'jotai'
import { useEffect, useRef } from 'react'
import type { SimpleAlbum } from '../api/client'
import { trackArtists, trackArtwork } from '../lib/albums'
import { artistLine } from '../lib/format'
import { albumsAtom } from '../state/atoms'
import { quickSearchViewAtom, type QuickItem, type QuickView } from '../state/quickSearch'
import { Cover, Mosaic } from './Cover'
import * as I from './icons'
import { Spinner } from './States'

/** Quick search (Ctrl+K / ⌘K): a panel over the page with a field and one list of results. */
const groups = [
  { title: 'Top result', has: (i: QuickItem) => 'top' in i && !!i.top },
  { title: 'Tracks', has: (i: QuickItem) => i.kind === 'track' && !i.top },
  { title: 'Albums', has: (i: QuickItem) => i.kind === 'album' && !i.top },
  { title: 'Artists', has: (i: QuickItem) => i.kind === 'artist' && !i.top },
  { title: 'Playlists', has: (i: QuickItem) => i.kind === 'playlist' },
]

export function QuickSearch() {
  const view = useAtomValue(quickSearchViewAtom)
  return view ? <QuickSearchPanel view={view} /> : null
}

function QuickSearchPanel({ view }: { view: QuickView }) {
  const ref = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    const d = ref.current
    if (d && !d.open) d.showModal()
  }, [])
  const indexed = view.items.map((item, index) => ({ item, index }))
  const showList = view.items.length > 0
  const optionId = (i: number) => `qs-opt-${i}`
  return (
    <dialog ref={ref} className="qs" aria-label="Quick search">
      <div className="qs-field">
        <I.Search size={22} />
        <input type="text" placeholder="Search" value={view.text} readOnly role="combobox" aria-expanded={showList}
          aria-controls="qs-list" aria-autocomplete="list" aria-activedescendant={showList ? optionId(view.selected) : undefined}
          autoComplete="off" spellCheck={false} />
        {view.loading && <Spinner label="Searching" />}
      </div>
      {showList && (
        <div className="qs-list" id="qs-list" role="listbox" aria-label="Results">
          {groups.map((g) => {
            const rows = indexed.filter(({ item }) => g.has(item))
            if (!rows.length) return null
            return (
              <div key={g.title} role="group" aria-labelledby={`qs-g-${g.title}`}>
                <div className="qs-hdr" id={`qs-g-${g.title}`} role="presentation">{g.title}</div>
                {rows.map(({ item, index }) => <Row key={index} id={optionId(index)} item={item} selected={view.selected === index} />)}
              </div>
            )
          })}
          <div className="qs-sep" role="presentation" />
          <div className={`qs-row${view.selected === view.items.length ? ' sel' : ''}`} id={optionId(view.items.length)} role="option" aria-selected={view.selected === view.items.length}>
            <span className="qs-art icon"><I.Search size={20} /></span>
            <span className="qs-t"><b className="ell">Show all results</b></span>
            {view.selected === view.items.length && <span className="qs-act">Open</span>}
          </div>
        </div>
      )}
      {view.none && (
        <div className="qs-state" role="status">
          <b>No results for “{view.text}”</b>
          <p>Check the spelling, or try an artist, album or track name.</p>
        </div>
      )}
      {view.error && (
        <div className="qs-state" role="alert">
          <p>{view.error}</p>
          <button type="button" className="pill small">Try again</button>
        </div>
      )}
    </dialog>
  )
}

function Row({ id, item, selected }: { id: string; item: QuickItem; selected: boolean }) {
  const albums = useAtomValue(albumsAtom)
  const { art, title, line } = describe(item, albums)
  return (
    <div className={`qs-row${selected ? ' sel' : ''}`} id={id} role="option" aria-selected={selected}>
      {art}
      <span className="qs-t"><b className="ell">{title}</b><i className="ell">{line}</i></span>
      {selected && <span className="qs-act">{item.kind === 'track' ? 'Play' : 'Open'}</span>}
    </div>
  )
}

function describe(item: QuickItem, albums: Map<string, SimpleAlbum>) {
  switch (item.kind) {
    case 'track': {
      const t = item.track
      const artists = trackArtists(t)
      return {
        art: <Cover artwork={trackArtwork(t, albums)} alt="" size="small" className="qs-art" />,
        title: t.title,
        line: item.top ? `Track · ${artists}` : `${artists} · ${t.album.name}`,
      }
    }
    case 'album': {
      const a = item.album
      const by = artistLine(a.artists, a.type)
      return {
        art: <Cover artwork={a.artworks} alt="" size="small" className="qs-art" />,
        title: a.name,
        line: item.top ? `Album · ${by}` : a.releaseYear ? `${by} · ${a.releaseYear}` : by,
      }
    }
    case 'artist':
      return { art: <span className="qs-art person"><I.Person size={22} /></span>, title: item.artist.name, line: 'Artist' }
    case 'playlist': {
      const n = item.playlist.trackCount
      return { art: <span className="qs-art"><Mosaic artworks={item.playlist.artworks} small /></span>, title: item.playlist.name, line: `${n} ${n === 1 ? 'track' : 'tracks'}` }
    }
  }
}
