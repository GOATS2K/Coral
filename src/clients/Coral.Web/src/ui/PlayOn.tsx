import { useAtomValue } from 'jotai'
import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import * as engine from '../player/engine'
import { transfer } from '../remote/hub'
import { volumeAtom } from '../state/atoms'
import { devicesAtom, meAtom, playingOnAtom, remoteAtom, transferFailedAtom, transferringAtom } from '../state/remote'
import * as I from './icons'
import { Slider } from './Slider'
import { Spinner } from './States'

/**
 * Play on: the player bar's control and its device menu.
 * At rest a 36px icon button; while another device plays, a pill with that device's glyph and name in accent.
 */
export function PlayOnButton({ large }: { large?: boolean }) {
  const playingOn = useAtomValue(playingOnAtom)
  const [open, setOpen] = useState<DOMRect | null>(null)
  const ref = useRef<HTMLButtonElement>(null)
  const toggle = () => setOpen(open ? null : ref.current?.getBoundingClientRect() ?? null)
  const close = useCallback((refocus: boolean) => { setOpen(null); if (refocus) ref.current?.focus() }, [])
  // A failed transfer closes the menu before its banner shows.
  const failed = useAtomValue(transferFailedAtom)
  const [seenFailed, setSeenFailed] = useState(failed)
  if (failed !== seenFailed) { setSeenFailed(failed); setOpen(null) }
  return (
    <>
      {playingOn ? (
        <button ref={ref} className="playon-pill" aria-label={`Play on, playing on ${playingOn.name}`} aria-haspopup="menu" aria-expanded={!!open} onClick={toggle}>
          <I.DeviceGlyph kind={playingOn.kind} size={16} /><span>{playingOn.name}</span>
        </button>
      ) : (
        <button ref={ref} className={`ib ${large ? 'lg' : 'dim'}`} aria-label="Play on" aria-haspopup="menu" aria-expanded={!!open} onClick={toggle}>
          <I.PlayOn size={large ? 22 : 20} />
        </button>
      )}
      {/* In a portal at the shell (which carries the playing colours): the player bar's backdrop filter
          would otherwise be the containing block of the fixed menu. */}
      {open && createPortal(<PlayOnMenu anchor={open} onClose={close} />, document.getElementById('shell') ?? document.body)}
    </>
  )
}

function PlayOnMenu({ anchor, onClose }: { anchor: DOMRect; onClose: (refocus: boolean) => void }) {
  const devices = useAtomValue(devicesAtom)
  const me = useAtomValue(meAtom)
  const remote = useAtomValue(remoteAtom)
  const playingOn = useAtomValue(playingOnAtom)
  const transferring = useAtomValue(transferringAtom)
  const volume = useAtomValue(volumeAtom)
  const panel = useRef<HTMLDivElement>(null)
  const [place, setPlace] = useState<{ left: number; top: number } | null>(null)
  // Touch layouts (narrow) use a bottom sheet instead of the anchored panel, as on iOS.
  const [sheet] = useState(() => window.matchMedia('(max-width: 767px)').matches)
  // The player bar has its own volume slider from 1024 wide. Below that, the menu shows it under the active device.
  const [barHasVolume] = useState(() => window.matchMedia('(min-width: 1024px)').matches)

  const self = devices.find((d) => d.id === me)
  // Online devices only: this device first, then the active one, then the rest by last active, newest first.
  const recent = (d: (typeof devices)[number]) => (d.lastActiveAt ? Date.parse(d.lastActiveAt) : 0)
  const others = devices.filter((d) => d.id !== me && d.canPlay && d.isOnline).sort((a, b) =>
    Number(b.id === playingOn?.id) - Number(a.id === playingOn?.id) || recent(b) - recent(a))
  // This browser is active while it plays here (in any of its tabs), or nothing plays elsewhere.
  const selfActive = !playingOn && !(remote && !self?.isActive)
  const rows = [
    { id: me ?? 'me', name: 'This browser', kind: 'Web' as const, active: selfActive, volume: true },
    ...others.map((d) => ({ id: d.id, name: d.name, kind: d.kind, active: playingOn?.id === d.id, volume: d.supportsVolume })),
  ]

  // Right-aligned to the control, 8px above it (the player bar) or below it (Now playing's top bar).
  // Placed again whenever its height changes (devices arriving, the volume row).
  useLayoutEffect(() => {
    const el = panel.current
    if (!el || sheet) return
    const placeIt = () => {
      const h = el.offsetHeight
      const left = Math.max(8, Math.min(anchor.right - 280, window.innerWidth - 288))
      const top = anchor.top > window.innerHeight / 2 ? anchor.top - 8 - h : anchor.bottom + 8
      setPlace({ left, top: Math.max(8, top) })
    }
    placeIt()
    const ro = new ResizeObserver(placeIt)
    ro.observe(el)
    return () => ro.disconnect()
  }, [anchor, sheet])

  useEffect(() => {
    panel.current?.querySelector<HTMLButtonElement>('button.dev')?.focus({ preventScroll: true })
    const away = (e: PointerEvent) => { if (!panel.current?.contains(e.target as Node)) onClose(false) }
    const resize = () => onClose(false)
    // Esc closes it even when focus has left the menu.
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(true) }
    window.addEventListener('pointerdown', away, true)
    window.addEventListener('resize', resize)
    window.addEventListener('keydown', esc)
    return () => {
      window.removeEventListener('keydown', esc)
      window.removeEventListener('pointerdown', away, true)
      window.removeEventListener('resize', resize)
    }
  }, [onClose])

  const onKey = (e: React.KeyboardEvent) => {
    const list = Array.from(panel.current?.querySelectorAll<HTMLElement>('button.dev, .slider') ?? [])
    const at = list.indexOf(document.activeElement as HTMLElement)
    if (e.key === 'Escape' || e.key === 'Tab') { e.preventDefault(); onClose(true) }
    else if (e.key === 'ArrowDown' && !(document.activeElement as HTMLElement).classList.contains('slider')) { e.preventDefault(); list[(at + 1) % list.length]?.focus() }
    else if (e.key === 'ArrowUp' && !(document.activeElement as HTMLElement).classList.contains('slider')) { e.preventDefault(); list[(at - 1 + list.length) % list.length]?.focus() }
  }

  const menu = (
    <div ref={panel} className={`playon-menu${sheet ? ' sheet' : ''}`} role="menu" aria-label="Play on" onKeyDown={onKey}
      style={sheet ? undefined : place ?? { left: -9999, top: 0, visibility: 'hidden' }}>
      {sheet && <div className="grabber" aria-hidden="true" />}
      {rows.map((r, i) => (
        <div key={r.id}>
          <button className={`dev${r.active ? ' active' : ''}`} role="menuitemradio" aria-checked={r.active}
            onClick={() => { if (!r.active && me) transfer(r.id); onClose(true) }}>
            <span className="g"><I.DeviceGlyph kind={r.kind} /></span>
            <span className="name">{r.name}</span>
            <span className="end">
              {transferring === r.id ? <Spinner label={`Connecting to ${r.name}`} /> : r.active ? <I.Check size={18} /> : null}
            </span>
          </button>
          {r.active && r.volume && !barHasVolume && (
            <div className="vol-row">
              <I.Speaker size={16} />
              <Slider live value={volume} max={1} onChange={engine.setVolume} label={`Volume on ${r.name}`} valueText={`${Math.round(volume * 100)}%`} />
            </div>
          )}
          {/* Alone, as on iOS: the menu separator, then the hint. */}
          {i === 0 && others.length === 0 && <><div role="separator" className="sep" /><p className="hint">Open Coral on another device to play there.</p></>}
        </div>
      ))}
    </div>
  )
  return sheet ? <><div className="playon-scrim" aria-hidden="true" />{menu}</> : menu
}
