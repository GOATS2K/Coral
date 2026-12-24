import { useEffect, useState } from 'react'
import { Column, Credentials } from './Auth'

/**
 * DESIGN ONLY: signing in to a server that lets this device in without a password. `server`: the field of the desktop
 * and iPhone apps (the web app is served by its server and has none). Any address with "192." or ".local" allows it.
 */
const ServerIcon = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><rect x="4" y="4.5" width="16" height="6.5" rx="2" /><rect x="4" y="13" width="16" height="6.5" rx="2" /><path d="M8 7.75h.01M8 16.25h.01" /></svg>
)
const OpenLock = () => (
  <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><rect x="5" y="10.5" width="14" height="9.5" rx="2" /><path d="M8 10.5V8a4 4 0 0 1 7.6-1.7" /></svg>
)

export function SignInDesign({ web }: { web?: boolean }) {
  const [server, setServer] = useState('')
  const [local, setLocal] = useState(!!web)
  const [withPassword, setWithPassword] = useState(false)
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  useEffect(() => {
    if (web) return
    const t = setTimeout(() => setLocal(/192\.|10\.|100\.|localhost|\.local/.test(server)), 500)
    return () => clearTimeout(t)
  }, [server, web])
  const free = local && !withPassword
  const ready = free || ((web || !!server.trim()) && !!username.trim() && !!password)
  return (
    <Column>
      <form onSubmit={(e) => e.preventDefault()}>
        {!web && (
          <div className="auth-group" style={{ marginBottom: 12 }}>
            <label className="auth-row">
              <span className="ico"><ServerIcon /></span>
              <input placeholder="Server" aria-label="Server" value={server} autoFocus spellCheck={false} onChange={(e) => { setServer(e.target.value); setLocal(false); setWithPassword(false) }} />
            </label>
          </div>
        )}
        {free ? (
          <div className="auth-group auth-free" role="status">
            <span className="ico"><OpenLock /></span>
            <span><b>Sign in available</b>No password needed on this network.</span>
          </div>
        ) : <Credentials username={username} password={password} setUsername={setUsername} setPassword={setPassword} noFocus={!web && !withPassword} />}
        <div style={{ height: 20 }} />
        <button className="auth-button" disabled={!ready}>Sign in</button>
        {local && <button type="button" className="auth-other" onClick={() => setWithPassword(!withPassword)}>{withPassword ? 'Sign in without a password' : 'Use a username and password'}</button>}
      </form>
    </Column>
  )
}
