import { useAtom, useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { Link, useLocation } from 'react-router'
import { api, APIError, get, type Schemas } from '../api/client'
import { keepApart as keepApartRule, splitAgain, suggestAgain, unmerge } from '../lib/artistNames'
import { signOut } from '../lib/signOut'
import { trackArtists } from '../lib/albums'
import { recommendAgain } from '../lib/recommendations'
import { devicesChanged, keys, loadExcluded, queryClient } from '../api/queries'
import { andList, isCompilation, plural, totalLength } from '../lib/format'
import { folderStatus, useMusicFolders } from '../lib/folders'
import { useServer } from '../lib/hooks'
import { useServerAbout } from '../lib/serverVersion'
import { versionText, type BuildInfo } from '../lib/version'
import { openMerge, type ArtistListItem } from '../state/artistNames'
import { albumsAtom, keyNotationAtom, showBpmAtom, showKeyAtom, seekBarTimeAtom, streamQualityAtom, systemDarkAtom, themeAtom, userAtom, type KeyNotation, type SeekBarTime, type StreamQuality } from '../state/atoms'
import { openMenuAt } from '../state/menu'
import { copyShareLink, endOf, liveShares, sharesAtom, sharingAtom, turnOffShare } from '../state/share'
import { AddFolder, FolderOptions, FolderPath, RemoveFolder } from '../ui/AddFolder'
import { Cover } from '../ui/Cover'
import { Dialog } from '../ui/Dialog'
import { bytes, cancelDownload, currentDownload, downloadLine, removeFiles, startDownload, useGpu } from '../lib/gpu'
import { GpuFilesDialog } from '../ui/GpuOffer'
import * as I from '../ui/icons'
import { LastFm } from '../ui/LastFm'
import { Page } from '../ui/Shell'

/** Settings and its pages: a 640px column of cards under the h1. */

type Device = Schemas['DeviceDto']

function Card({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={`set-card${className ? ` ${className}` : ''}`}>{children}</div>
}

function Group({ title, children, footer, id }: { title: string; children: ReactNode; footer?: string; id?: string }) {
  return (
    <section className="set-group" id={id}>
      <h2>{title}</h2>
      {children}
      {footer && <p className="set-footer">{footer}</p>}
    </section>
  )
}

/** A row with an iOS switch on the right, as Appearance's Match system. */
function Toggle({ title, on, onChange }: { title: string; on: boolean; onChange: (on: boolean) => void }) {
  return (
    <div className="set-row">
      <span className="title">{title}</span>
      <button role="switch" className="switch" aria-checked={on} aria-label={title} onClick={() => onChange(!on)} />
    </div>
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

const notations: { value: KeyNotation; label: string; example: string }[] = [
  { value: 'camelot', label: 'Camelot', example: '8A' },
  { value: 'traditional', label: 'Traditional', example: 'A minor' },
]

const seekBarTimes: { value: SeekBarTime; label: string; example: string }[] = [
  { value: 'remaining', label: 'Remaining', example: '-3:36' },
  { value: 'total', label: 'Total', example: '5:08' },
]

const qualities: { value: StreamQuality; label: string }[] = [
  { value: 'original', label: 'Original' },
  { value: '320', label: '320 kbps' },
  { value: '256', label: '256 kbps' },
  { value: '192', label: '192 kbps' },
  { value: '128', label: '128 kbps' },
]

/**
 * About: the app's build (in dev, the dev server's git on every open: a checkout while it runs shows the new commit).
 */
async function appVersion() {
  if (import.meta.env.DEV) {
    try {
      const r = await fetch('/__coral/build', { cache: 'no-store' })
      if (r.ok) return versionText(await r.json() as BuildInfo)
    } catch (e) {
      console.warn('[settings] app version', e)
    }
  }
  return versionText(__CORAL_BUILD__)
}

/** `update`: the newest release when it is newer than the server; a line under the About card then names it. */
function AboutGroup({ app, server, update }: { app: string; server: string; update?: string }) {
  return (
    <Group title="About" id="about">
      <Card className="about">
        <div className="set-row"><span className="title">App</span><span className="value num">{app}</span></div>
        <div className="set-row"><span className="title">Server</span><span className="value num">{server}</span></div>
      </Card>
      {update && <p className="set-footer update num">Server update available: {update}</p>}
    </Group>
  )
}

const activeSessions = (devices: Device[]) => devices.filter((d) => d.hasActiveSession || d.isCurrent)

export function Settings() {
  const user = useAtomValue(userAtom)
  const [theme, setTheme] = useAtom(themeAtom)
  const [quality, setQuality] = useAtom(streamQualityAtom)
  const [notation, setNotation] = useAtom(keyNotationAtom)
  const [seekBarTime, setSeekBarTime] = useAtom(seekBarTimeAtom)
  const [showKey, setShowKey] = useAtom(showKeyAtom)
  const [showBpm, setShowBpm] = useAtom(showBpmAtom)
  const admin = user?.role === 'Admin'
  const devices = useServer(keys.devices, () => get(api.GET('/api/Devices')))
  const folders = useServer(keys.musicFolders, () => get(api.GET('/api/music-folders')), { enabled: admin })
  const analysis = useServer(keys.soundAnalysis, () => get(api.GET('/api/sound-analysis')), { enabled: admin })
  // The avatar's update bubble opens Settings at About. Here, since Page starts at the top before this runs.
  const { hash, key } = useLocation()
  useEffect(() => { if (hash === '#about') document.getElementById('about')?.scrollIntoView() }, [hash, key])
  const names = useArtistNames(admin)
  const shares = useAtomValue(sharesAtom)
  const [now] = useState(Date.now)
  const hiddenCount = useServer(keys.excluded, loadExcluded).data?.length
  // Both load again on every open of Settings (a checkout in dev or a server update shows).
  const app = useServer(keys.appVersion, appVersion, { gcTime: 0 })
  const server = useServerAbout()

  const openQuality = (e: React.MouseEvent<HTMLButtonElement>) => openMenuAt({
    label: 'Streaming quality', width: 220,
    groups: [qualities.map((q) => ({
      label: q.label, checked: quality === q.value,
      icon: quality === q.value ? <I.Check /> : <span style={{ width: 18 }} />, onSelect: () => setQuality(q.value),
    }))],
  }, e.currentTarget, null, e.detail === 0)

  const openSeekBarTime = (e: React.MouseEvent<HTMLButtonElement>) => openMenuAt({
    label: 'Time', width: 220,
    groups: [seekBarTimes.map((t) => ({
      label: t.label, detail: t.example, checked: seekBarTime === t.value,
      icon: seekBarTime === t.value ? <I.Check /> : <span style={{ width: 18 }} />, onSelect: () => setSeekBarTime(t.value),
    }))],
  }, e.currentTarget, null, e.detail === 0)

  const openNotation = (e: React.MouseEvent<HTMLButtonElement>) => openMenuAt({
    label: 'Key notation', width: 260,
    groups: [notations.map((n) => ({
      label: n.label, detail: n.example, checked: notation === n.value,
      icon: notation === n.value ? <I.Check /> : <span style={{ width: 18 }} />, onSelect: () => setNotation(n.value),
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
          <Row to="/settings/hidden-tracks" icon={<I.NoRecommend size={22} />} title="Hidden from recommendations" value={hiddenCount || undefined} />
        </Card>
        {admin && (
          <Group title="Server">
            <Card>
              <Row to="/settings/folders" icon={<I.Folder size={22} />} title="Music folders" value={folders.data?.length} />
              <Row to="/settings/sound-analysis" icon={<I.Waveform size={22} />} title="Sound analysis"
                value={analysis.data ? `${analysis.data.maxConcurrentInstances} at once` : undefined} />
              <Row to="/settings/artists" icon={<I.Person size={22} />} title="Manage artists" value={names.data?.suggestions.count || undefined} />
              <Row to="/settings/shared-links" icon={<I.Link size={22} />} title="Shared links" value={liveShares(shares, now).length || undefined} />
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
        <Group title="Now playing" footer="The time at the end of the seek bar.">
          <Card>
            <button className="set-row" aria-haspopup="menu" onClick={openSeekBarTime}>
              <span className="title">Time</span>
              <span className="value">{seekBarTimes.find((t) => t.value === seekBarTime)?.label}<I.ChevronDown size={14} /></span>
            </button>
          </Card>
        </Group>
        <Group title="Key and BPM">
          <Card>
            <Toggle title="Show key" on={showKey} onChange={setShowKey} />
            <button className="set-row" aria-haspopup="menu" onClick={openNotation}>
              <span className="title">Key notation</span>
              <span className="value">{notations.find((n) => n.value === notation)?.label}<I.ChevronDown size={14} /></span>
            </button>
            <Toggle title="Show BPM" on={showBpm} onChange={setShowBpm} />
          </Card>
        </Group>
        <LastFm />
        <AboutGroup app={app.data ?? ''} server={server?.text ?? ''} update={server?.update} />
        <button className="card-button" onClick={() => void signOut()}><span className="label">Sign out</span></button>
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
          <div className="set-actions"><button className="pill text accent" disabled={!ready}>Change password</button></div>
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
  const devices = useServer(keys.devices, () => get(api.GET('/api/Devices')))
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
    void devicesChanged()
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
    void devicesChanged()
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
          <Group title="Other sessions" footer="A device you sign out must sign in again.">
            <Card>
              {others.map((d) => row(d, true))}
              <button className="set-row centred brand" onClick={() => setConfirmAll(true)}>Sign out all other sessions</button>
            </Card>
          </Group>
        )}
      </div>
      {renaming && current && <RenameDevice device={current} onClose={(renamed) => { setRenaming(false); if (renamed) void devicesChanged() }} />}
      {confirmAll && (
        <Dialog title="Sign out all other sessions?" confirm={`Sign out ${plural(others.length, 'session')}`} destructive busy={busy}
          onCancel={() => setConfirmAll(false)} onConfirm={() => void signOutOthers()}>
          <p className="dlg-body">{others.map((d) => d.name).join(', ')} will have to sign in again.</p>
        </Dialog>
      )}
    </Page>
  )
}

/** A folder's row opens "Music folder". While Coral removes the folder it is no button. */
function FolderRow({ folder, onOpen }: { folder: Schemas['MusicFolderDto']; onOpen: () => void }) {
  const row = (
    <>
      <span className="ico"><I.Folder size={22} /></span>
      <span className="title"><FolderPath path={folder.path} /></span>
      <span className="value small num">{folderStatus(folder)}</span>
      {!folder.removing && <span className="chev"><I.Chevron size={16} /></span>}
    </>
  )
  return folder.removing
    ? <div className="set-row with-icon">{row}</div>
    : <button type="button" className="set-row with-icon" onClick={onOpen}>{row}</button>
}

export function MusicFolders() {
  const { folders, scanning, reload } = useMusicFolders()
  const [adding, setAdding] = useState(false)
  const [opened, setOpened] = useState<Schemas['MusicFolderDto']>()
  const [removing, setRemoving] = useState(false)
  const close = () => { setOpened(undefined); setRemoving(false) }
  const scan = async () => {
    try {
      await get(api.POST('/api/scan'))
    } catch (e) {
      console.warn('[settings] scan', e)
    }
    reload()
  }

  return (
    <Page title="Music folders">
      <div className="set-col">
        <h1 className="page-title">Music folders</h1>
        <Card className="folders">
          {(folders.data ?? []).map((f) => (
            <FolderRow key={f.id} folder={f} onOpen={() => setOpened(f)} />
          ))}
          <button type="button" className="set-row with-icon" onClick={() => setAdding(true)}>
            <span className="ico"><I.Plus size={22} /></span>
            <span className="title">Add a music folder</span>
          </button>
        </Card>
        <Card>
          <button className="set-row centred brand" disabled={scanning} onClick={() => void scan()}>{scanning ? 'Scanning…' : 'Scan all folders now'}</button>
        </Card>
        {adding && <AddFolder onClose={() => setAdding(false)} />}
        {opened && !removing && <FolderOptions folder={opened} onClose={close} onRemove={() => setRemoving(true)} />}
        {opened && removing && <RemoveFolder folder={opened} onClose={close} onCancel={() => setRemoving(false)} />}
      </div>
    </Page>
  )
}

/** Suggestions and what's done, reloaded after any merge, rule, keep apart or undo. */
function useArtistNames(admin = true) {
  return useServer(keys.artistNames, async () => {
    const [suggestions, done] = await Promise.all([get(api.GET('/api/artists/name-suggestions')), get(api.GET('/api/artists/merges'))])
    return { suggestions, done }
  }, { enabled: admin })
}

/** "5 Dec", plus the year when it isn't this year. */
function shortDate(iso: string) {
  const d = new Date(iso)
  const year = d.getFullYear() !== new Date().getFullYear()
  return d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', ...(year ? { year: 'numeric' } : {}) })
}

const andNames = (names: string[]) => names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`
const undoRule: Record<Schemas['ArtistNameRuleDto']['kind'], (id: string) => Promise<void>> = { Merge: unmerge, NoSplit: splitAgain, KeptApart: suggestAgain }

/** Settings › Server › Manage artists (admin only). Nothing changes until the admin chooses. */
export function ManageArtists() {
  const names = useArtistNames()
  const [busy, setBusy] = useState<string | null>(null)
  const act = async (id: string, work: () => Promise<unknown>) => {
    setBusy(id)
    try {
      await work()
    } catch (e) {
      console.warn('[manage artists]', e)
    }
    setBusy(null)
  }
  const keepApart = (id: string, label: string) => act(id, () => keepApartRule(id, label))
  const spellings = names.data?.suggestions.spellings ?? []
  const together = names.data?.suggestions.creditedTogether ?? []
  const rules = names.data?.done ?? []
  const merged = rules.filter((r) => r.kind !== 'KeptApart')
  const keptApart = rules.filter((r) => r.kind === 'KeptApart')
  const none = names.data && !spellings.length && !together.length
  // Both links expand in place (Show → Hide, Show all N → Show fewer).
  const [allMerged, setAllMerged] = useState(false)
  const [showKept, setShowKept] = useState(false)
  const releases = (artists: ArtistListItem[]) => artists.reduce((s, a) => s + a.releaseCount, 0)

  return (
    <Page title="Manage artists">
      <div className="set-col names">
        <h1 className="page-title">Manage artists</h1>
        <p className="set-lede">{none ? 'No artists to merge.' : 'Coral found artists you can merge.'}</p>
        {names.error && <p className="set-footer" role="alert">Couldn’t load artists.</p>}
        {names.data && (
          <section className="set-group">
            <h2>Different spellings for the same artist</h2>
            <Card>
              {spellings.map((g) => (
                <div key={g.id} className="set-row suggest">
                  <span className="title"><span className="name">{g.artists.map((a) => a.name).join(' · ')}</span>
                    <span>{plural(g.releaseCount || releases(g.artists), 'release')}</span></span>
                  <button className="quiet" disabled={busy === g.id} onClick={() => void keepApart(g.id, g.artists.map((a) => a.name).join(' · '))}>Keep apart</button>
                  <button className="pill small" aria-haspopup="dialog" onClick={() => openMerge({ kind: 'merge', artists: g.artists })}>Merge</button>
                </div>
              ))}
              <button className="set-row merge-other" aria-haspopup="dialog" onClick={() => openMerge({ kind: 'pick' })}>
                <I.Plus size={16} /><span>Merge other artists…</span>
              </button>
            </Card>
          </section>
        )}
        {names.data && (
          <section className="set-group">
            <h2>Frequent collaborators</h2>
            <Card>
              {together.map((c) => (
                <div key={c.id} className="set-row suggest">
                  <span className="title"><span className="name">{c.name}</span>
                    <span>Credited together on {plural(c.sharedTrackCount, 'track')}</span></span>
                  <button className="quiet" disabled={busy === c.id} onClick={() => void keepApart(c.id, c.name)}>Keep apart</button>
                  <button className="pill small" aria-haspopup="dialog" onClick={() => openMerge({ kind: 'join', suggestion: c })}>Merge</button>
                </div>
              ))}
              <button className="set-row merge-other" aria-haspopup="dialog" onClick={() => openMerge({ kind: 'join' })}>
                <I.Plus size={16} /><span>Make one artist…</span>
              </button>
            </Card>
          </section>
        )}
        {merged.length > 0 && (
          <section className="set-group">
            <h2>Merged artists</h2>
            <Card>
              {(allMerged ? merged : merged.slice(0, 3)).map((d) => (
                <div key={d.id} className="set-row suggest">
                  <span className="title"><span className="name">{d.name}</span>
                    <span>{d.mergedNames.length ? `From ${andNames(d.mergedNames)} · ` : ''}{shortDate(d.createdAt)}</span></span>
                  <button className="quiet accent" disabled={busy === d.id} onClick={() => void act(d.id, () => undoRule[d.kind](d.id))}>Undo</button>
                </div>
              ))}
            </Card>
          </section>
        )}
        {(keptApart.length > 0 || merged.length > 3) && (
          <div className="names-foot">
            {keptApart.length > 0 && <span>{plural(keptApart.length, 'group')} kept apart · <button className="link" aria-expanded={showKept}
              onClick={() => setShowKept((v) => !v)}>{showKept ? 'Hide' : 'Show'}</button></span>}
            {merged.length > 3 && <button className="link end" aria-expanded={allMerged}
              onClick={() => setAllMerged((v) => !v)}>{allMerged ? 'Show fewer' : `Show all ${merged.length}`}</button>}
          </div>
        )}
        {showKept && keptApart.length > 0 && (
          <section className="set-group kept" aria-label="Kept apart">
            <Card>
              {keptApart.map((d) => (
                <div key={d.id} className="set-row suggest">
                  <span className="title"><span className="name">{[d.name, ...d.mergedNames].join(' · ')}</span>
                    <span>{shortDate(d.createdAt)}</span></span>
                  <button className="quiet accent" disabled={busy === d.id} onClick={() => void act(d.id, () => suggestAgain(d.id))}>Undo</button>
                </div>
              ))}
            </Card>
          </section>
        )}
      </div>
    </Page>
  )
}

/** Sound analysis, as on iOS: what it is, progress, and how many tracks run at once. */
export function SoundAnalysis() {
  const [analysing, setAnalysing] = useState(false)
  const status = useServer(keys.soundAnalysis, () => get(api.GET('/api/sound-analysis')), { refetchInterval: analysing ? 3000 : false })
  const [count, setCount] = useState<number | null>(null)
  const s = status.data
  const shown = count ?? s?.maxConcurrentInstances ?? 1
  if (!!s?.analysing !== analysing) setAnalysing(!!s?.analysing)

  // Saves 400 ms after the last change, so a run of presses is one request.
  useEffect(() => {
    if (count === null || !s || count === s.maxConcurrentInstances) return
    const t = setTimeout(() => {
      void get(api.PUT('/api/sound-analysis/concurrency', { body: { maxConcurrentInstances: count } }))
        .then(() => queryClient.setQueryData<typeof s>(keys.soundAnalysis, (old) => old && { ...old, maxConcurrentInstances: count }))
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
                  {s.secondsLeft != null && <span className="sub num">About {totalLength(s.secondsLeft)} left</span>}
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
            <p className="set-footer">More is faster. It uses more of the server’s CPU. The server has {plural(s.cpuCores, 'core')}.</p>
          </>
        )}
        <GpuGroup />
      </div>
    </Page>
  )
}

const failedText = {
  Download: 'The download stopped. Try again.',
  Checksum: 'The files were damaged. Try again.',
  Space: 'The server is out of space.',
} as const

/**
 * Sound analysis › GPU: download the NVIDIA files, follow the download, remove them. A Mac's own GPU (builtIn) needs
 * no files: its state only. Hidden when the server has no GPU Coral can use (state None).
 */
function GpuGroup() {
  const [removing, setRemoving] = useState(false)
  const [files, setFiles] = useState(false)
  const [busy, setBusy] = useState(false)
  const gpu = useGpu()
  const s = gpu.data
  if (!s || s.state === 'None') return null

  const act = (action: () => Promise<unknown>, done?: () => void) => {
    setBusy(true)
    void action()
      .catch((e: unknown) => console.warn('[settings] gpu', e))
      .finally(() => { setBusy(false); done?.() })
  }
  const pill = (label: string, onClick: () => void, dialog = false) =>
    <button className="pill text small" disabled={busy} aria-haspopup={dialog ? 'dialog' : undefined} onClick={onClick}>{label}</button>
  const download = s.state === 'Downloading' ? currentDownload(s) : null
  const action = s.builtIn ? null
    : s.state === 'Available' ? pill('Download', () => setFiles(true), true)
      : s.state === 'Failed' ? pill('Try again', () => act(startDownload))
        : s.state === 'Downloading' ? pill('Cancel', () => act(cancelDownload))
          : s.state === 'RestartNeeded' || s.state === 'InUse' || s.state === 'NotUsed' ? pill('Remove', () => setRemoving(true), true)
            : null
  const line =
    s.state === 'DriverTooOld' ? `Update the NVIDIA driver to version ${s.minDriver} or newer.`
      : s.state === 'Available' ? `Download ${bytes(s.downloadBytes)} of files to use it.`
        : s.state === 'Downloading' ? (download ? `${downloadLine(download)} · File ${download.index} of ${download.count}` : '')
          : s.state === 'RestartNeeded' ? 'Restart Coral to use it.'
            : s.state === 'InUse' ? 'Analysis runs on this GPU.'
              : s.state === 'NotUsed' ? 'Coral can’t use this GPU. Analysis runs on the CPU.'
                : s.state === 'Failed' ? failedText[s.reason ?? 'Download']
                  : 'Restart Coral to remove the files.'
  const footer = s.state === 'Available' || s.state === 'Failed' || s.state === 'Downloading'
    ? 'Analysis is about 2 times faster on the GPU. The files come from NVIDIA and Microsoft.'
    : undefined
  return (
    <Group title="GPU" footer={footer}>
      <Card className="progress gpu">
        <div className="line">
          <b>{s.state === 'InUse' && <span className="check"><I.Check size={20} /></span>}{s.gpu}</b>
          {action}
        </div>
        {download && (
          <>
            <span className="sub item">Downloading: {download.item}</span>
            <div className="bar" role="progressbar" aria-label={`Downloading ${download.item}`} aria-valuemin={0} aria-valuemax={download.totalBytes} aria-valuenow={download.doneBytes}>
              <span style={{ width: `${(100 * download.doneBytes) / Math.max(1, download.totalBytes)}%` }} />
            </div>
          </>
        )}
        <span className={`sub${s.state === 'Failed' ? ' error' : ''}${s.state === 'Downloading' ? ' num' : ''}`}>{line}</span>
      </Card>
      {files && <GpuFilesDialog files={s.files} busy={busy} onCancel={() => setFiles(false)} onDownload={() => act(startDownload, () => setFiles(false))} />}
      {removing && (
        <Dialog title="Remove the files?" confirm="Remove" destructive busy={busy} onCancel={() => setRemoving(false)}
          onConfirm={() => act(removeFiles, () => setRemoving(false))}>
          <p className="dlg-body">Analysis runs on the CPU after Coral restarts.</p>
        </Dialog>
      )}
    </Group>
  )
}

/** Narrow only, as on iOS: light and dark previews, then Match system. */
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

/** Renames this browser as Play on shows it; opened from its Sessions row. */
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
      // Stays open; the footnote says so.
      setFailed(true)
      setBusy(false)
    }
  }
  return (
    <Dialog title="Rename this browser" confirm="Save" busy={busy} onCancel={() => onClose(false)} onConfirm={() => void save()}>
      <input className="field" aria-label="Name" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />
      <p className={`dlg-note${failed ? ' error' : ''}`} role={failed ? 'alert' : undefined}>
        {failed ? 'Couldn’t rename this browser. Try again.' : 'Your other devices show this name in Play on.'}</p>
    </Dialog>
  )
}

/** Settings › Hidden from recommendations, newest first, each with Recommend again. */
const endDate = (at: number) => new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'short' }).format(at)

/** Every link that works now. A row opens the album's Share dialog. */
export function SharedLinks() {
  const shares = useAtomValue(sharesAtom)
  const albums = useAtomValue(albumsAtom)
  const open = useSetAtom(sharingAtom)
  const [now] = useState(Date.now)
  const rows = liveShares(shares, now).flatMap(([id, share]) => { const album = albums.get(id); return album ? [{ album, share }] : [] })
  return (
    <Page title="Shared links">
      <div className="set-col">
        <h1 className="page-title">Shared links</h1>
        {!rows.length && <p className="set-lede">To share an album, open its menu and choose “Share album”.</p>}
        {rows.length > 0 && (
          <Card>
            {rows.map(({ album, share }) => {
              const end = endOf(share)
              return (
                <div key={album.id} className="set-row session hidden-track shared-link">
                  <button className="open" aria-haspopup="dialog" aria-label={`Link to ${album.name}`} onClick={() => open(album)}>
                    <Cover artwork={album.artworks} alt="" size="small" className="hidden-art" />
                    <span className="title">
                      <span className="ell">{album.name}</span>
                      <span className="ell">{isCompilation(album) ? 'Various Artists' : andList(album.artists.map((a) => a.name))}</span>
                      <span className="ell">{end === null ? 'No expiry' : `Ends ${endDate(end)}`}{share.downloads && ' · Downloads'}</span>
                    </span>
                  </button>
                  <button className="ib sm glass" title="Copy link" aria-label={`Copy the link to ${album.name}`} onClick={() => void copyShareLink(album)}><I.Link size={18} /></button>
                  <button className="pill text small" onClick={() => turnOffShare(album)} aria-label={`Disable the link to ${album.name}`}>Disable</button>
                </div>
              )
            })}
          </Card>
        )}
      </div>
    </Page>
  )
}

export function HiddenTracks() {
  const list = useServer(keys.excluded, loadExcluded)
  const rows = list.data ?? []

  return (
    <Page title="Hidden from recommendations">
      <div className="set-col">
        <h1 className="page-title">Hidden from recommendations</h1>
        {list.error && <p className="set-footer" role="alert">Couldn’t load your hidden tracks.</p>}
        {list.data && !rows.length && <p className="set-lede">To hide a track, open its menu and choose “Don’t recommend this track”.</p>}
        {rows.length > 0 && (
          <>
            <p className="set-lede">These tracks don’t appear in More like this, radio or playlist suggestions.</p>
            <Card>
              {rows.map(({ track, artworks }) => (
                <div key={track.id} className="set-row session hidden-track">
                  <Cover artwork={artworks} alt="" size="small" className="hidden-art" />
                  <span className="title">
                    <span className="ell">{track.title}</span>
                    <span className="ell">{trackArtists(track)} · {track.album.name}</span>
                  </span>
                  <button className="pill text small" onClick={() => void recommendAgain(track, artworks)}
                    aria-label={`Recommend ${track.title} again`}>Recommend again</button>
                </div>
              ))}
            </Card>
          </>
        )}
      </div>
    </Page>
  )
}
