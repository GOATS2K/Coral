import { useEffect, useRef, useState, type ReactNode } from 'react'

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
