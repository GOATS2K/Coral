import { Ring, Spinner } from './States'

/** Home's card while Coral reads a music folder: desktop's scan card. The ring shows once the files are counted. */
export function ScanCard({ line, fraction }: { line: string; fraction: number | null }) {
  return (
    <div className="scan-card offline-card" role="status">
      {fraction === null ? <Spinner label="Scanning" /> : <Ring fraction={fraction} />}
      <span className="msg num"><b>{line}</b></span>
    </div>
  )
}
