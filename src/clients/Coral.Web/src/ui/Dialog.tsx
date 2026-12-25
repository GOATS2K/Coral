import { useEffect, useEffectEvent, useId, useRef, type ReactNode } from 'react'
import { Close } from './icons'

/** The open dialogs, the top one last: Esc is for that one. */
const openDialogs: HTMLDialogElement[] = []

/**
 * The shared dialog: 420px, r16, title 22/700, body, pill buttons on the right. A native modal <dialog>,
 * so focus is trapped; Esc cancels, and Enter confirms through the form. Focus goes to the field, or to Cancel.
 */
export function Dialog({ title, children, onCancel, onConfirm, confirm, confirmDisabled, destructive, busy, step, onBack, aside, className, onClose, single, cancelLabel, onDismiss }: {
  title: string; children?: ReactNode; onCancel: () => void; onConfirm?: () => void
  confirm?: string; confirmDisabled?: boolean; destructive?: boolean; busy?: boolean
  /** Wizards: "Step N of 3" above the title, Back in place of Cancel (Esc still cancels), and a note left of the buttons. */
  step?: string; onBack?: () => void; aside?: ReactNode; className?: string
  /** Information dialogs: a close X at the top right and no button row. Esc and a click outside close it too. */
  onClose?: () => void
  /** One button: the confirm button alone (single="confirm") or Cancel alone (single="cancel"). */
  single?: 'confirm' | 'cancel'
  /** The Cancel button's label, for example "No". */
  cancelLabel?: string
  /** Esc and a click outside; onCancel when not given. Pass () => undefined when Cancel is an answer only its button gives. */
  onDismiss?: () => void
}) {
  const dismiss = onDismiss ?? onCancel
  const ref = useRef<HTMLDialogElement>(null)
  // Its own id: a question can open over another dialog
  const titleId = useId()
  // Only a press that starts on the backdrop closes: a text selection that ends there does not.
  const pressedOutside = useRef(false)
  // Esc as a key, before the browser's own handling: the browser closes the dialog on a second Esc, whatever the first
  // one's cancel event said. On the document, since the focus is on the page while the pressed button is disabled.
  const escape = useEffectEvent((e: KeyboardEvent) => {
    if (e.key !== 'Escape' || e.defaultPrevented || e.isComposing || ref.current !== openDialogs.at(-1)) return
    e.preventDefault()
    e.stopImmediatePropagation()
    dismiss()
  })
  useEffect(() => {
    const d = ref.current
    if (!d) return
    const onKey = (e: KeyboardEvent) => escape(e)
    openDialogs.push(d)
    document.addEventListener('keydown', onKey)
    return () => {
      openDialogs.splice(openDialogs.indexOf(d), 1)
      document.removeEventListener('keydown', onKey)
    }
  }, [])
  useEffect(() => {
    const d = ref.current
    if (!d || d.open) return
    d.showModal()
    const field = d.querySelector<HTMLInputElement>('input:not([data-no-focus])')
    if (field) { field.focus(); field.select() } else d.querySelector<HTMLButtonElement>('.dlg-cancel, .dlg-close')?.focus()
  }, [])
  return (
    <dialog ref={ref} className={`dlg${className ? ` ${className}` : ''}`} aria-labelledby={titleId}
      // A file picker's Cancel bubbles up from its input: only the dialog's own closes it.
      onCancel={(e) => { if (e.target === e.currentTarget) { e.preventDefault(); dismiss() } }}
      // The browser closed it (Back on Android): it stays open until the page takes it away.
      onClose={() => ref.current?.showModal()}
      onPointerDown={(e) => {
        // The dialog's own padding has the dialog as its target too, so the place decides.
        const box = e.currentTarget.getBoundingClientRect()
        pressedOutside.current = e.clientX < box.left || e.clientX > box.right || e.clientY < box.top || e.clientY > box.bottom
      }}
      onClick={(e) => { if (e.target === e.currentTarget && pressedOutside.current) dismiss() }}>
      <form method="dialog" onSubmit={(e) => { e.preventDefault(); if (!confirmDisabled && !busy) onConfirm?.() }}>
        {step && <p className="dlg-step">{step}</p>}
        {onClose ? (
          <div className="dlg-head">
            <h2 id={titleId}>{title}</h2>
            <button type="button" className="ib glass dlg-close" aria-label="Close" onClick={onClose}><Close size={16} /></button>
          </div>
        ) : <h2 id={titleId}>{title}</h2>}
        {children}
        {!onClose && <div className="dlg-buttons">
          {aside && <span className="dlg-aside">{aside}</span>}
          {single !== 'confirm' && <button type="button" className="pill text dlg-cancel" onClick={onBack ?? onCancel}>{onBack ? 'Back' : (cancelLabel ?? 'Cancel')}</button>}
          {single !== 'cancel' && <button type="submit" className={`pill text ${destructive ? 'danger' : 'accent'}`} disabled={confirmDisabled || busy}>{confirm}</button>}
        </div>}
      </form>
    </dialog>
  )
}
