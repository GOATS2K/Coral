import { useAtom, type PrimitiveAtom } from 'jotai'
import { useEffect, useLayoutEffect, useRef, type KeyboardEvent, type PointerEvent } from 'react'
import { contentMin, fit, keyStep, savedWidth, step, type Limits } from '../lib/barWidths'
import { fitYearsAgain } from '../lib/fitYears'

type Drag = { x: number; from: number; to: number; room: number; frame: number }

type Props = {
  side: 'left' | 'right'
  atom: PrimitiveAtom<number>
  limits: Limits
  label: string
}

const resizing = (on: boolean) => document.body.classList.toggle('resizing', on)

/**
 * A bar's edge that can be dragged. A double-click puts it back; the arrow keys move it.
 *
 * While it is dragged, the width goes straight to the page and not through React: a new render of the whole page for
 * each movement takes 100 ms with many covers. The atom, which is saved, gets the last one.
 */
export function Edge({ side, atom, limits, label }: Props) {
  const [saved, setSaved] = useAtom(atom)
  const width = savedWidth(saved, limits)
  const edge = useRef<HTMLDivElement>(null)
  const drag = useRef<Drag | null>(null)
  const sign = side === 'left' ? 1 : -1

  const show = (to: number) => {
    const app = edge.current?.parentElement
    app?.style.setProperty(side === 'left' ? '--side-user' : '--np-user', `${to}px`)
    if (limits.snap) app?.toggleAttribute('data-rail', to === limits.snap)
  }
  // A render during a drag (the next track starts) keeps the dragged width.
  useLayoutEffect(() => show(drag.current?.to ?? width))
  // Up next can close during a drag. The edge then goes without an end.
  useEffect(() => () => {
    if (drag.current) cancelAnimationFrame(drag.current.frame)
    resizing(false)
  }, [])

  /** While the sidebar is dragged, Up next holds the width it shows. It takes its chosen one again at the end. */
  const holdUpNext = (on: boolean) => {
    const app = edge.current?.parentElement
    const upNext = app?.querySelector<HTMLElement>('.np')
    if (on && side === 'left' && upNext) app?.style.setProperty('--np-held', `${upNext.offsetWidth}px`)
    else app?.style.removeProperty('--np-held')
  }

  /** The width that shows, which is under the saved one where the window has no room, and the most it can take. */
  const measure = () => {
    const app = edge.current?.parentElement
    const bar = app?.querySelector<HTMLElement>(side === 'right' ? '.np' : width === limits.snap ? '.rail' : '.sidebar')
    const content = app?.querySelector<HTMLElement>('.content')
    const shown = bar?.offsetWidth ?? width
    return { shown, room: shown + (content?.offsetWidth ?? contentMin) - contentMin }
  }

  const start = (e: PointerEvent<HTMLDivElement>) => {
    if (e.button) return
    e.preventDefault()
    e.currentTarget.setPointerCapture(e.pointerId)
    const { shown, room } = measure()
    drag.current = { x: e.clientX, from: shown, to: width, room, frame: 0 }
    holdUpNext(true)
    resizing(true)
  }

  const move = (e: PointerEvent<HTMLDivElement>) => {
    const d = drag.current
    if (!d) return
    const to = fit(d.from + sign * (e.clientX - d.x), limits, d.room)
    // Not moved from what shows: a saved width the window has no room for stays.
    d.to = to === d.from ? width : to
    d.frame ||= requestAnimationFrame(() => {
      d.frame = 0
      show(d.to)
    })
  }

  const end = () => {
    const d = drag.current
    if (!d) return
    cancelAnimationFrame(d.frame)
    drag.current = null
    holdUpNext(false)
    resizing(false)
    show(d.to)
    if (d.to !== width) setSaved(d.to)
    fitYearsAgain()
  }

  const key = (e: KeyboardEvent) => {
    if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return
    // Alt+Left (⌘Left on macOS) is the browser's Back.
    if (e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return
    e.preventDefault()
    const by = (e.key === 'ArrowRight' ? keyStep : -keyStep) * sign
    const { shown, room } = measure()
    const to = step(shown, by, limits, room)
    if (to !== shown) setSaved(to)
  }

  return (
    <div
      ref={edge}
      className={`edge ${side}`}
      role="separator"
      aria-orientation="vertical"
      aria-label={label}
      aria-valuemin={limits.snap ?? limits.min}
      aria-valuemax={limits.max}
      aria-valuenow={width}
      tabIndex={0}
      onPointerDown={start}
      onPointerMove={move}
      onLostPointerCapture={end}
      onDoubleClick={() => setSaved(limits.normal)}
      onKeyDown={key}
    />
  )
}
