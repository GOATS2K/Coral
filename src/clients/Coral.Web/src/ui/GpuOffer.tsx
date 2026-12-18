import { bytes, type GpuOfferStep } from '../lib/gpu'
import { Dialog } from './Dialog'

export function GpuOffer({ step, onClose }: { step: GpuOfferStep; onClose: () => void }) {
  const s = step
  if (s.step === 'offer') {
    return (
      <Dialog title="Use the graphics card?" confirm="Yes" cancelLabel="No" onCancel={onClose} onConfirm={onClose}>
        <p className="dlg-body">Coral can scan your library faster with your graphics card. This needs {bytes(s.spaceBytes)} of space.{s.restart && ' Coral must restart once.'}</p>
      </Dialog>
    )
  }
  if (s.step === 'downloading') {
    return (
      <Dialog title="Downloading" single="cancel" onCancel={onClose}>
        <div className="dlg-progress">
          <div className="bar" role="progressbar" aria-label="Download" aria-valuemin={0} aria-valuemax={s.totalBytes} aria-valuenow={s.doneBytes}>
            <span style={{ width: `${(100 * s.doneBytes) / s.totalBytes}%` }} />
          </div>
          <p className="dlg-body num">{bytes(s.doneBytes)} of {bytes(s.totalBytes)}</p>
        </div>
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
      <p className="dlg-body">Coral scans your library on the processor.</p>
    </Dialog>
  )
}
