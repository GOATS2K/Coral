import { useAtomValue } from 'jotai'
import { api, get } from '../api/client'
import { keys } from '../api/queries'
import { totalLength } from '../lib/format'
import { useServer } from '../lib/hooks'
import { userAtom } from '../state/atoms'
import * as I from './icons'

/**
 * DESIGN ONLY (task 454): Home's notice while the first sound analysis runs, in the three options on review. The
 * option comes from localStorage `coral.design.analysis` ("card", "panel" or "line"). Hiding it, the size threshold
 * and the server's time left are wired after a design is approved.
 */
type Option = 'card' | 'panel' | 'line'

export function AnalysisNotice() {
  const admin = useAtomValue(userAtom)?.role === 'Admin'
  const status = useServer(keys.soundAnalysis, () => get(api.GET('/api/sound-analysis')), { enabled: admin, refetchInterval: 3000 })
  const s = status.data
  if (!admin || !s?.analysing || s.totalTracks === 0) return null
  const option = (localStorage.getItem('coral.design.analysis') ?? 'card') as Option
  const secondsLeft = (s as { secondsLeft?: number | null }).secondsLeft
  const left = secondsLeft != null ? `About ${totalLength(secondsLeft)} left` : null
  const count = `${s.analysedTracks.toLocaleString('en-GB')} of ${s.totalTracks.toLocaleString('en-GB')}`
  const fraction = s.analysedTracks / s.totalTracks
  const hide = <button className="ib dim" aria-label="Hide" onClick={() => undefined}><I.Close size={18} /></button>

  if (option === 'panel') {
    return (
      <div className="analysis-notice panel set-card progress">
        <div className="line"><b>Your music is ready to play</b>{hide}</div>
        <span className="sub">Coral listens to each track once to find music that sounds alike.</span>
        <div className="bar" role="progressbar" aria-valuemin={0} aria-valuemax={s.totalTracks} aria-valuenow={s.analysedTracks}>
          <span style={{ width: `${100 * fraction}%` }} />
        </div>
        <span className="sub num">{left ? `${count} · ${left}` : count}</span>
      </div>
    )
  }
  if (option === 'line') {
    return (
      <div className="analysis-notice quiet" role="status">
        <Ring fraction={fraction} size={18} />
        <span className="num">Your music is ready to play. Coral is finding music that sounds alike.{left && <> <span className="keep">{left}.</span></>}</span>
        <button className="hide" onClick={() => undefined}>Hide</button>
      </div>
    )
  }
  return (
    <div className="analysis-notice offline-card" role="status">
      <Ring fraction={fraction} size={22} />
      <span className="msg"><b>Your music is ready to play.</b>
        <span className="num">Coral is finding music that sounds alike · <span className="keep">{left ?? count}</span></span></span>
      {hide}
    </div>
  )
}

/** A progress ring in the text colour on the ring track, as the desktop scan card's. */
function Ring({ fraction, size }: { fraction: number; size: number }) {
  const r = 9
  const c = 2 * Math.PI * r
  return (
    <svg className="ring" width={size} height={size} viewBox="0 0 24 24" fill="none" strokeWidth="2.4" aria-hidden="true">
      <circle cx="12" cy="12" r={r} stroke="var(--ring-track)" />
      <circle cx="12" cy="12" r={r} stroke="var(--text)" strokeLinecap="round" strokeDasharray={`${c * fraction} ${c}`} transform="rotate(-90 12 12)" />
    </svg>
  )
}
