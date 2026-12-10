import { useId, useState, type FormEvent } from 'react'
import { useAuth } from '../auth/useAuth'
import { ApiError } from '../auth/authApi'
import { loginErrorMessage } from '../auth/messages'
import { countryCodes, toInternational } from '../auth/phone'
import { ServerStatus } from '../components/ServerStatus'

export function LoginPage({ notice }: { notice?: string }) {
  const { login } = useAuth()
  const [countryCode, setCountryCode] = useState<string>(countryCodes[0].code)
  const [number, setNumber] = useState('')
  const [password, setPassword] = useState('')
  const [keepSignedIn, setKeepSignedIn] = useState(true)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [showPassword, setShowPassword] = useState(false)
  const [wrongPassword, setWrongPassword] = useState(false)
  const passwordId = useId()

  async function handleSubmit(event: FormEvent) {
    event.preventDefault()
    const phone = toInternational(countryCode, number)
    if (!phone) {
      setError('Enter your phone number.')
      return
    }
    if (!password) {
      setError('Enter your password.')
      return
    }
    setError(null)
    setWrongPassword(false)
    setSubmitting(true)
    try {
      await login(phone, password, keepSignedIn)
    } catch (e) {
      setError(loginErrorMessage(e))
      // The server never says how many tries are left (that would reveal which numbers have accounts), so state the rule.
      // Never a lock: after 5 wrong passwords in a row only a 1-minute wait (PRD 17.3, 2026-12-08).
      setWrongPassword(e instanceof ApiError && (e.code === 'INVALID_CREDENTIALS' || e.code === 'WAIT_BEFORE_RETRY'))
      setPassword('')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <main className="shell auth">
      <header className="auth-header">
        {/* The logo already shows the name; the heading stays for screen readers. */}
        <img className="brand-mark large" src="/logo.png" alt="" width={144} height={144} />
        <h1 className="visually-hidden">ALNoor</h1>
        <p className="subtitle">Online Quran Classroom – Teacher</p>
      </header>

      <section className="card">
        <h2>Sign in</h2>
        {notice && (
          <p className="notice" role="status">
            {notice}
          </p>
        )}
        <form onSubmit={handleSubmit} className="form" noValidate>
          <div className="phone-row">
            <label>
              Country
              <select value={countryCode} onChange={(e) => setCountryCode(e.target.value)}>
                {countryCodes.map((c) => (
                  <option key={c.code} value={c.code}>
                    {c.label}
                  </option>
                ))}
              </select>
            </label>
            <label>
              Phone number
              <input
                type="tel"
                inputMode="tel"
                autoComplete="tel-national"
                value={number}
                onChange={(e) => setNumber(e.target.value)}
                maxLength={20}
              />
            </label>
          </div>
          <div className="password-field">
            <label htmlFor={passwordId}>Password</label>
            <div className="password-input">
              <input
                id={passwordId}
                type={showPassword ? 'text' : 'password'}
                autoComplete="current-password"
                autoCapitalize="none"
                autoCorrect="off"
                spellCheck={false}
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                maxLength={128}
              />
              <button
                type="button"
                className="secondary small"
                aria-label={showPassword ? 'Hide password' : 'Show password'}
                aria-pressed={showPassword}
                aria-controls={passwordId}
                onClick={() => setShowPassword((v) => !v)}
              >
                {showPassword ? 'Hide' : 'Show'}
              </button>
            </div>
          </div>
          <div className="keep-signed-in">
            <label className="check">
              <input type="checkbox" checked={keepSignedIn} onChange={(e) => setKeepSignedIn(e.target.checked)} aria-describedby="keep-signed-in-hint" />
              Keep me signed in on this device
            </label>
            <p id="keep-signed-in-hint" className="hint">
              {keepSignedIn ? 'You stay signed in for 30 days.' : 'You are signed out when you close the browser. Use this on a shared computer.'}
            </p>
          </div>
          {error && (
            <p className="error" role="alert">
              {error}
            </p>
          )}
          {wrongPassword && (
            <p className="hint lockout-hint">
              Check each character: capital letters, spaces and numbers all count. Tap Show to see what you typed. After 5
              wrong passwords in a row you need to wait 1 minute between tries.
            </p>
          )}
          <button type="submit" disabled={submitting}>
            {submitting ? 'Signing in…' : 'Sign in'}
          </button>
          <p className="hint">Forgot your password? Ask the person who manages ALNoor to reset it.</p>
        </form>
      </section>

      <ServerStatus />
    </main>
  )
}
