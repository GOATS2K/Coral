import { useAtomValue, useSetAtom } from 'jotai'
import { useEffect, type ReactNode } from 'react'
import { useDelayed } from '../lib/hooks'
import { offlineAtom, pageErrorAtom, ping } from '../state/net'
import * as I from './icons'

/** Loading, empty and error states. */

export function Spinner({ label = 'Loading' }: { label?: string }) {
  return (
    <svg className="spinner" width="22" height="22" viewBox="0 0 24 24" fill="none" strokeWidth="2.4" strokeLinecap="round" role="progressbar" aria-label={label}>
      <circle cx="12" cy="12" r="9" stroke="var(--hairline)" />
      <path d="M12 3a9 9 0 0 1 9 9" stroke="var(--secondary)" />
    </svg>
  )
}

/** A progress ring in the text colour on the ring track. */
export function Ring({ fraction }: { fraction: number }) {
  const r = 9
  const c = 2 * Math.PI * r
  return (
    <svg className="ring" width="22" height="22" viewBox="0 0 24 24" fill="none" strokeWidth="2.4" aria-hidden="true">
      <circle cx="12" cy="12" r={r} stroke="var(--ring-track)" />
      <circle cx="12" cy="12" r={r} stroke="var(--text)" strokeLinecap="round" strokeDasharray={`${c * fraction} ${c}`} transform="rotate(-90 12 12)" />
    </svg>
  )
}

/** A spinner and a line, shown only once loading has taken 300ms. */
export function Loading({ active, text }: { active: boolean; text: string }) {
  if (!useDelayed(active)) return null
  return <div className="state-loading"><Spinner />{text}</div>
}

/** A page that couldn't load: the server's message under the h1, and Try again ("Trying…" while it runs). */
export function LoadError({ message, retrying, onRetry }: { message?: string; retrying: boolean; onRetry: () => void }) {
  const setPageError = useSetAtom(pageErrorAtom)
  useEffect(() => {
    setPageError((n) => n + 1)
    return () => setPageError((n) => n - 1)
  }, [setPageError])
  return (
    <div className="state-error" role="alert">
      <p>{message || 'Couldn’t reach the server.'}</p>
      <button className="pill text" disabled={retrying} onClick={onRetry}>{retrying ? 'Trying…' : 'Try again'}</button>
    </div>
  )
}

/** Development builds only: where the dev proxy sends /api, and how to change it. */
export const proxyLine = `The API proxy points at ${__CORAL_API__}. Set CORAL_API to your Coral server, then restart bun dev.`

/** The server went away mid-session: a card above the h1 until it answers again. */
export function OfflineCard() {
  const offline = useAtomValue(offlineAtom)
  const pageError = useAtomValue(pageErrorAtom)
  if (!offline || pageError > 0) return null
  return (
    <div className="offline-card" role="alert">
      <span className="warn"><I.Warning size={22} /></span>
      <span className="msg"><b>Can’t reach the server.</b>
        {import.meta.env.DEV && <span className="dev">{proxyLine}</span>}</span>
      <button className="pill text" onClick={() => void ping()}>Try again</button>
    </div>
  )
}

/** Album, artist and playlist pages while loading: the header and 8 row bars, no shimmer. */
export function PageSkeleton({ active, label }: { active: boolean; label: string }) {
  if (!useDelayed(active)) return null
  return (
    <div className="skeleton" role="progressbar" aria-busy="true" aria-label={label}>
      <div className="sk-hero">
        <span className="sk sk-art" />
        <div className="sk-lines">
          <span className="sk" style={{ width: 420, maxWidth: '100%', height: 44, borderRadius: 8 }} />
          <span className="sk" style={{ width: 160, height: 18 }} />
          <span className="sk" style={{ width: 240, height: 14 }} />
          <div className="sk-pills"><span className="sk" style={{ width: 104 }} /><span className="sk" style={{ width: 118 }} /></div>
        </div>
      </div>
      <SkeletonRows />
    </div>
  )
}

const rowWidths = [200, 150, 260, 180, 230, 140, 250, 190]
function SkeletonRows() {
  return (
    <div className="sk-rows">
      {rowWidths.map((w, i) => (
        <div key={i} className="sk-row"><span className="sk" style={{ width: 24 }} /><span className="sk" style={{ width: w }} /><span className="sk" style={{ width: 36, marginLeft: 'auto' }} /></div>
      ))}
    </div>
  )
}

/** A list page (Tracks) while its rows load: 8 row bars without the header, after 300ms. */
export function RowsSkeleton({ active, label }: { active: boolean; label: string }) {
  if (!useDelayed(active)) return null
  return <div className="skeleton" role="progressbar" aria-busy="true" aria-label={label}><SkeletonRows /></div>
}

/** One secondary line standing in for content that isn't there yet. */
export function EmptyLine({ children }: { children: ReactNode }) {
  return <p className="empty-line">{children}</p>
}

/** A detail page with nothing to show yet: the skeleton while it loads, or its name as the h1 and the error. */
export function PageState({ load, title, label }: { load: { error?: string; loading: boolean; reload: () => void }; title: string; label: string }) {
  if (load.error) return <><h1 className="page-title">{title}</h1><LoadError message={load.error} retrying={load.loading} onRetry={load.reload} /></>
  return <PageSkeleton active label={label} />
}
