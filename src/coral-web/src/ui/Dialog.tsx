import { useEffect, useRef, type ReactNode } from 'react'

/**
 * The shared dialog (Round W5): 420px, r16, title 22/700, body, pill buttons on the right. A native modal <dialog>,
 * so focus is trapped and Esc cancels; Enter confirms through the form. Focus goes to the field, or to Cancel.
 */
export function Dialog({ title, children, onCancel, onConfirm, confirm, confirmDisabled, destructive, accent, busy }: {
  title: string; children?: ReactNode; onCancel: () => void; onConfirm: () => void
  confirm: string; confirmDisabled?: boolean; destructive?: boolean; accent?: boolean; busy?: boolean
}) {
  const ref = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    const d = ref.current
    if (!d || d.open) return
    d.showModal()
    const field = d.querySelector<HTMLInputElement>('input')
    if (field) { field.focus(); field.select() } else d.querySelector<HTMLButtonElement>('.dlg-cancel')?.focus()
  }, [])
  return (
    <dialog ref={ref} className="dlg" aria-labelledby="dlg-title" onCancel={(e) => { e.preventDefault(); onCancel() }}
      onClick={(e) => { if (e.target === e.currentTarget) onCancel() }}>
      <form method="dialog" onSubmit={(e) => { e.preventDefault(); if (!confirmDisabled && !busy) onConfirm() }}>
        <h2 id="dlg-title">{title}</h2>
        {children}
        <div className="dlg-buttons">
          <button type="button" className="pill text dlg-cancel" onClick={onCancel}>Cancel</button>
          <button type="submit" className={`pill text ${destructive ? 'danger' : accent ? 'accent' : 'primary'}`} disabled={confirmDisabled || busy}>{confirm}</button>
        </div>
      </form>
    </dialog>
  )
}
