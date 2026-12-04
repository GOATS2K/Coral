import { useAtom } from 'jotai'
import { useEffect, useState } from 'react'
import { toastAtom } from '../state/toast'
import { Cover } from './Cover'

/** "Playing next" / "Added to queue" with Undo: 4 seconds, or longer while hovered (Round W4). */
export function ToastHost() {
  const [toast, setToast] = useAtom(toastAtom)
  const [hover, setHover] = useState(false)
  useEffect(() => {
    if (!toast || hover || toast.sticky) return
    const t = setTimeout(() => setToast((cur) => cur?.id === toast.id ? null : cur), 4000)
    return () => clearTimeout(t)
  }, [toast, hover, setToast])
  // Esc dismisses a sticky banner, unless a menu or dialog is open to take it first (README acaf816).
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
      <div className={`toast${toast.detail ? ' banner' : ''}`} role="status" onMouseEnter={() => setHover(true)} onMouseLeave={() => setHover(false)}>
        {toast.artwork !== undefined && <Cover artwork={toast.artwork} alt="" size="small" className="toast-art" />}
        {toast.icon && <span className="toast-icon">{toast.icon}</span>}
        {toast.detail ? <span className="lines">{toast.title !== undefined ? <b className="wrap"><span className="ttl">“{toast.title}”</span> {toast.text}</b> : <b>{toast.text}</b>}<span>{toast.detail}</span></span> : <b>{toast.text}</b>}
        {toast.undo && <button className="undo" onClick={() => { toast.undo?.(); setToast(null) }}>Undo</button>}
        {toast.action && <button className="toast-action" onClick={() => { toast.action?.onClick(); setToast(null) }}>{toast.action.label}</button>}
      </div>
    </div>
  )
}
