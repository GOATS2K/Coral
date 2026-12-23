import { useAtom, useAtomValue } from 'jotai'
import { useEffect, useState } from 'react'
import { api, get } from '../api/client'
import { keys } from '../api/queries'
import { analysisNotice, stopAfterMs } from '../lib/analysisNotice'
import { totalLength } from '../lib/format'
import { useServer } from '../lib/hooks'
import { analysisNoticeClosedAtom, analysisNoticeShownAtom, userAtom } from '../state/atoms'
import * as I from './icons'

/**
 * Home's card while the first sound analysis runs (admins): the music is ready to play, and how far the analysis is.
 * When it shows is in lib/analysisNotice.ts. It reads the status on load and every 10 s while Home is open, so an
 * analysis that starts after Home opened (a folder was just added) brings the card.
 */
export function AnalysisNotice() {
  const admin = useAtomValue(userAtom)?.role === 'Admin'
  const [shown, setShown] = useAtom(analysisNoticeShownAtom)
  const [closed, setClosed] = useAtom(analysisNoticeClosedAtom)
  const [idleSince, setIdleSince] = useState<number | null>(null)
  const [now, setNow] = useState(() => Date.now())
  const status = useServer(keys.soundAnalysis, () => get(api.GET('/api/sound-analysis')), {
    enabled: admin && !closed,
    refetchInterval: 10_000,
  })
  const s = status.data

  // When the analysis paused: the card goes after a minute of it.
  const analysing = s?.analysing
  if (analysing === true && idleSince !== null) setIdleSince(null)
  if (analysing === false && idleSince === null) setIdleSince(now)
  useEffect(() => {
    if (idleSince === null) return
    const t = setTimeout(() => setNow(Date.now()), stopAfterMs)
    return () => clearTimeout(t)
  }, [idleSince])

  const notice = s ? analysisNotice({ status: s, shown, closed, idleMs: idleSince === null ? 0 : now - idleSince }) : null
  const keep = notice?.shown
  useEffect(() => {
    if (keep !== undefined && keep !== shown) setShown(keep)
  }, [keep, shown, setShown])

  if (!admin || !s || !notice?.show) return null
  const left = s.secondsLeft != null ? `About ${totalLength(s.secondsLeft)} left` : null
  const count = `${s.analysedTracks.toLocaleString('en-GB')} of ${s.totalTracks.toLocaleString('en-GB')}`
  return (
    <div className="analysis-notice offline-card" role="status">
      <Ring fraction={s.analysedTracks / s.totalTracks} />
      <span className="msg"><b>Your music is ready to play.</b>
        <span className="num">Coral is finding music that sounds alike · <span className="keep">{left ?? count}</span></span></span>
      <button className="ib dim" aria-label="Hide" title="Hide" onClick={() => setClosed(true)}><I.Close size={18} /></button>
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
