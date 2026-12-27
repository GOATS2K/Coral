import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import { andList } from '../lib/format'
import * as I from './icons'

/** The artist line of a header: one artist is a link, more open the chooser. */
export function ArtistsLine({ artists }: { artists: { id: string; name: string }[] }) {
  const [open, setOpen] = useState(false)
  if (artists.length < 2) return <span className="by">{artists.map((a) => <Link key={a.id} to={`/artists/${a.id}`}>{a.name}</Link>)}</span>
  return (
    <>
      <button className="by link" aria-haspopup="dialog" onClick={() => setOpen(true)}>{andList(artists.map((a) => a.name))}</button>
      {open && <ArtistChooser artists={artists} onClose={() => setOpen(false)} />}
    </>
  )
}

/**
 * Album artist chooser: a centred 400px dialog listing the album's artists. A native modal <dialog>, so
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
