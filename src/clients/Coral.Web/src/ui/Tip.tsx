import { useEffect, useRef, useState, type DragEvent, type FocusEvent, type ReactNode, type SyntheticEvent } from 'react'

/** The title tooltip's look and timing for any element: shows after 500 ms of hover, hides on leave or click. */
export function HoverTip({ label, className, children }: { label: string | null; className?: string; children: ReactNode }) {
  const [shown, setShown] = useState(false)
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined)
  const hide = () => { clearTimeout(timer.current); setShown(false) }
  useEffect(() => () => clearTimeout(timer.current), [])
  return (
    <span className={className} onMouseLeave={hide} onClick={hide}
      onMouseEnter={() => { if (!label) return; clearTimeout(timer.current); timer.current = setTimeout(() => setShown(true), 500) }}>
      {children}
      {label && shown && <span className="tip" aria-hidden="true">{label}</span>}
    </span>
  )
}

/** The name of the rail item under the pointer, beside the rail, when the item doesn't show it: after 500 ms, or at once while tracks are dragged and with keyboard focus. */
export function useRailTip() {
  const [shown, setShown] = useState<{ name: string; y: number } | null>(null)
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined)
  const at = useRef<Element | null>(null)
  const hide = () => { clearTimeout(timer.current); at.current = null; setShown(null) }
  useEffect(() => () => clearTimeout(timer.current), [])
  const show = (rail: HTMLElement, under: EventTarget, delay: number, dragged = false) => {
    const item = (under as Element).closest('a')
    if (item === at.current) return
    hide()
    at.current = item
    const label = item?.lastElementChild as HTMLElement | null
    // A hidden name is 1px wide (index.css)
    const name = item?.dataset.tip ?? item?.getAttribute('aria-label') ?? (label && label.offsetWidth <= 1 ? label.textContent : null)
    if (!item || !name) return
    const box = item.getBoundingClientRect()
    // During a drag at the item's top, clear of the chip under the pointer
    const y = box.top + (dragged ? 0 : box.height / 2) - rail.getBoundingClientRect().top
    timer.current = setTimeout(() => setShown({ name, y }), delay)
  }
  const focused = (rail: HTMLElement) => {
    const item = rail.querySelector('a:focus-visible')
    if (item) show(rail, item, 0)
  }
  return {
    tip: shown && <span className="tip" style={{ top: shown.y }} aria-hidden="true">{shown.name}</span>,
    over: {
      onMouseOver: (e: SyntheticEvent<HTMLElement>) => show(e.currentTarget, e.target, 500),
      onDragOver: (e: SyntheticEvent<HTMLElement>) => show(e.currentTarget, e.target, 0, true),
      onFocus: (e: FocusEvent<HTMLElement>) => focused(e.currentTarget), onBlur: hide,
      onMouseLeave: hide, onDragLeave: (e: DragEvent) => { if (!e.currentTarget.contains(e.relatedTarget as Node | null)) hide() },
      onDrop: hide, onClick: hide,
      // Tab can scroll the list: the focused item keeps its name
      onScrollCapture: (e: SyntheticEvent<HTMLElement>) => { hide(); focused(e.currentTarget) },
    },
  }
}
