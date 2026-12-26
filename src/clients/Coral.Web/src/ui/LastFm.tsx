import { plural } from '../lib/format'
import * as I from './icons'

/** The Last.fm card's states. `Unavailable`: the server has no Last.fm key, so Settings doesn't show the group. */
export interface LastFmStatus {
  state: 'Unavailable' | 'NotConnected' | 'Waiting' | 'Connected' | 'Disconnected'
  /** The connected Last.fm account. */
  username?: string | null
  /** The plays of the last 14 days, while the user hasn't answered the offer to send them. */
  recentPlays?: number | null
  /** The last Connect couldn't reach Last.fm. */
  failed?: boolean
}

export interface LastFmActions {
  connect?: () => void
  disconnect?: () => void
  answer?: (send: boolean) => void
}

const cards = {
  NotConnected: { title: 'Not connected', line: 'Coral can send the tracks you play to Last.fm.', pill: 'Connect' },
  Waiting: { title: 'Waiting for Last.fm', line: 'Allow Coral on the Last.fm page.', pill: 'Cancel' },
  Connected: { title: '', line: 'Coral sends the tracks you play to Last.fm.', pill: 'Disconnect' },
  Disconnected: { title: 'No longer connected', line: 'Connect again to send your plays.', pill: 'Connect' },
} as const

/** Settings › Last.fm: connect an account, see it, disconnect, and the offer to send the last 14 days. */
export function LastFm({ status: s, connect, disconnect, answer }: { status?: LastFmStatus } & LastFmActions) {
  if (!s || s.state === 'Unavailable') return null
  const { title, line, pill } = cards[s.state]
  const error = s.state === 'Disconnected' || s.failed
  return (
    <section className="set-group">
      <h2>Last.fm</h2>
      <div className="set-card progress gpu">
        <div className="line">
          <b>{s.state === 'Connected' && <span className="check"><I.Check size={20} /></span>}{title || s.username}</b>
          <button className="pill text small" onClick={pill === 'Connect' ? connect : disconnect}>{pill}</button>
        </div>
        <span className={`sub${error ? ' error' : ''}`} role={error ? 'alert' : undefined}>{s.failed ? 'Couldn’t reach Last.fm. Try again.' : line}</span>
        {s.state === 'Connected' && !!s.recentPlays && (
          <div className="offer">
            <div className="line">
              <b>Send the last 14 days</b>
              <button className="pill text small" onClick={() => answer?.(false)}>Skip</button>
              <button className="pill text small" onClick={() => answer?.(true)}>Send</button>
            </div>
            <span className="sub">{plural(s.recentPlays, 'play')}. Last.fm shows a play twice if another app sent it too.</span>
          </div>
        )}
      </div>
    </section>
  )
}
