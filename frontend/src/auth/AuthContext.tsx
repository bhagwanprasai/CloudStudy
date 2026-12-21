import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react'
import { api, clearTokens, getAccessToken, setTokens, SESSION_EXPIRED_EVENT, hasSession } from '../api/client'
import type { AuthResponse, UserDto } from '../api/types'

interface AuthContextValue {
  user: UserDto | null
  loading: boolean
  /** True when this session came from the deployment's single-user mode (no login screen). */
  singleUser: boolean
  login: (email: string, password: string) => Promise<void>
  register: (email: string, password: string, displayName: string) => Promise<void>
  logout: () => void
}

const AuthContext = createContext<AuthContextValue | null>(null)

const SINGLE_USER_KEY = 'ps.singleUser'

/** Single-deployment mode: ask AuthService for a local-user session (404 when disabled). */
async function acquireSingleUserSession(): Promise<UserDto | null> {
  try {
    const res = await fetch('/api/auth/single-user-session', { method: 'POST' })
    if (!res.ok) return null
    const data = (await res.json()) as AuthResponse
    setTokens(data.token, data.refreshToken)
    localStorage.setItem(SINGLE_USER_KEY, '1')
    return data.user
  } catch {
    return null
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<UserDto | null>(null)
  const [loading, setLoading] = useState(true)
  const [singleUser, setSingleUser] = useState(() => localStorage.getItem(SINGLE_USER_KEY) === '1')

  useEffect(() => {
    let cancelled = false
    async function restore() {
      if (!getAccessToken() && !hasSession()) {
        // No stored session: try single-deployment mode before showing a login screen.
        const localUser = await acquireSingleUserSession()
        if (!cancelled && localUser) { setUser(localUser); setSingleUser(true) }
        if (!cancelled) setLoading(false)
        return
      }
      try {
        const me = await api<UserDto>('/api/auth/me')
        if (!cancelled) setUser(me)
      } catch {
        clearTokens()
        // Stored session died: in single-user mode just mint a fresh local session.
        if (localStorage.getItem(SINGLE_USER_KEY) === '1') {
          const localUser = await acquireSingleUserSession()
          if (!cancelled && localUser) { setUser(localUser); setSingleUser(true) }
        }
      } finally {
        if (!cancelled) setLoading(false)
      }
    }
    restore()
    return () => { cancelled = true }
  }, [])

  useEffect(() => {
    const onExpired = () => {
      if (localStorage.getItem(SINGLE_USER_KEY) === '1') {
        // Stay logged in: transparently reacquire the local session (also refreshes `user`).
        acquireSingleUserSession().then(localUser => {
          if (localUser) { setUser(localUser); setSingleUser(true) }
          else setUser(null)
        })
      } else {
        setUser(null)
      }
    }
    window.addEventListener(SESSION_EXPIRED_EVENT, onExpired)
    return () => window.removeEventListener(SESSION_EXPIRED_EVENT, onExpired)
  }, [])

  const login = useCallback(async (email: string, password: string) => {
    const res = await api<AuthResponse>('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ email, password }),
    })
    setTokens(res.token, res.refreshToken)
    localStorage.removeItem(SINGLE_USER_KEY)
    setSingleUser(false)
    setUser(res.user)
  }, [])

  const register = useCallback(async (email: string, password: string, displayName: string) => {
    const res = await api<AuthResponse>('/api/auth/register', {
      method: 'POST',
      body: JSON.stringify({ email, password, displayName: displayName || undefined }),
    })
    setTokens(res.token, res.refreshToken)
    localStorage.removeItem(SINGLE_USER_KEY)
    setSingleUser(false)
    setUser(res.user)
  }, [])

  const logout = useCallback(() => {
    const refreshToken = localStorage.getItem('ps.refreshToken')
    if (refreshToken) {
      api('/api/auth/logout', { method: 'POST', body: JSON.stringify({ refreshToken }) }).catch(() => {})
    }
    clearTokens()
    localStorage.removeItem(SINGLE_USER_KEY)
    setSingleUser(false)
    setUser(null)
  }, [])

  return (
    <AuthContext.Provider value={{ user, loading, singleUser, login, register, logout }}>
      {children}
    </AuthContext.Provider>
  )
}

export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used within AuthProvider')
  return ctx
}
