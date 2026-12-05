import { useState } from 'react'
import type { Artwork } from '../api/client'
import { art } from '../api/client'
import { Person } from './icons'

export function Cover({ artwork, alt, size = 'medium', className = 'cover' }: { artwork?: Artwork | null; alt: string; size?: 'small' | 'medium' | 'original'; className?: string }) {
  const src = art(artwork, size)
  // A cover that fails to load (offline, missing file) shows the empty tile, never the browser's broken image.
  const [failed, setFailed] = useState<string | null>(null)
  return src && failed !== src
    ? <img className={className} src={src} alt={alt} loading="lazy" decoding="async" onError={() => setFailed(src)} />
    : <div className={className} role="img" aria-label={alt} />
}

/** 2×2 playlist mosaic (iOS rule); one cover fills the tile, none shows the tile colour. */
export function Mosaic({ artworks, small, tiny }: { artworks: Artwork[]; small?: boolean; tiny?: boolean }) {
  const list = artworks.filter((a) => a.small || a.medium)
  if (list.length < 4 && list.length > 0) {
    return <div className={`mosaic${small ? ' small' : ''}${tiny ? ' tiny' : ''}`} aria-hidden="true" style={{ display: 'block' }}><img src={art(list[0], small || tiny ? 'small' : 'medium')} alt="" style={{ width: '100%', height: '100%' }} /></div>
  }
  return (
    <div className={`mosaic${small ? ' small' : ''}${tiny ? ' tiny' : ''}`} aria-hidden="true">
      {list.slice(0, 4).map((a, i) => <Quarter key={i} src={art(a, 'small')} />)}
    </div>
  )
}

/** One mosaic quarter; one that fails to load is the empty-tile fill, not a hole. */
function Quarter({ src }: { src: string | undefined }) {
  const [failed, setFailed] = useState(false)
  return failed || !src ? <span className="q" /> : <img src={src} alt="" loading="lazy" onError={() => setFailed(true)} />
}

/** No artist images: the person-glyph tile. */
export function PersonTile({ size = 72, className = 'person' }: { size?: number; className?: string }) {
  return <div className={className} aria-hidden="true"><Person size={size} /></div>
}
