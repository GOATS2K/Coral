import { useState } from 'react'
import { plural } from '../lib/format'
import { answerOffer, connect, disconnect, useLastFm } from '../lib/lastFm'
import * as I from './icons'

const cards = {
  NotConnected: { title: 'Not connected', line: 'Coral can send the tracks you play to Last.fm.', pill: 'Connect' },
  Waiting: { title: 'Waiting for Last.fm', line: 'Allow Coral on the Last.fm page.', pill: 'Cancel' },
  Connected: { title: '', line: 'Coral sends the tracks you play to Last.fm.', pill: 'Disconnect' },
  Disconnected: { title: 'No longer connected', line: 'Connect again to send your plays.', pill: 'Connect' },
} as const

/**
 * Settings › Last.fm: connect an account, see it, disconnect, and the offer to send the last 14 days. Hidden when the
 * server has no Last.fm key.
 */
export function LastFm() {
  const [failed, setFailed] = useState(false)
  const [busy, setBusy] = useState(false)
  const s = useLastFm()
  if (!s || s.state === 'Unavailable') return null

  const act = (action: () => Promise<unknown>) => {
    setBusy(true)
    setFailed(false)
    void action()
      .catch((e: unknown) => console.warn('[settings] last.fm', e))
      .finally(() => setBusy(false))
  }
  const { title, line, pill } = cards[s.state]
  const error = s.state === 'Disconnected' || failed
  return (
    <section className="set-group">
      <h2>Last.fm</h2>
      <div className="set-card progress gpu">
        <div className="line">
          <b>{s.state === 'Connected' && <span className="check"><I.Check size={20} /></span>}{title || s.username}</b>
          <button className="pill text small" disabled={busy}
            onClick={() => act(pill === 'Connect' ? async () => setFailed(!await connect()) : disconnect)}>{pill}</button>
        </div>
        <span className={`sub${error ? ' error' : ''}`} role={error ? 'alert' : undefined}>{failed ? 'Couldn’t reach Last.fm. Try again.' : line}</span>
        {s.state === 'Connected' && !!s.recentPlays && (
          <div className="offer">
            <div className="line">
              <b>Send the last {s.recentDays} days</b>
              <button className="pill text small" disabled={busy} onClick={() => act(() => answerOffer(false))}>Skip</button>
              <button className="pill text small" disabled={busy} onClick={() => act(() => answerOffer(true))}>Send</button>
            </div>
            <span className="sub">{plural(s.recentPlays, 'play')}. Last.fm shows a play twice if another app sent it too.</span>
          </div>
        )}
      </div>
    </section>
  )
}
