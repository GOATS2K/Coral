import { useState, type FormEvent, type ReactNode } from 'react'
import { api, APIError, get } from '../api/client'
import { useLoad } from '../lib/hooks'

/** Round W2: a centred column on the coral Wash with one glass field group and a 50px button. */
function Column({ wide, children }: { wide?: boolean; children: ReactNode }) {
  return (
    <div className="auth">
      <div className="auth-wash" aria-hidden="true" />
      <div className="dots" aria-hidden="true" style={{ opacity: .35 }} />
      <main className="auth-col" style={{ width: wide ? 400 : 360 }}>
        <div className="auth-mark"><img src="/logo.png" alt="" /><h1>Coral</h1></div>
        {children}
      </main>
    </div>
  )
}

const UserIcon = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><circle cx="12" cy="8.5" r="3.8" /><path d="M4.5 20c.8-3.6 3.8-5.5 7.5-5.5s6.7 1.9 7.5 5.5" /></svg>
)
const LockIcon = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><rect x="5" y="10.5" width="14" height="9.5" rx="2" /><path d="M8 10.5V8a4 4 0 0 1 8 0v2.5" /></svg>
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

const ua = navigator.userAgent
const os: 'MacOS' | 'Windows' | 'Linux' = ua.includes('Mac') ? 'MacOS' : ua.includes('Win') ? 'Windows' : 'Linux'
const device = { name: os === 'MacOS' ? 'Web on Mac' : 'Web browser', type: 'Web' as const, os }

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

export function SignIn({ onSignedIn }: { onSignedIn: () => void }) {
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [wrong, setWrong] = useState(false)
  const [busy, setBusy] = useState(false)
  const ready = username.trim() !== '' && password !== '' && !busy
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!ready) return
    setBusy(true)
    try {
      await get(api.POST('/api/Auth/login', { body: { username: username.trim(), password, device } }))
      onSignedIn()
    } catch (err) {
      const unauthorised = err instanceof APIError && err.status === 401
      setWrong(unauthorised)
      setError(unauthorised ? 'Username or password is incorrect' : err instanceof Error ? err.message : String(err))
    } finally {
      setBusy(false)
    }
  }
  return (
    <Column>
      <form onSubmit={(e) => void submit(e)}>
        <Credentials username={username} password={password} error={wrong}
          setUsername={(s) => { setUsername(s); setWrong(false); setError(null) }}
          setPassword={(s) => { setPassword(s); setWrong(false); setError(null) }} />
        {error && <p role="alert" className="auth-error">{error}</p>}
        <div style={{ height: 20 }} />
        <button className="auth-button" disabled={!ready}>Sign in</button>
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
  const register = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    try {
      await get(api.POST('/api/Auth/register', { body: { username: username.trim(), password, device } }))
      setStep(2)
      setError(null)
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err))
    } finally {
      setBusy(false)
    }
  }
  if (step === 2) return <AddMusic onDone={onDone} />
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
  const [tick, setTick] = useState(0)
  const folders = useLoad(() => get(api.GET('/api/music-folders')), [tick])
  const [path, setPath] = useState('')
  const [error, setError] = useState<string | null>(null)
  const add = async (e: FormEvent) => {
    e.preventDefault()
    if (!path.trim()) return
    try {
      await api.POST('/api/music-folders', { body: { path: path.trim() } })
      setPath('')
      setError(null)
      setTick((t) => t + 1)
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err))
    }
  }
  return (
    <Column wide>
      <Steps step={2} />
      <h2 className="auth-h2">Add your music</h2>
      <form className="auth-group" style={{ overflow: 'hidden' }} onSubmit={(e) => void add(e)}>
        {(folders.data ?? []).map((f) => (
          <div key={f.id} className="auth-row folder">
            <span className="ico"><FolderIcon /></span>
            <span className="ell" style={{ flex: 1 }}>{f.path}</span>
            <span className="num count">{f.scan ? 'Scanning' : `${f.trackCount.toLocaleString('en-GB')} tracks`}</span>
          </div>
        ))}
        <label className="auth-row folder" style={{ paddingRight: 8 }}>
          <span className="ico"><PlusIcon /></span>
          <input placeholder="/path/to/music" aria-label="Folder path" value={path} onChange={(e) => setPath(e.target.value)} />
          <button className="auth-add" disabled={!path.trim()}>Add</button>
        </label>
      </form>
      {error && <p role="alert" className="auth-error">{error}</p>}
      <div style={{ height: 20 }} />
      <button className="auth-button" onClick={onDone}>Done</button>
    </Column>
  )
}
