import { useState, type CSSProperties } from 'react'
import type { Artwork } from '../api/client'
import { art } from '../api/client'
import { Person } from './icons'

/** The iOS outline note (R16NoCover), drawn on no-cover tiles at least 28 px wide (Round W16). */
export function NoCoverNote() {
  return (
    <svg className="no-cover-note" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.5} strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <path d="M9 18V6l10-2v12" /><circle cx="6.5" cy="18" r="2.5" /><circle cx="16.5" cy="16" r="2.5" />
    </svg>
  )
}

/** No cover: the frosted tile with the note. Decorative places (alt "") stay hidden from screen readers. */
export function NoCover({ className = '', decorative, style }: { className?: string; decorative?: boolean; style?: CSSProperties }) {
  const a11y = decorative ? { 'aria-hidden': true } : { role: 'img', 'aria-label': 'No cover' }
  return <div className={`${className} art-tile`.trim()} style={style} {...a11y}><NoCoverNote /></div>
}

/**
 * A cover from a URL (Round W16): the frosted tile while it loads, the image once loaded, and no cover when there's
 * no URL or it fails (error, 404), never the browser's broken image.
 */
export function CoverImage({ src, alt, className = '', style }: { src: string | undefined; alt: string; className?: string; style?: CSSProperties }) {
  const [failed, setFailed] = useState<string | null>(null)
  const [loaded, setLoaded] = useState<string | null>(null)
  if (!src || failed === src) return <NoCover className={className} decorative={!alt} style={style} />
  // The tile's backdrop blur is dropped once the image covers it.
  const cls = `${className}${loaded === src ? '' : ' art-tile'}`.trim()
  return <img className={cls || undefined} style={style} src={src} alt={alt} loading="lazy" decoding="async" onLoad={() => setLoaded(src)} onError={() => setFailed(src)} />
}

export function Cover({ artwork, alt, size = 'medium', className = 'cover' }: { artwork?: Artwork | null; alt: string; size?: 'small' | 'medium' | 'original'; className?: string }) {
  return <CoverImage src={art(artwork, size)} alt={alt} className={className} />
}

/** 2×2 playlist mosaic (iOS rule); fewer than four covers shows the first, none is a single no-cover tile. */
export function Mosaic({ artworks, small, tiny }: { artworks: Artwork[]; small?: boolean; tiny?: boolean }) {
  const srcs = artworks.filter((a) => a.small || a.medium).map((a) => art(a, 'small'))
  return <MosaicOf srcs={srcs} className={`mosaic${small ? ' small' : ''}${tiny ? ' tiny' : ''}`} />
}

/** The mosaic for cover URLs (playlists, the queue). Missing quarters are tiles with square corners. */
export function MosaicOf({ srcs, className }: { srcs: (string | undefined)[]; className: string }) {
  if (srcs.length === 0) return <NoCover className={className} decorative />
  if (srcs.length < 4) {
    return <div className={className} aria-hidden="true" style={{ display: 'block' }}><CoverImage src={srcs[0]} alt="" className="q" style={{ width: '100%', height: '100%' }} /></div>
  }
  return (
    <div className={className} aria-hidden="true">
      {srcs.slice(0, 4).map((s, i) => <CoverImage key={i} src={s} alt="" className="q" />)}
    </div>
  )
}

/** No artist images: the person-glyph tile. */
export function PersonTile({ size = 72, className = 'person' }: { size?: number; className?: string }) {
  return <div className={className} aria-hidden="true"><Person size={size} /></div>
}
