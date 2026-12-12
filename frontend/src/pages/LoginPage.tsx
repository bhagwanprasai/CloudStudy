import { useState, type FormEvent } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'
import { ApiError } from '../api/client'

export default function LoginPage() {
  const { login, register } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const [mode, setMode] = useState<'login' | 'register'>('login')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const from = (location.state as { from?: { pathname: string } } | null)?.from?.pathname ?? '/tasks'

  async function onSubmit(e: FormEvent) {
    e.preventDefault()
    setError(null)
    setBusy(true)
    try {
      if (mode === 'login') await login(email.trim(), password)
      else await register(email.trim(), password, displayName.trim())
      navigate(from, { replace: true })
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Something went wrong. Please try again.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="auth-wrap">
      <div className="auth-art">
        <div style={{ fontSize: 44 }}>✓</div>
        <h1>Everything you need to stay on top of your day.</h1>
        <p>Tasks, calendar, markdown notes and a focus timer — running on your own machine, with your data staying on your hardware.</p>
        <div className="auth-points">
          <div className="auth-point"><span>✓</span> Tasks that sync onto your calendar automatically</div>
          <div className="auth-point"><span>✓</span> Notes with instant full-text search</div>
          <div className="auth-point"><span>✓</span> Pomodoro focus timer with streaks and stats</div>
          <div className="auth-point"><span>✓</span> One Docker Compose file. One command. Yours.</div>
        </div>
      </div>

      <div className="auth-panel">
        <form className="card auth-card" onSubmit={onSubmit}>
          <h2 style={{ marginTop: 0 }}>{mode === 'login' ? 'Welcome back' : 'Create your account'}</h2>
          {error && <div className="error-banner">{error}</div>}

          {mode === 'register' && (
            <>
              <label className="field" htmlFor="name">Display name</label>
              <input id="name" className="input" value={displayName} onChange={e => setDisplayName(e.target.value)}
                placeholder="Ada Lovelace" autoComplete="name" style={{ marginBottom: 12 }} />
            </>
          )}

          <label className="field" htmlFor="email">Email</label>
          <input id="email" className="input" type="email" required value={email}
            onChange={e => setEmail(e.target.value)} placeholder="you@example.com"
            autoComplete="email" style={{ marginBottom: 12 }} />

          <label className="field" htmlFor="password">Password</label>
          <input id="password" className="input" type="password" required minLength={mode === 'register' ? 8 : 1}
            value={password} onChange={e => setPassword(e.target.value)}
            placeholder={mode === 'register' ? '8+ chars, with upper & lower case and a digit' : '••••••••'}
            autoComplete={mode === 'login' ? 'current-password' : 'new-password'} />

          <button className="btn btn-primary" type="submit" disabled={busy}
            style={{ width: '100%', marginTop: 16, padding: '11px 14px', fontSize: 14 }}>
            {busy ? 'Please wait…' : mode === 'login' ? 'Sign in' : 'Create account'}
          </button>

          <div className="auth-switch">
            {mode === 'login' ? (
              <>New here?{' '}
                <button type="button" onClick={() => { setMode('register'); setError(null) }}>Create an account</button>
              </>
            ) : (
              <>Already have an account?{' '}
                <button type="button" onClick={() => { setMode('login'); setError(null) }}>Sign in</button>
              </>
            )}
          </div>
        </form>
      </div>
    </div>
  )
}
