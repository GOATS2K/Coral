import { bytes, downloadLine, type GpuDownload, type GpuFile, type GpuOfferStep } from '../lib/gpu'
import { Dialog } from './Dialog'

/** The files Coral downloads: name and size, what it does, then owner and source. */
export function GpuFileList({ files }: { files: GpuFile[] }) {
  return (
    <ul className="dlg-files">
      {files.map((f) => (
        <li key={f.name}>
          <span className="head"><b>{f.name}</b><span className="num">{bytes(f.bytes)}</span></span>
          <span className="does">{f.does}</span>
          <span className="from">{f.owner} · {f.source}</span>
        </li>
      ))}
    </ul>
  )
}

/** "Downloading: cuBLAS", the file's bar, "42% · 352 MB of 839 MB" and "File 3 of 5". */
export function GpuDownloadProgress({ download: d }: { download: GpuDownload }) {
  return (
    <div className="dlg-progress">
      <p className="item">Downloading: {d.item}</p>
      <div className="bar" role="progressbar" aria-label={`Downloading ${d.item}`} aria-valuemin={0} aria-valuemax={d.totalBytes} aria-valuenow={d.doneBytes}>
        <span style={{ width: `${(100 * d.doneBytes) / d.totalBytes}%` }} />
      </div>
      <p className="dlg-body num">{downloadLine(d)}</p>
      <p className="dlg-body num">File {d.index} of {d.count}</p>
    </div>
  )
}

export function GpuOffer({ step, onClose }: { step: GpuOfferStep; onClose: () => void }) {
  const s = step
  if (s.step === 'offer') {
    return (
      <Dialog title="Use the graphics card?" confirm="Yes" cancelLabel="No" onCancel={onClose} onConfirm={onClose}>
        <p className="dlg-body">Coral can scan your library faster with your graphics card. This needs {bytes(s.spaceBytes)} of space.{s.restart && ' Coral must restart once.'}</p>
      </Dialog>
    )
  }
  if (s.step === 'files') {
    return (
      <Dialog className="files" title="Files to download" confirm="Download" onCancel={onClose} onConfirm={onClose}>
        <p className="dlg-body">Coral downloads these files from their owners.</p>
        <GpuFileList files={s.files} />
      </Dialog>
    )
  }
  if (s.step === 'downloading') {
    return (
      <Dialog className="files" title="Graphics card" single="cancel" onCancel={onClose}>
        <GpuDownloadProgress download={s.download} />
      </Dialog>
    )
  }
  if (s.step === 'restart') {
    return (
      <Dialog title="Restart Coral" confirm="Restart" single="confirm" busy={s.restarting} onCancel={onClose} onConfirm={onClose}>
        <p className="dlg-body">{s.restarting ? 'Coral is restarting. The scan starts after that.' : 'The download is done. Restart Coral to start the scan.'}</p>
      </Dialog>
    )
  }
  return (
    <Dialog title="Download failed" confirm="OK" single="confirm" onCancel={onClose} onConfirm={onClose}>
      <p className="dlg-body">Coral scans your library on the CPU.</p>
    </Dialog>
  )
}
