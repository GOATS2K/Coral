import { useAtomValue } from 'jotai'
import { api, get } from '../api/client'
import { keys } from '../api/queries'
import { totalLength } from '../lib/format'
import { useServer } from '../lib/hooks'
import { userAtom } from '../state/atoms'
import * as I from './icons'

/**
 * DESIGN ONLY (task 454): Home's card while the first sound analysis runs (option A, approved). Hiding it, the size
 * threshold and the server's time left are wired in the build.
 */
export function AnalysisNotice() {
  const admin = useAtomValue(userAtom)?.role === 'Admin'
  const status = useServer(keys.soundAnalysis, () => get(api.GET('/api/sound-analysis')), { enabled: admin, refetchInterval: 3000 })
  const s = status.data
  if (!admin || !s?.analysing || s.totalTracks === 0) return null
  const secondsLeft = (s as { secondsLeft?: number | null }).secondsLeft
  const left = secondsLeft != null ? `About ${totalLength(secondsLeft)} left` : null
  const count = `${s.analysedTracks.toLocaleString('en-GB')} of ${s.totalTracks.toLocaleString('en-GB')}`
  return (
    <div className="analysis-notice offline-card" role="status">
      <Ring fraction={s.analysedTracks / s.totalTracks} />
      <span className="msg"><b>Your music is ready to play.</b>
        <span className="num">Coral is finding music that sounds alike · <span className="keep">{left ?? count}</span></span></span>
      <button className="ib dim" aria-label="Hide" onClick={() => undefined}><I.Close size={18} /></button>
    </div>
  )
}

/** A progress ring in the text colour on the ring track, as the desktop scan card's. */
function Ring({ fraction }: { fraction: number }) {
  const r = 9
  const c = 2 * Math.PI * r
  return (
    <svg className="ring" width="22" height="22" viewBox="0 0 24 24" fill="none" strokeWidth="2.4" aria-hidden="true">
      <circle cx="12" cy="12" r={r} stroke="var(--ring-track)" />
      <circle cx="12" cy="12" r={r} stroke="var(--text)" strokeLinecap="round" strokeDasharray={`${c * fraction} ${c}`} transform="rotate(-90 12 12)" />
    </svg>
  )
}
