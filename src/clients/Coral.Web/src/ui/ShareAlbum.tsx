import { useAtom } from 'jotai'
import { useState } from 'react'
import type { SimpleAlbum } from '../api/client'
import { changeLink, copyLink, createAndCopy, disableLink, sharingAtom, useSharedLinks, type ShareSettings } from '../state/share'
import { Dialog } from './Dialog'

const ends: { label: string; days: number | null }[] = [{ label: 'Never', days: null }, { label: '7 days', days: 7 }, { label: '30 days', days: 30 }]

export function ShareAlbumDialog() {
  const [album, setAlbum] = useAtom(sharingAtom)
  return album && <ShareAlbum key={album.id} album={album} onClose={() => setAlbum(null)} />
}

function ShareAlbum({ album, onClose }: { album: SimpleAlbum; onClose: () => void }) {
  const links = useSharedLinks()
  const link = links.data?.find((l) => l.album.id === album.id)
  // What was picked here, until the link has it
  const [picked, setPicked] = useState<ShareSettings | null>(null)
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const settings: ShareSettings = picked ?? { downloads: link?.downloads ?? false, days: link?.days ?? null }
  // Until the links are here, a new one could change the settings of one that is out there
  const loading = !links.data

  const change = async (next: ShareSettings) => {
    setPicked(next)
    setError(undefined)
    if (!link) return
    setBusy(true)
    try {
      await changeLink(link, next)
    } catch (e) {
      console.warn('[share] change', e)
      setError('Couldn’t save the link.')
    }
    setPicked(null)
    setBusy(false)
  }
  const copy = async () => {
    setBusy(true)
    setError(undefined)
    if (await (link ? copyLink(link, setError) : createAndCopy(album, settings, setError))) onClose()
    else setBusy(false)
  }
  return (
    <Dialog title="Share album" className="share" confirm="Copy link" confirmDisabled={loading} busy={busy} onCancel={onClose} onConfirm={() => void copy()}
      aside={link && <button type="button" className="share-stop" onClick={() => { void disableLink(link); onClose() }}>Disable link</button>}>
      <p className="dlg-body">Anyone with the link can play {album.name}. The link always has the newest version.</p>
      <div className="share-row"><span>Allow downloads</span>
        <button type="button" role="switch" className="switch" aria-checked={settings.downloads} aria-label="Allow downloads" disabled={loading || busy}
          onClick={() => void change({ ...settings, downloads: !settings.downloads })} /></div>
      <div className="share-row"><span>Link ends</span>
        <div role="group" aria-label="Link ends" className="segmented">
          {ends.map((e) => <button key={e.label} type="button" aria-pressed={settings.days === e.days} disabled={loading || busy} onClick={() => void change({ ...settings, days: e.days })}>{e.label}</button>)}
        </div></div>
      {(error ?? links.error) && <p className="dlg-note error" role="alert">{error ?? links.error}</p>}
    </Dialog>
  )
}
