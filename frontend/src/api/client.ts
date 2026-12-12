// Minimal fetch wrapper: attaches the JWT, refreshes it once on 401, and
// normalises errors into Error objects with a useful message.

const TOKEN_KEY = 'ps.accessToken'
const REFRESH_KEY = 'ps.refreshToken'

export function getAccessToken() {
  return localStorage.getItem(TOKEN_KEY)
}

export function setTokens(access: string, refresh: string) {
  localStorage.setItem(TOKEN_KEY, access)
  localStorage.setItem(REFRESH_KEY, refresh)
}

export function clearTokens() {
  localStorage.removeItem(TOKEN_KEY)
  localStorage.removeItem(REFRESH_KEY)
}

export function hasSession() {
  return !!localStorage.getItem(REFRESH_KEY)
}

/** Raised on unrecoverable auth failure; AuthProvider listens and signs the user out. */
export const SESSION_EXPIRED_EVENT = 'ps:session-expired'

export class ApiError extends Error {
  constructor(
    public status: number,
    message: string,
  ) {
    super(message)
    this.name = 'ApiError'
  }
}

let refreshPromise: Promise<boolean> | null = null

/** Single-flight refresh: concurrent 401s share one refresh call. */
async function refreshTokens(): Promise<boolean> {
  if (refreshPromise) return refreshPromise
  refreshPromise = (async () => {
    const refreshToken = localStorage.getItem(REFRESH_KEY)
    if (!refreshToken) return false
    try {
      const res = await fetch('/api/auth/refresh', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken }),
      })
      if (!res.ok) return false
      const data = await res.json()
      setTokens(data.token, data.refreshToken)
      return true
    } catch {
      return false
    } finally {
      // Allow the next refresh attempt after this one settles
      setTimeout(() => (refreshPromise = null), 0)
    }
  })()
  return refreshPromise
}

async function parseError(res: Response): Promise<string> {
  try {
    const body = await res.json()
    // Prefer the specific field errors over the generic "validation errors" title
    if (body?.errors && typeof body.errors === 'object') {
      const messages = Object.values(body.errors as Record<string, string[]>).flat().filter(Boolean)
      if (messages.length) return messages.join(' ')
    }
    if (typeof body?.detail === 'string' && body.detail) return body.detail
    if (typeof body?.title === 'string' && body.title) return body.title
    if (typeof body === 'string') return body
    return JSON.stringify(body)
  } catch {
    return res.statusText || `Request failed (${res.status})`
  }
}

export async function api<T = unknown>(path: string, options: RequestInit = {}, retry = true): Promise<T> {
  const headers = new Headers(options.headers)
  const token = getAccessToken()
  if (token) headers.set('Authorization', `Bearer ${token}`)
  if (options.body && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json')

  const res = await fetch(path, { ...options, headers })

  if (res.status === 401 && retry && !path.startsWith('/api/auth/')) {
    const ok = await refreshTokens()
    if (ok) return api<T>(path, options, false)
    clearTokens()
    window.dispatchEvent(new Event(SESSION_EXPIRED_EVENT))
    throw new ApiError(401, 'Session expired. Please sign in again.')
  }

  if (!res.ok) throw new ApiError(res.status, await parseError(res))
  if (res.status === 204 || res.status === 205) return undefined as T
  return (await res.json()) as T
}
