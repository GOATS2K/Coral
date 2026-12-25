import { useAtom } from 'jotai'
import { useEffect, useState } from 'react'
import { toastAtom } from '../state/toast'
import { Cover } from './Cover'

/**
 * Toasts: 8 s with Undo, 4 s without. Held while hovered or while its button has
 * keyboard focus; the full time starts again when the pointer or focus leaves.
 */
export function ToastHost() {
  const [toast, setToast] = useAtom(toastAtom)
  // Held state belongs to the toast on screen: when it closes (Undo, Esc, timer) its pointer and focus go with it,
  // so the next toast starts its own timer.
  const [held, setHeld] = useState<{ id: number; hover: boolean; focus: boolean } | null>(null)
  const hover = !!toast && held?.id === toast.id && held.hover
  const focus = !!toast && held?.id === toast.id && held.focus
  const hold = (patch: { hover?: boolean; focus?: boolean }) => {
    if (toast) setHeld((h) => ({ id: toast.id, hover: false, focus: false, ...(h?.id === toast.id ? h : {}), ...patch }))
  }
  useEffect(() => {
    if (!toast || hover || focus || toast.sticky) return
    const t = setTimeout(() => setToast((cur) => cur?.id === toast.id ? null : cur), toast.undo ? 8000 : 4000)
    return () => clearTimeout(t)
  }, [toast, hover, focus, setToast])
  // Esc dismisses a sticky banner, unless a menu or dialog is open to take it first.
  useEffect(() => {
    if (!toast?.sticky) return
    const esc = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || document.querySelector('.playon-menu, .ctx-menu, dialog[open]')) return
      setToast((cur) => cur?.id === toast.id ? null : cur)
    }
    // Capture: runs before the menu's own Esc handler removes it.
    window.addEventListener('keydown', esc, true)
    return () => window.removeEventListener('keydown', esc, true)
  }, [toast, setToast])
  if (!toast) return null
  return (
    <div className="toast-lane">
      <div className={`toast${toast.detail ? ' banner' : ''}`} role="status" onMouseEnter={() => hold({ hover: true })} onMouseLeave={() => hold({ hover: false })}
        onFocus={() => hold({ focus: true })} onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget)) hold({ focus: false }) }}>
        {toast.artwork !== undefined && <Cover artwork={toast.artwork} alt="" size="small" className="toast-art" />}
        {toast.icon && <span className="toast-icon">{toast.icon}</span>}
        {toast.detail ? <span className="lines">{toast.title !== undefined ? <b className="wrap"><span className="ttl">“{toast.title}”</span> {toast.text}</b> : <b>{toast.text}</b>}<span>{toast.detail}</span></span> : toast.progress !== undefined
          ? <span className="saving"><b>{toast.text}</b><span className="bar" role="progressbar" aria-label={toast.text} aria-valuenow={Math.round(toast.progress * 100)}><span style={{ width: `${toast.progress * 100}%` }} /></span></span>
          : <b>{toast.text}</b>}
        {toast.undo && <button className="undo" onClick={() => { toast.undo?.(); setToast(null) }}>Undo</button>}
        {toast.action && <button className="toast-action" onClick={() => { toast.action?.onClick(); setToast(null) }}>{toast.action.label}</button>}
      </div>
    </div>
  )
}
