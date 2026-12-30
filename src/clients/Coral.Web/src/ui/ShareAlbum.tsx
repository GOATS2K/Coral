import { useAtom } from 'jotai'
import { useState } from 'react'
import type { SimpleAlbum } from '../api/client'
import { sharesAtom, sharingAtom, type Share } from '../state/share'
import { showToast } from '../state/toast'
import { Dialog } from './Dialog'

const ends: { label: string; days: number | null }[] = [{ label: 'Never', days: null }, { label: '7 days', days: 7 }, { label: '30 days', days: 30 }]

export function ShareAlbumDialog() {
  const [album, setAlbum] = useAtom(sharingAtom)
  return album && <ShareAlbum key={album.id} album={album} onClose={() => setAlbum(null)} />
}

function ShareAlbum({ album, onClose }: { album: SimpleAlbum; onClose: () => void }) {
  const [shares, setShares] = useAtom(sharesAtom)
  const shared = shares[album.id]
  const [share, setShare] = useState<Share>(() => shared ?? { downloads: false, days: null, createdAt: Date.now() })
  const link = `${location.origin}/share/${album.id}`
  // A link that is out there follows each change at once
  const change = (next: Share) => {
    setShare(next)
    if (shared) setShares({ ...shares, [album.id]: next })
  }
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(link)
    } catch (e) {
      console.warn('[share] copy', e)
      showToast({ text: 'Couldn’t copy the link.' })
      return
    }
    setShares({ ...shares, [album.id]: share })
    showToast({ text: 'Link copied', artwork: album.artworks })
    onClose()
  }
  const stop = () => {
    const rest = { ...shares }
    delete rest[album.id]
    setShares(rest)
    showToast({ text: 'Link turned off', artwork: album.artworks })
    onClose()
  }
  return (
    <Dialog title="Share album" className="share" confirm="Copy link" onCancel={onClose} onConfirm={() => void copy()}
      aside={shared && <button type="button" className="share-stop" onClick={stop}>Turn off link</button>}>
      <p className="dlg-body">Anyone with the link can play {album.name}. The link always has the newest version.</p>
      <div className="share-row"><span>Allow downloads</span>
        <button type="button" role="switch" className="switch" aria-checked={share.downloads} aria-label="Allow downloads" onClick={() => change({ ...share, downloads: !share.downloads })} /></div>
      <div className="share-row"><span>Link ends</span>
        <div role="group" aria-label="Link ends" className="segmented">
          {ends.map((e) => <button key={e.label} type="button" aria-pressed={share.days === e.days} onClick={() => change({ ...share, days: e.days, createdAt: Date.now() })}>{e.label}</button>)}
        </div></div>
    </Dialog>
  )
}
