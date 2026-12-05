import { NoCoverNote } from './Cover'
import { useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react'

/** Track change on Now playing (iOS R78). With reduced motion everything swaps at once. */
const reduced = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches

/** The cover: the new one fades in over the old one over 240 ms ease-out. */
export function CrossfadeCover({ src, alt, className }: { src: string | undefined; alt: string; className: string }) {
  const [shown, setShown] = useState(src)
  const [under, setUnder] = useState<string | undefined>()
  // A cover loads on the frosted tile; one that's missing or fails to load is no cover (Round W16).
  const [failed, setFailed] = useState<string | null>(null)
  const [loaded, setLoaded] = useState<string | null>(null)
  if (src !== shown) {
    setUnder(reduced() ? undefined : shown)
    setShown(src)
  }
  return (
    <div className={`xfade ${className}`}>
      {under && under !== failed && <img src={under} alt="" aria-hidden="true" />}
      {shown && failed !== shown ? <img key={shown} src={shown} alt={alt} className={`${under ? 'in' : ''}${!under && loaded !== shown ? ' art-tile' : ''}`.trim() || undefined}
          onLoad={() => setLoaded(shown)} onAnimationEnd={() => setUnder(undefined)} onError={() => setFailed(shown)} />
        : <div key="tile" className={`tile art-tile${under ? ' in' : ''}`} role="img" aria-label="No cover" onAnimationEnd={() => setUnder(undefined)}><NoCoverNote /></div>}
    </div>
  )
}

/** Title and artist: the old ones go out in 120 ms, the new ones come in over 180 ms. */
export function TrackSwap({ id, children, className, style }: { id: string | undefined; children: ReactNode; className?: string; style?: React.CSSProperties }) {
  // The last text shown for the current track, kept to fade out once the track changes.
  const last = useRef<{ id: string | undefined; node: ReactNode }>({ id, node: children })
  const [out, setOut] = useState<ReactNode | null>(null)
  const [entering, setEntering] = useState(false)

  useLayoutEffect(() => {
    if (last.current.id === id || reduced()) return
    setOut(last.current.node)
    setEntering(false)
    const t = window.setTimeout(() => { setOut(null); setEntering(true) }, 120)
    return () => window.clearTimeout(t)
  }, [id])
  useEffect(() => { if (out === null) last.current = { id, node: children } })

  const phase = out !== null ? ' swap-out' : entering ? ' swap-in' : ''
  return (
    <div className={`${className ?? ''}${phase}`} style={style} key={out !== null ? 'out' : id} onAnimationEnd={() => setEntering(false)}>
      {out ?? children}
    </div>
  )
}
