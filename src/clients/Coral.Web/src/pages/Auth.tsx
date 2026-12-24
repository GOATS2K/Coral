import { useAtomValue } from 'jotai'
import { useEffect, useRef, useState, type CSSProperties, type FormEvent, type ReactNode } from 'react'
import { device, savedDeviceId, saveDeviceId, signedOutKey } from '../lib/device'
import { api, APIError, get, unreachableMessage } from '../api/client'
import { signingIn } from '../lib/signOut'
import { coral, coverVars } from '../lib/color'
import { folderStatus, useFolderPlaceholder, useMusicFolders } from '../lib/folders'
import { isLightAtom } from '../state/atoms'
import { reachable } from '../state/net'
import { proxyLine } from '../ui/States'
import { GpuOffer } from '../ui/GpuOffer'

/** Sign in: a centred column on the coral Wash with one glass field group and a 50px button. */
function Column({ wide, children }: { wide?: boolean; children: ReactNode }) {
  // A cover-tinted surface in Coral's own hue: placeholders and icons use its hue-tinted secondary.
  const light = useAtomValue(isLightAtom)
  const style = { '--wash-secondary': coverVars(coral, light)['--wash-secondary'] } as CSSProperties
  return (
    <div className="auth" style={style}>
      <div className="auth-wash" aria-hidden="true" />
      <div className="dots" aria-hidden="true" style={{ opacity: .35 }} />
      <main className="auth-col" style={{ width: wide ? 400 : 360 }}>
        <div className="auth-mark"><img src="/logo.png" alt="" /><h1>Coral</h1></div>
        {children}
      </main>
    </div>
  )
}

/** 502/503/504 or a network error: the API client's status 0. */
const isUnreachable = (err: unknown) => err instanceof APIError && err.status === 0

/**
 * The server isn't answering before sign-in. Replaces the form; Try again, and every 10 s on its own.
 * Development builds add where the dev proxy points.
 */
function CantReach({ onBack }: { onBack: () => void }) {
  const [trying, setTrying] = useState(false)
  const attempt = async () => {
    setTrying(true)
    const ok = await reachable()
    setTrying(false)
    if (ok) onBack()
  }
  useEffect(() => {
    const t = setInterval(() => void reachable().then((ok) => { if (ok) onBack() }), 10_000)
    return () => clearInterval(t)
  }, [onBack])
  return (
    <div className="auth-cant" role="alert">
      <h2>Can’t reach Coral</h2>
      <p>The server isn’t answering. It may be starting up or offline.</p>
      <button className="auth-button" disabled={trying} onClick={() => void attempt()}>{trying ? 'Trying…' : 'Try again'}</button>
      {import.meta.env.DEV && <div className="auth-dev"><b>Development build</b>{proxyLine}</div>}
    </div>
  )
}

/** The first status check found no server: the can't-reach state on its own until it answers. */
export function CantReachPage({ onBack }: { onBack: () => void }) {
  return <Column><CantReach onBack={onBack} /></Column>
}

const UserIcon = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><circle cx="12" cy="8.5" r="3.8" /><path d="M4.5 20c.8-3.6 3.8-5.5 7.5-5.5s6.7 1.9 7.5 5.5" /></svg>
)
const LockIcon = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><rect x="5" y="10.5" width="14" height="9.5" rx="2" /><path d="M8 10.5V8a4 4 0 0 1 8 0v2.5" /></svg>
)
const OpenLockIcon = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><rect x="5" y="10.5" width="14" height="9.5" rx="2" /><path d="M8 10.5V8a4 4 0 0 1 7.6-1.7" /></svg>
)
const EyeIcon = () => (
  <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z" /><circle cx="12" cy="12" r="3" /></svg>
)
const WarnIcon = () => (
  <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M12 4l9 16H3z" /><path d="M12 10v4.5M12 17.5h.01" /></svg>
)
const FolderIcon = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M3.5 7a2 2 0 0 1 2-2h4l2 2.5h7a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z" /></svg>
)
const PlusIcon = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M12 5v14M5 12h14" /></svg>
)


function Credentials({ username, password, setUsername, setPassword, error }: {
  username: string; password: string; setUsername: (s: string) => void; setPassword: (s: string) => void; error?: boolean
}) {
  const [show, setShow] = useState(false)
  return (
    <div className="auth-group">
      <label className="auth-row">
        <span className="ico"><UserIcon /></span>
        <input autoComplete="username" placeholder="Username" aria-label="Username" value={username} onChange={(e) => setUsername(e.target.value)} autoFocus />
      </label>
      {!error && <div className="auth-sep" />}
      <label className={`auth-row${error ? ' bad' : ''}`}>
        <span className="ico"><LockIcon /></span>
        <input type={show ? 'text' : 'password'} autoComplete="current-password" placeholder="Password" aria-label="Password" aria-invalid={error}
          value={password} onChange={(e) => setPassword(e.target.value)} />
        {error
          ? <span className="warn" aria-label="Problem with this field"><WarnIcon /></span>
          : <button type="button" className="ib dim" style={{ width: 32, height: 32 }} aria-label={show ? 'Hide password' : 'Show password'} aria-pressed={show}
              onClick={() => setShow(!show)}><EyeIcon /></button>}
      </label>
    </div>
  )
}

/**
 * Typing, pasting and deleting name an inputType. Text the browser or a password manager fills in has none, or
 * "insertReplacementText" (Firefox).
 */
const isTyped = (e: Event) => e instanceof InputEvent && e.inputType !== '' && e.inputType !== 'insertReplacementText'

/**
 * Username and password, or the "Sign in available" card when the server lets this device in without a password.
 * `local`: that answer, when the caller already has it. Without it (after Sign out or a 401) the page asks. The answer
 * only changes what the page shows: nothing signs in until the user presses Sign in.
 */
export function SignIn({ local: known, onSignedIn }: { local?: boolean; onSignedIn: () => void }) {
  const [local, setLocal] = useState(known)
  const [withPassword, setWithPassword] = useState(false)
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [wrong, setWrong] = useState(false)
  const [busy, setBusy] = useState(false)
  const [down, setDown] = useState(false)
  const button = useRef<HTMLButtonElement>(null)
  const free = !!local && !withPassword
  const filled = free || (username.trim() !== '' && password !== '')

  useEffect(() => {
    if (local !== undefined || down) return
    let live = true
    get(api.GET('/api/Auth/status')).then(
      (s) => { if (live) setLocal(!s.requiresSetup && s.localSignInAvailable) },
      (e: unknown) => console.info('[sign in] status', e))
    return () => { live = false }
  }, [local, down])

  // The card took the place of the field that had the focus. No ring: the user didn't move the focus.
  useEffect(() => {
    if (free && document.activeElement === document.body) button.current?.focus({ focusVisible: false })
  }, [free])

  const problem = (message: string | null, onPassword = false) => { setError(message); setWrong(onPassword) }
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!filled || busy) return
    setBusy(true)
    signingIn()
    try {
      const login = free
        ? api.POST('/api/Auth/local', { body: { device, deviceId: savedDeviceId() } })
        : api.POST('/api/Auth/login', { body: { username: username.trim(), password, device, deviceId: savedDeviceId() } })
      saveDeviceId((await get(login)).deviceId)
      localStorage.removeItem(signedOutKey)
      onSignedIn()
    } catch (err) {
      if (isUnreachable(err)) { setDown(true); return }
      const status = err instanceof APIError ? err.status : undefined
      if (free && status === 403) {
        setLocal(false)
        problem('Enter your username and password', true)
      } else if (free && status === 409) onSignedIn() // not set up any more: the new check opens setup
      else if (status === 401) problem('Username or password is incorrect', true)
      else problem(err instanceof Error ? err.message : String(err))
    } finally {
      setBusy(false)
    }
  }
  // Back from the can't-reach state: the username stays, the password is cleared, and the server is asked again.
  if (down) return <Column><CantReach onBack={() => { setDown(false); setPassword(''); setLocal(undefined) }} /></Column>
  return (
    <Column>
      {/* Typing before the server answers keeps the fields. A held Enter that pressed Sign out must not press Sign in here. */}
      <form onSubmit={(e) => void submit(e)} onInput={(e) => { if (isTyped(e.nativeEvent)) setWithPassword(true) }}
        onKeyDown={(e) => { if (e.key === 'Enter' && e.repeat) e.preventDefault() }}>
        {/* Always on the page: screen readers read out what appears in a status they already know. */}
        <div role="status">
          {free && (
            <div className="auth-group auth-free">
              <span className="ico"><OpenLockIcon /></span>
              <span><b>Sign in available</b> No password needed on this network.</span>
            </div>
          )}
        </div>
        {!free && (
          <Credentials username={username} password={password} error={wrong}
            setUsername={(s) => { setUsername(s); problem(null) }}
            setPassword={(s) => { setPassword(s); problem(null) }} />
        )}
        {error && <p role="alert" className="auth-error">{error}</p>}
        <div style={{ height: 20 }} />
        <button ref={button} className="auth-button" disabled={!filled} aria-busy={busy}>
          {busy ? <span className="spin" role="status" aria-label="Signing in" /> : 'Sign in'}
        </button>
        {local && (
          <button type="button" className="auth-other" disabled={busy} onClick={() => { setWithPassword(!withPassword); problem(null) }}>
            {withPassword ? 'Sign in without a password' : 'Use a username and password'}
          </button>
        )}
      </form>
    </Column>
  )
}

function Steps({ step }: { step: 1 | 2 }) {
  return (
    <div className="auth-steps" aria-label={`Step ${step} of 2`}>
      <span className={step === 1 ? 'on' : ''} /><span className={step === 2 ? 'on' : ''} />
    </div>
  )
}

/** First run (requiresSetup): create the admin account, then add music folders. */
export function Setup({ onDone }: { onDone: () => void }) {
  const [step, setStep] = useState<1 | 2>(1)
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [down, setDown] = useState(false)
  const register = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    signingIn()
    try {
      saveDeviceId((await get(api.POST('/api/Auth/register', { body: { username: username.trim(), password, device } }))).deviceId)
      localStorage.removeItem(signedOutKey)
      setStep(2)
      setError(null)
    } catch (err) {
      if (isUnreachable(err)) { setDown(true); return }
      setError(err instanceof Error ? err.message : String(err))
    } finally {
      setBusy(false)
    }
  }
  if (step === 2) return <AddMusic onDone={onDone} />
  if (down) return <Column wide><CantReach onBack={() => { setDown(false); setPassword('') }} /></Column>
  return (
    <Column wide>
      <Steps step={1} />
      <h2 className="auth-h2">Create the admin account</h2>
      <form onSubmit={(e) => void register(e)}>
        <Credentials username={username} password={password} setUsername={setUsername} setPassword={setPassword} />
        {error && <p role="alert" className="auth-error">{error}</p>}
        <div style={{ height: 20 }} />
        <button className="auth-button" disabled={!username.trim() || !password || busy}>Continue</button>
      </form>
    </Column>
  )
}

function AddMusic({ onDone }: { onDone: () => void }) {
  const { folders, reload } = useMusicFolders()
  // The add's gpuOffer: Coral asks about the GPU before the scan starts.
  const [offer, setOffer] = useState<number | null>(null)
  const placeholder = useFolderPlaceholder()
  const [path, setPath] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [down, setDown] = useState(false)
  const add = async (e: FormEvent) => {
    e.preventDefault()
    if (!path.trim()) return
    try {
      const added = await get(api.POST('/api/music-folders', { body: { path: path.trim() } }))
      if (added.gpuOffer) setOffer(added.gpuOffer.downloadBytes)
      setPath('')
      setError(null)
      reload()
    } catch (err) {
      if (isUnreachable(err)) { setDown(true); return }
      setError(err instanceof Error ? err.message : String(err))
    }
  }
  // First run has no offline card: a scan's polling that can't reach the server shows this screen, also with folders shown.
  if (down || folders.lastError === unreachableMessage) return <Column wide><CantReach onBack={() => { setDown(false); folders.reload() }} /></Column>
  return (
    <Column wide>
      <Steps step={2} />
      <h2 className="auth-h2">Add your music</h2>
      <form className="auth-group" style={{ overflow: 'hidden' }} onSubmit={(e) => void add(e)}>
        {(folders.data ?? []).map((f) => (
          <div key={f.id} className="auth-row folder">
            <span className="ico"><FolderIcon /></span>
            <span className="ell" style={{ flex: 1 }}>{f.path}</span>
            <span className="num count">{folderStatus(f)}</span>
          </div>
        ))}
        <label className="auth-row folder" style={{ paddingRight: 8 }}>
          <span className="ico"><PlusIcon /></span>
          <input placeholder={placeholder} aria-label="Folder path" value={path} onChange={(e) => setPath(e.target.value)} />
          <button className="auth-add" disabled={!path.trim()}>Add</button>
        </label>
      </form>
      {error && <p role="alert" className="auth-error">{error}</p>}
      <div style={{ height: 20 }} />
      <button className="auth-button" onClick={onDone}>Done</button>
      {offer !== null && <GpuOffer downloadBytes={offer} onClose={() => { setOffer(null); reload() }} />}
    </Column>
  )
}
