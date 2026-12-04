import { useAtom, useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { Link } from 'react-router'
import { api, APIError, get, type Schemas } from '../api/client'
import { signedOutKey } from '../lib/device'
import { plural } from '../lib/format'
import { useLoad } from '../lib/hooks'
import * as engine from '../player/engine'
import { streamQualityAtom, systemDarkAtom, themeAtom, userAtom, type StreamQuality } from '../state/atoms'
import { openMenuAt } from '../state/menu'
import { Dialog } from '../ui/Dialog'
import * as I from '../ui/icons'
import { Page } from '../ui/Shell'

/** Settings and its pages (Round W5): a 640px column of cards under the h1. */

type Device = Schemas['DeviceDto']
type Folder = Schemas['MusicFolderDto']

function Card({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={`set-card${className ? ` ${className}` : ''}`}>{children}</div>
}

function Group({ title, children, footer }: { title: string; children: ReactNode; footer?: string }) {
  return (
    <section className="set-group">
      <h2>{title}</h2>
      {children}
      {footer && <p className="set-footer">{footer}</p>}
    </section>
  )
}

function Row({ to, icon, title, value, narrowOnly }: { to: string; icon?: ReactNode; title: string; value?: ReactNode; narrowOnly?: boolean }) {
  return (
    <Link to={to} className={`set-row${icon ? ' with-icon' : ''}${narrowOnly ? ' narrow-row' : ''}`}>
      {icon && <span className="ico">{icon}</span>}
      <span className="title">{title}</span>
      {value !== undefined && <span className="value num">{value}</span>}
      <span className="chev"><I.Chevron size={16} /></span>
    </Link>
  )
}

const themeName = { system: 'Match system', light: 'Light', dark: 'Dark' } as const

const initial = (name?: string) => name?.[0]?.toUpperCase()

const qualities: { value: StreamQuality; label: string }[] = [
  { value: 'original', label: 'Original' },
  { value: '320', label: '320 kbps' },
  { value: '256', label: '256 kbps' },
  { value: '192', label: '192 kbps' },
  { value: '128', label: '128 kbps' },
]

const activeSessions = (devices: Device[]) => devices.filter((d) => d.hasActiveSession || d.isCurrent)

/** Clears the session and stays on the sign-in screen: no automatic local-network sign-in until the user signs in. */
async function signOut(setUser: (u: null) => void) {
  localStorage.setItem(signedOutKey, '1')
  try {
    await api.POST('/api/Auth/logout')
  } catch (e) {
    console.warn('[settings] sign out', e)
  }
  engine.reset()
  setUser(null)
}

export function Settings() {
  const user = useAtomValue(userAtom)
  const setUser = useSetAtom(userAtom)
  const [theme, setTheme] = useAtom(themeAtom)
  const [quality, setQuality] = useAtom(streamQualityAtom)
  const admin = user?.role === 'Admin'
  const devices = useLoad(() => get(api.GET('/api/Devices')), [])
  const folders = useLoad(() => admin ? get(api.GET('/api/music-folders')) : Promise.resolve(null), [admin])
  const analysis = useLoad(() => admin ? get(api.GET('/api/sound-analysis')) : Promise.resolve(null), [admin])

  const openQuality = (e: React.MouseEvent<HTMLButtonElement>) => openMenuAt({
    label: 'Streaming quality', width: 220,
    groups: [qualities.map((q) => ({
      label: q.label, checked: quality === q.value,
      icon: quality === q.value ? <I.Check /> : <span style={{ width: 18 }} />, onSelect: () => setQuality(q.value),
    }))],
  }, e.currentTarget, null, e.detail === 0)

  return (
    <Page title="Settings">
      <div className="set-col">
        <h1 className="page-title">Settings</h1>
        <Card>
          <Link to="/settings/account" className="set-row account">
            <span className="avatar big" aria-hidden="true">{initial(user?.username)}</span>
            <span className="title"><b>{user?.username}</b><span>{user?.role}</span></span>
            <span className="chev"><I.Chevron size={16} /></span>
          </Link>
          <Row to="/settings/sessions" icon={<I.Devices size={22} />} title="Sessions" value={devices.data ? activeSessions(devices.data).length : undefined} />
        </Card>
        {admin && (
          <Group title="Server">
            <Card>
              <Row to="/settings/folders" icon={<I.Folder size={22} />} title="Music folders" value={folders.data?.length} />
              <Row to="/settings/sound-analysis" icon={<I.Waveform size={22} />} title="Sound analysis"
                value={analysis.data ? `${analysis.data.maxConcurrentInstances} at once` : undefined} />
            </Card>
          </Group>
        )}
        <Group title="App">
          <Card>
            <Row to="/settings/appearance" icon={<I.Contrast size={22} />} title="Appearance" value={themeName[theme]} narrowOnly />
            <div className="set-row with-icon wide-only">
              <span className="ico"><I.Contrast size={22} /></span>
              <span className="title">Appearance</span>
              <div role="group" aria-label="Appearance" className="segmented">
                {([['system', 'Match system'], ['light', 'Light'], ['dark', 'Dark']] as const).map(([v, label]) => (
                  <button key={v} aria-pressed={theme === v} onClick={() => setTheme(v)}>{label}</button>
                ))}
              </div>
            </div>
            <button className="set-row with-icon" aria-haspopup="menu" onClick={openQuality}>
              <span className="ico"><I.Music size={22} /></span>
              <span className="title">Streaming quality</span>
              <span className="value">{qualities.find((q) => q.value === quality)?.label}<I.ChevronDown size={14} /></span>
            </button>
          </Card>
        </Group>
        <Card>
          <button className="set-row centred brand" onClick={() => void signOut(setUser)}>Sign out</button>
        </Card>
      </div>
    </Page>
  )
}

export function Account() {
  const user = useAtomValue(userAtom)
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [repeat, setRepeat] = useState('')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<{ error: boolean; text: string } | null>(null)
  const mismatch = repeat !== '' && next !== repeat
  const ready = !!current && !!next && next === repeat && !busy

  const change = async (e: FormEvent) => {
    e.preventDefault()
    if (!ready) return
    setBusy(true)
    try {
      await api.POST('/api/Auth/changePassword', { body: { currentPassword: current, newPassword: next } })
      setCurrent(''); setNext(''); setRepeat('')
      setMessage({ error: false, text: 'Password changed. Your other sessions stay signed in.' })
    } catch (err) {
      setMessage({ error: true, text: err instanceof APIError && err.status === 400 ? 'The current password is wrong.' : 'Couldn’t change the password.' })
    } finally {
      setBusy(false)
    }
  }

  return (
    <Page title="Account">
      <div className="set-col">
        <h1 className="page-title">Account</h1>
        <div className="set-profile">
          <span className="avatar huge" aria-hidden="true">{initial(user?.username)}</span>
          <span><b>{user?.username}</b><span>{user?.role}</span></span>
        </div>
        <Card>
          <div className="set-row"><span className="title">Username</span><span className="value">{user?.username}</span></div>
          <div className="set-row"><span className="title">Role</span><span className="value">{user?.role}</span></div>
        </Card>
        <form onSubmit={(e) => void change(e)}>
          <Group title="Change password">
            <Card className="fields">
              <input className="field" type="password" autoComplete="current-password" placeholder="Current password" aria-label="Current password" value={current} onChange={(e) => setCurrent(e.target.value)} />
              <input className="field" type="password" autoComplete="new-password" placeholder="New password" aria-label="New password" value={next} onChange={(e) => setNext(e.target.value)} />
              <input className="field" type="password" autoComplete="new-password" placeholder="Repeat new password" aria-label="Repeat new password" value={repeat} onChange={(e) => setRepeat(e.target.value)} />
            </Card>
          </Group>
          {(mismatch || message) && (
            <p className="set-footer" role={mismatch || message?.error ? 'alert' : 'status'}>{mismatch ? 'The new passwords don’t match.' : message?.text}</p>
          )}
          <div className="set-actions"><button className="pill text primary" disabled={!ready}>Change password</button></div>
        </form>
      </div>
    </Page>
  )
}

/** "Web", "iOS", "Desktop": what kind of app the session is. */
function kind(d: Device) {
  if (d.type === 'Electron') return 'Desktop'
  if (d.type === 'Web') return 'Web'
  return d.os === 'MacOS' ? 'macOS' : d.os
}

function lastSeen(iso: string, now: number) {
  const mins = Math.floor((now - Date.parse(iso)) / 60000)
  if (mins < 5) return 'Active now'
  if (mins < 60) return `${mins} minutes ago`
  const hours = Math.floor(mins / 60)
  if (hours < 24) return hours === 1 ? '1 hour ago' : `${hours} hours ago`
  const days = Math.floor(hours / 24)
  return days === 1 ? 'Yesterday' : `${days} days ago`
}

export function Sessions() {
  const devices = useLoad(() => get(api.GET('/api/Devices')), [])
  const [confirmAll, setConfirmAll] = useState(false)
  const [busy, setBusy] = useState(false)
  const [now] = useState(() => Date.now())
  const [renaming, setRenaming] = useState(false)
  const current = devices.data?.find((d) => d.isCurrent)
  const others = (devices.data ?? []).filter((d) => !d.isCurrent && d.hasActiveSession).sort((a, b) => b.lastSeenAt.localeCompare(a.lastSeenAt))

  const signOutOne = async (id: string) => {
    try {
      await get(api.DELETE('/api/Devices/{id}', { params: { path: { id } } }))
    } catch (e) {
      console.warn('[settings] sign out session', e)
    }
    devices.reload()
  }
  const signOutOthers = async () => {
    setBusy(true)
    try {
      await get(api.POST('/api/Devices/sign-out-others'))
    } catch (e) {
      console.warn('[settings] sign out others', e)
    }
    setBusy(false)
    setConfirmAll(false)
    devices.reload()
  }
  const row = (d: Device, button: boolean) => (
    <div key={d.id} className="set-row session">
      <span className="title"><span className="ell">{d.name}</span><span>{kind(d)} · {d.isCurrent ? 'Active now' : lastSeen(d.lastSeenAt, now)}</span></span>
      {button && <button className="pill text small" onClick={() => void signOutOne(d.id)} aria-label={`Sign out ${d.name}`}>Sign out</button>}
      {d.isCurrent && <button className="pill text small" onClick={() => setRenaming(true)} aria-label={`Rename ${d.name}`} aria-haspopup="dialog">Rename</button>}
    </div>
  )

  return (
    <Page title="Sessions">
      <div className="set-col">
        <h1 className="page-title">Sessions</h1>
        {devices.error && <p className="set-footer" role="alert">Couldn’t load your sessions.</p>}
        {current && <Group title="This browser"><Card>{row(current, false)}</Card></Group>}
        {others.length > 0 && (
          <Group title="Other sessions" footer="Signing out a session means that device has to sign in again.">
            <Card>
              {others.map((d) => row(d, true))}
              <button className="set-row centred brand" onClick={() => setConfirmAll(true)}>Sign out all other sessions</button>
            </Card>
          </Group>
        )}
      </div>
      {renaming && current && <RenameDevice device={current} onClose={(renamed) => { setRenaming(false); if (renamed) devices.reload() }} />}
      {confirmAll && (
        <Dialog title="Sign out all other sessions?" confirm={`Sign out ${plural(others.length, 'session')}`} destructive busy={busy}
          onCancel={() => setConfirmAll(false)} onConfirm={() => void signOutOthers()}>
          <p className="dlg-body">{others.map((d) => d.name).join(', ')} will have to sign in again.</p>
        </Dialog>
      )}
    </Page>
  )
}

function folderStatus(f: Folder) {
  if (!f.scan) return `${f.trackCount.toLocaleString('en-GB')} tracks`
  const done = f.scan.tracksAdded + f.scan.tracksUpdated
  return f.scan.expectedTracks ? `Scanning · ${done.toLocaleString('en-GB')} of ${f.scan.expectedTracks.toLocaleString('en-GB')}` : 'Scanning'
}

export function MusicFolders() {
  const folders = useLoad(() => get(api.GET('/api/music-folders')), [])
  const [path, setPath] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [scanning, setScanning] = useState(false)
  const busy = scanning || (folders.data ?? []).some((f) => f.scan && !f.scan.completedAt)
  const { reload } = folders

  // While a scan runs, refresh the counts every two seconds.
  useEffect(() => {
    if (!busy) return
    const t = setInterval(reload, 2000)
    return () => clearInterval(t)
  }, [busy, reload])

  const add = async (e: FormEvent) => {
    e.preventDefault()
    if (!path.trim()) return
    try {
      await api.POST('/api/music-folders', { body: { path: path.trim() } })
    } catch (err) {
      return setError(err instanceof APIError ? err.message : 'Coral can’t add that folder.')
    }
    setPath('')
    setError(null)
    reload()
  }
  const scan = async () => {
    setScanning(true)
    try {
      await get(api.POST('/api/scan'))
    } catch (e) {
      console.warn('[settings] scan', e)
    }
    reload()
    setTimeout(() => setScanning(false), 4000)
  }

  return (
    <Page title="Music folders">
      <div className="set-col">
        <h1 className="page-title">Music folders</h1>
        <Card className="folders">
          <form onSubmit={(e) => void add(e)}>
            {(folders.data ?? []).map((f) => (
              <div key={f.id} className="set-row with-icon">
                <span className="ico"><I.Folder size={22} /></span>
                <span className="title ell">{f.path}</span>
                <span className="value small num">{folderStatus(f)}</span>
              </div>
            ))}
            <label className="set-row with-icon add">
              <span className="ico"><I.Plus size={22} /></span>
              <input placeholder="/path/to/music" aria-label="Folder path" value={path} onChange={(e) => setPath(e.target.value)} />
              <button className="pill text small" disabled={!path.trim()}>Add</button>
            </label>
          </form>
        </Card>
        {error && <p className="set-footer" role="alert">{error}</p>}
        <Card>
          <button className="set-row centred brand" disabled={busy} onClick={() => void scan()}>{busy ? 'Scanning…' : 'Scan all folders now'}</button>
        </Card>
      </div>
    </Page>
  )
}

/** Sound analysis, as iOS R20: what it is, progress, and how many tracks run at once. */
export function SoundAnalysis() {
  const status = useLoad(() => get(api.GET('/api/sound-analysis')), [])
  const [count, setCount] = useState<number | null>(null)
  const s = status.data
  const shown = count ?? s?.maxConcurrentInstances ?? 1
  const { reload } = status

  useEffect(() => {
    if (!s?.analysing) return
    const t = setInterval(reload, 3000)
    return () => clearInterval(t)
  }, [s?.analysing, reload])

  // Saves 400 ms after the last change, so a run of presses is one request.
  useEffect(() => {
    if (count === null || !s || count === s.maxConcurrentInstances) return
    const t = setTimeout(() => {
      void api.PUT('/api/sound-analysis/concurrency', { body: { maxConcurrentInstances: count } })
        .catch((e: unknown) => console.warn('[settings] concurrency', e))
    }, 400)
    return () => clearTimeout(t)
  }, [count, s])

  const max = Math.max(1, s?.cpuCores ?? 1)
  return (
    <Page title="Sound analysis">
      <div className="set-col">
        <h1 className="page-title">Sound analysis</h1>
        <p className="set-lede">Coral listens to each track once to find music that sounds alike.</p>
        {s && (
          <>
            <Card className="progress">
              {s.analysing && s.totalTracks > 0 ? (
                <>
                  <div className="line"><b>Analysing new tracks</b><span className="num">{s.analysedTracks.toLocaleString('en-GB')} of {s.totalTracks.toLocaleString('en-GB')}</span></div>
                  <div className="bar" role="progressbar" aria-valuemin={0} aria-valuemax={s.totalTracks} aria-valuenow={s.analysedTracks}>
                    <span style={{ width: `${(100 * s.analysedTracks) / s.totalTracks}%` }} />
                  </div>
                </>
              ) : (
                <>
                  <div className="line"><b><span className="check"><I.Check size={20} /></span>Up to date</b></div>
                  <span className="sub">New tracks are analysed after each scan.</span>
                </>
              )}
            </Card>
            <Card>
              <div className="set-row">
                <span className="title">Tracks at once</span>
                <span className="value num" style={{ color: 'var(--text)' }}>{shown}</span>
                <div className="stepper" role="group" aria-label="Tracks analysed at once">
                  <button aria-label="Fewer" disabled={shown <= 1} onClick={() => setCount(shown - 1)}><I.Minus size={18} /></button>
                  <button aria-label="More" disabled={shown >= max} onClick={() => setCount(shown + 1)}><I.Plus size={18} /></button>
                </div>
              </div>
            </Card>
            <p className="set-footer">More is faster but uses more of the server’s processor. The server has {plural(s.cpuCores, 'core')}.</p>
          </>
        )}
      </div>
    </Page>
  )
}

/** Narrow only (rulings after W6, iOS R20): light and dark previews, then Match system. */
export function Appearance() {
  const [theme, setTheme] = useAtom(themeAtom)
  const systemDark = useAtomValue(systemDarkAtom)
  // With Match system on, the preview of what the device uses now shows as chosen.
  const chosen = theme === 'system' ? (systemDark ? 'dark' : 'light') : theme
  const preview = (t: 'light' | 'dark') => (
    <button className="theme-preview" role="radio" aria-checked={chosen === t} onClick={() => setTheme(t)}>
      <span className={`screen ${t}`} aria-hidden="true">
        <span className="bar" />
        {['#FF6B5E', '#6B8FCB', '#C8A46E', '#7FB08E'].map((c) => (
          <span key={c} className="line"><span className="sw" style={{ background: c }} /><span className="txt"><span /><span /></span></span>
        ))}
      </span>
      <span className="name">{t === 'light' ? 'Light' : 'Dark'}</span>
      <span className="radio" aria-hidden="true">{chosen === t && <I.Check size={14} />}</span>
    </button>
  )
  return (
    <Page title="Appearance">
      <div className="set-col">
        <h1 className="page-title">Appearance</h1>
        <Card className="previews"><div role="radiogroup" aria-label="Theme">{preview('light')}{preview('dark')}</div></Card>
        <Card>
          <label className="set-row">
            <span className="title">Match system</span>
            <button role="switch" className="switch" aria-checked={theme === 'system'} aria-label="Match system"
              onClick={() => setTheme(theme === 'system' ? (systemDark ? 'dark' : 'light') : 'system')} />
          </label>
        </Card>
        <p className="set-footer">Follows your device’s light and dark setting.</p>
      </div>
    </Page>
  )
}

/** W8 (iOS R85): renames this browser as Play on shows it; opened from its Sessions row. */
function RenameDevice({ device, onClose }: { device: Device; onClose: (renamed: boolean) => void }) {
  const [name, setName] = useState(device.name)
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState(false)
  const save = async () => {
    setBusy(true)
    setFailed(false)
    try {
      // An empty name goes back to the system default.
      await get(api.PATCH('/api/Devices/{id}', { params: { path: { id: device.id } }, body: { name: name.trim() } }))
      onClose(true)
    } catch {
      // Stays open; the footnote says so (README f6ca339).
      setFailed(true)
      setBusy(false)
    }
  }
  return (
    <Dialog title="Rename this browser" confirm="Save" accent busy={busy} onCancel={() => onClose(false)} onConfirm={() => void save()}>
      <input className="field" aria-label="Name" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />
      <p className={`dlg-note${failed ? ' error' : ''}`} role={failed ? 'alert' : undefined}>
        {failed ? 'Couldn’t rename this browser. Try again.' : 'Your other devices show this name in Play on.'}</p>
    </Dialog>
  )
}
