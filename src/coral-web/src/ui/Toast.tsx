import { useAtom } from 'jotai'
import { useEffect, useState } from 'react'
import { toastAtom } from '../state/toast'
import { Cover } from './Cover'

/** "Playing next" / "Added to queue" with Undo: 4 seconds, or longer while hovered (Round W4). */
export function ToastHost() {
  const [toast, setToast] = useAtom(toastAtom)
  const [hover, setHover] = useState(false)
  useEffect(() => {
    if (!toast || hover) return
    const t = setTimeout(() => setToast((cur) => cur?.id === toast.id ? null : cur), 4000)
    return () => clearTimeout(t)
  }, [toast, hover, setToast])
  if (!toast) return null
  return (
    <div className="toast-lane">
      <div className="toast" role="status" onMouseEnter={() => setHover(true)} onMouseLeave={() => setHover(false)}>
        {toast.artwork !== undefined && <Cover artwork={toast.artwork} alt="" size="small" className="toast-art" />}
        <b>{toast.text}</b>
        {toast.undo && <button className="undo" onClick={() => { toast.undo?.(); setToast(null) }}>Undo</button>}
      </div>
    </div>
  )
}
