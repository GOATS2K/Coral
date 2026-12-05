import { useEffect, useRef } from 'react'
import { Link } from 'react-router'
import * as I from './icons'

/**
 * Album artist chooser (Round W4): a centred 400px dialog listing the album's artists. A native modal <dialog>, so
 * focus is trapped and Esc closes it; a click on the scrim closes it too.
 */
export function ArtistChooser({ artists, onClose }: { artists: { id: string; name: string }[]; onClose: () => void }) {
  const ref = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    const d = ref.current
    if (d && !d.open) d.showModal()
  }, [])
  return (
    <dialog ref={ref} className="chooser" aria-labelledby="chooser-title" onClose={onClose} onCancel={onClose}
      onClick={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div className="chooser-body">
        <div className="chooser-head">
          <h2 id="chooser-title">Artists</h2>
          <button className="ib" aria-label="Close" onClick={onClose}><I.Close size={16} /></button>
        </div>
        {artists.map((a) => (
          <Link key={a.id} to={`/artists/${a.id}`} className="chooser-row" onClick={onClose}>
            <span className="person" aria-hidden="true"><I.Person size={18} /></span>
            <span className="name">{a.name}</span>
            <I.Chevron size={18} />
          </Link>
        ))}
      </div>
    </dialog>
  )
}
