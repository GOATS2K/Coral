import { useAtomValue } from 'jotai'
import { useEffect, useState } from 'react'
import { foldersChanged } from '../api/queries'
import { bytes, cancelDownload, currentDownload, declineOffer, downloadLine, probeGpu, restartServer, showGpuStatus, startDownload, useGpu, type GpuDownload, type GpuFile } from '../lib/gpu'
import { userAtom } from '../state/atoms'
import { Dialog } from './Dialog'

/** The files Coral downloads: name and size, what it does, then owner and source. */
export function GpuFileList({ files }: { files: GpuFile[] }) {
  return (
    <ul className="dlg-files">
      {files.map((f) => (
        <li key={f.title}>
          <span className="head"><b>{f.title}</b><span className="num">{bytes(f.bytes)}</span></span>
          <span className="does">{f.does}</span>
          <span className="from">{f.owner} · {f.source}</span>
        </li>
      ))}
    </ul>
  )
}

/** "Files to download", from the offer (after Yes) and from Settings' Download. */
export function GpuFilesDialog({ files, busy, onCancel, onDownload, onDismiss }: {
  files: GpuFile[]; busy?: boolean; onCancel: () => void; onDownload: () => void
  /** Esc and a click outside; Cancel's action when not given. */
  onDismiss?: () => void
}) {
  return (
    <Dialog className="files" title="Files to download" confirm="Download" busy={busy} onCancel={onCancel} onDismiss={onDismiss} onConfirm={onDownload}>
      <p className="dlg-body">Coral downloads these files from their owners.</p>
      <GpuFileList files={files} />
    </Dialog>
  )
}

/** "Downloading: cuBLAS", the file's bar, "42% · 352 MB of 839 MB" and "File 3 of 5". */
export function GpuDownloadProgress({ download: d }: { download: GpuDownload }) {
  return (
    <div className="dlg-progress">
      <p className="item">Downloading: {d.item}</p>
      <div className="bar" role="progressbar" aria-label={`Downloading ${d.item}`} aria-valuemin={0} aria-valuemax={d.totalBytes} aria-valuenow={d.doneBytes}>
        <span style={{ width: `${(100 * d.doneBytes) / Math.max(1, d.totalBytes)}%` }} />
      </div>
      <p className="dlg-body num">{downloadLine(d)}</p>
      <p className="dlg-body num">File {d.index} of {d.count}</p>
    </div>
  )
}

/** No, Cancel and Cancel download are answers: only their buttons give them, never Esc or a click outside. */
const ignore = () => undefined

type Step = 'offer' | 'files' | 'watch' | 'restarting' | 'gone' | 'failed' | 'done'

/** How long Restart waits for Coral to come back before it says to start it again. */
const restartWait = 60_000

/**
 * Asked after a music folder is added, before its scan starts (the add answered gpuOffer). Yes shows the files,
 * Download fetches them with progress, then Coral restarts once and the scan runs on the GPU. No, Cancel or a failed
 * download let the scan run on the CPU, and Coral doesn't ask again.
 */
export function GpuOffer({ downloadBytes, start = 'offer', onClose }: { downloadBytes: number; start?: 'offer' | 'watch'; onClose: () => void }) {
  const [step, setStep] = useState<Step>(start)
  const [busy, setBusy] = useState(false)
  const gpu = useGpu()
  const s = gpu.data

  const run = async (action: () => Promise<unknown>, next?: Step) => {
    setBusy(true)
    try {
      await action()
      if (next) setStep(next)
    } catch (e) {
      console.warn('[gpu]', e)
      // A download that runs or waits for the restart (started elsewhere, or the start's answer was lost) keeps
      // its step. Else the scans run on the CPU, as the failed step says: the server lets them go on No.
      const now = await probeGpu()
      if (now?.state === 'Downloading' || now?.state === 'RestartNeeded') {
        showGpuStatus(now)
        setStep('watch')
        return
      }
      try {
        await declineOffer()
      } catch (e2) {
        console.warn('[gpu] decline after a failure', e2)
      }
      setStep('failed')
    } finally {
      setBusy(false)
    }
  }
  const decline = () => void run(declineOffer).then(onClose)

  // Restart: wait until the server answers again from a new start, else say to start it again.
  useEffect(() => {
    if (step !== 'restarting') return
    let stopped = false
    let sawDown = false
    const started = Date.now()
    const poll = async () => {
      while (!stopped) {
        await new Promise((r) => setTimeout(r, 2000))
        if (stopped) return
        const status = await probeGpu()
        if (!status) sawDown = true
        else if (sawDown || status.state !== 'RestartNeeded') {
          setStep('done')
          return
        }
        if (Date.now() - started > restartWait) {
          setStep('gone')
          return
        }
      }
    }
    void poll()
    return () => { stopped = true }
  }, [step])

  if (step === 'done') {
    queueMicrotask(onClose)
    return null
  }
  if (step === 'offer') {
    return (
      <Dialog title="Use your GPU?" confirm="Yes" cancelLabel="No" busy={busy} onCancel={decline} onDismiss={ignore} onConfirm={() => setStep('files')}>
        <p className="dlg-body">Coral can scan your library faster with your GPU. This needs {bytes(downloadBytes)} of space. Coral must restart once.</p>
      </Dialog>
    )
  }
  if (step === 'files') {
    return <GpuFilesDialog files={s?.files ?? []} busy={busy || !s} onCancel={decline} onDismiss={ignore} onDownload={() => void run(startDownload, 'watch')} />
  }
  if (step === 'restarting' || (step === 'watch' && s?.state === 'RestartNeeded')) {
    const restarting = step === 'restarting'
    return (
      <Dialog title="Restart Coral" confirm="Restart" single="confirm" busy={restarting || busy} onCancel={() => undefined}
        onConfirm={() => void run(restartServer, 'restarting')}>
        <p className="dlg-body">{restarting ? 'Coral is restarting. The scan starts after that.' : 'The download is done. Restart Coral to start the scan.'}</p>
      </Dialog>
    )
  }
  if (step === 'gone') {
    return (
      <Dialog title="Restart Coral" confirm="OK" single="confirm" onCancel={onClose} onConfirm={onClose}>
        <p className="dlg-body">Start Coral again to finish.</p>
      </Dialog>
    )
  }
  if (step === 'failed' || s?.state === 'Failed') {
    return (
      <Dialog title="Download failed" confirm="OK" single="confirm" onCancel={onClose} onConfirm={onClose}>
        <p className="dlg-body">Coral scans your library on the CPU.</p>
      </Dialog>
    )
  }
  // Cancelled from Settings meanwhile: the server let the scan run.
  if (s && s.state !== 'Downloading') {
    queueMicrotask(onClose)
    return null
  }
  const d = s && currentDownload(s)
  return (
    <Dialog className="files" title="GPU" single="cancel" onDismiss={ignore}
      onCancel={() => void run(async () => { await cancelDownload(); await declineOffer() }).then(onClose)}>
      {d && <GpuDownloadProgress download={d} />}
    </Dialog>
  )
}

/**
 * In the signed-in app, for admins: while folders' scans wait for the GPU answer (heldScans), the offer shows, also
 * after the page was closed or reloaded with it open. A download that is running or waits for the restart shows its
 * step. Closed by hand, it stays closed on this page until no scan waits.
 */
export function HeldScanOffer() {
  const admin = useAtomValue(userAtom)?.role === 'Admin'
  const gpu = useGpu(admin)
  // The step it opened at; once open it stays until closed (a failure releases the scans and still says so).
  const [open, setOpen] = useState<'offer' | 'watch' | null>(null)
  const [closed, setClosed] = useState(false)
  const s = gpu.data
  const held = !!s && s.heldScans > 0
  if (closed && s && !held) setClosed(false)
  if (admin && !open && !closed && s && held) {
    const start = s.state === 'Available' ? 'offer' : s.state === 'Downloading' || s.state === 'RestartNeeded' ? 'watch' : null
    if (start) setOpen(start)
  }
  if (!admin || !open || !s) return null
  return <GpuOffer downloadBytes={s.downloadBytes} start={open} onClose={() => { setOpen(null); setClosed(true); void foldersChanged() }} />
}
