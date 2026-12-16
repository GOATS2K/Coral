import { useAtom } from 'jotai'
import { useState } from 'react'
import { useLocation, useNavigate } from 'react-router'
import { api, get } from '../api/client'
import { playlistChanged, playlistDeleted } from '../api/queries'
import { artworkOf } from '../lib/menus'
import { dialogAtom } from '../state/dialog'
import { showToast } from '../state/toast'
import { Mosaic } from './Cover'
import { Dialog } from './Dialog'
import * as I from './icons'

/** New playlist, Rename and Delete. */
export function PlaylistDialogs() {
  const [d, setD] = useAtom(dialogAtom)
  const [name, setName] = useState('')
  const [busy, setBusy] = useState(false)
  const [shown, setShown] = useState<typeof d>(null)
  const navigate = useNavigate()
  const location = useLocation()
  if (d !== shown) {
    setShown(d)
    setName(d?.kind === 'rename' ? d.playlist.name : '')
    setBusy(false)
  }
  if (!d) return null
  const close = () => setD(null)
  const run = async (work: () => Promise<void>) => {
    setBusy(true)
    try {
      await work()
      close()
    } catch (e) {
      console.warn('[playlist] dialog', e)
      setBusy(false)
    }
  }

  if (d.kind === 'delete') {
    const { id, name: n } = d.playlist
    return (
      <Dialog title={`Delete ${n}?`} confirm="Delete playlist" destructive busy={busy} onCancel={close}
        onConfirm={() => void run(async () => {
          await get(api.DELETE('/api/playlists/{playlistId}', { params: { path: { playlistId: id } } }))
          // Leave its page first: a refresh of the open page would ask for the deleted playlist.
          if (location.pathname === `/playlists/${id}`) void navigate('/playlists', { replace: true })
          await playlistDeleted(id)
        })}>
        <p className="dlg-body">Deletes {n} on every device. The tracks stay in your library.</p>
      </Dialog>
    )
  }

  const trimmed = name.trim()
  const field = (
    <div className="dlg-row">
      {d.kind === 'rename' ? <div className="dlg-tile"><Mosaic artworks={d.playlist.artworks} /></div> : <div className="dlg-tile"><I.Note size={28} /></div>}
      <input className="field" aria-label="Playlist name" placeholder="Playlist name" value={name} onChange={(e) => setName(e.target.value)} />
    </div>
  )
  if (d.kind === 'rename') {
    return (
      <Dialog title="Rename playlist" confirm="Save" confirmDisabled={!trimmed} busy={busy} onCancel={close}
        onConfirm={() => void run(async () => {
          await get(api.PATCH('/api/playlists/{playlistId}', { params: { path: { playlistId: d.playlist.id } }, body: { name: trimmed } }))
          await playlistChanged()
        })}>{field}</Dialog>
    )
  }
  return (
    <Dialog title="New playlist" confirm="Create" confirmDisabled={!trimmed} busy={busy} onCancel={close}
      onConfirm={() => void run(async () => {
        const tracks = d.tracks ? await d.tracks() : undefined
        const p = await get(api.POST('/api/playlists', { body: { name: trimmed, trackIds: tracks?.map((t) => t.id) } }))
        await playlistChanged()
        if (tracks) showToast({ text: `Added to ${trimmed}`, artwork: tracks[0] ? artworkOf(tracks[0]) : undefined })
        if (d.openAfter) void navigate(`/playlists/${p.id}`)
      })}>{field}</Dialog>
  )
}
