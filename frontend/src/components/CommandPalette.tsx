import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'
import { MODULES } from '../modules/registry'

interface PaletteItem {
  label: string
  icon: string
  path: string
  hint?: string
}

const QUICK_ACTIONS: PaletteItem[] = [
  { label: 'Add a task', icon: '✓', path: '/tasks', hint: 'Quick action' },
  { label: 'New event', icon: '▦', path: '/calendar', hint: 'Quick action' },
  { label: 'New note', icon: '✎', path: '/notes', hint: 'Quick action' },
  { label: 'Start a focus session', icon: '◔', path: '/pomodoro', hint: 'Quick action' },
  { label: "Today's calendar", icon: '▦', path: '/calendar', hint: 'Quick action' },
  { label: 'View insights & score', icon: '📊', path: '/insights', hint: 'Quick action' },
]

export default function CommandPalette() {
  const navigate = useNavigate()
  const { user } = useAuth()
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState('')
  const [active, setActive] = useState(0)
  const [health, setHealth] = useState<Record<string, string> | null>(null)
  const healthFetchedRef = useRef(false)

  // On first open, reset state and fetch /health once (cached in state).
  // Until it answers (or if it fails) health stays null and all entries show.
  useEffect(() => {
    if (!open) return
    setQuery('')
    setActive(0)
    if (healthFetchedRef.current) return
    healthFetchedRef.current = true
    fetch('/health')
      .then(r => (r.ok ? r.json() : null))
      .then((data: { services?: Record<string, string> } | null) => {
        if (data?.services) setHealth(data.services)
      })
      .catch(() => { /* keep all entries visible */ })
  }, [open])

  const items = useMemo<PaletteItem[]>(() => {
    const moduleItems = MODULES
      .filter(m => !m.service || !health || health[m.service] === 'Healthy')
      .map(m => ({ label: m.label, icon: m.icon, path: m.path }))
    return [...moduleItems, ...QUICK_ACTIONS]
  }, [health])

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase()
    if (!q) return items
    return items.filter(item =>
      item.label.toLowerCase().includes(q) ||
      (item.hint?.toLowerCase().includes(q) ?? false) ||
      item.path.toLowerCase().includes(q),
    )
  }, [items, query])

  const clampedActive = filtered.length ? Math.min(active, filtered.length - 1) : 0

  // Global Ctrl/Cmd+K toggle and Esc close. Arrow/Enter are handled here too
  // when the event didn't come from the input (the input handles its own).
  useEffect(() => {
    function onKeyDown(e: KeyboardEvent) {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        if (!user) return
        if (open) {
          setOpen(false)
          setQuery('')
          setActive(0)
        } else {
          setOpen(true)
        }
      } else if (e.key === 'Escape') {
        setOpen(false)
        setQuery('')
        setActive(0)
      } else if (open && (e.target as HTMLElement | null)?.tagName !== 'INPUT') {
        if (e.key === 'ArrowDown') {
          e.preventDefault()
          if (filtered.length) setActive(prev => (prev + 1) % filtered.length)
        } else if (e.key === 'ArrowUp') {
          e.preventDefault()
          if (filtered.length) setActive(prev => (prev - 1 + filtered.length) % filtered.length)
        } else if (e.key === 'Enter') {
          e.preventDefault()
          const item = filtered[clampedActive]
          if (item) {
            setOpen(false)
            setQuery('')
            setActive(0)
            navigate(item.path)
          }
        }
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [open, user, filtered, clampedActive, navigate])

  function close() {
    setOpen(false)
    setQuery('')
    setActive(0)
  }

  function activate(item: PaletteItem) {
    close()
    navigate(item.path)
  }

  if (!user || !open) return null

  return (
    <div
      style={{
        position: 'fixed',
        inset: 0,
        background: 'rgba(8,10,20,.55)',
        backdropFilter: 'blur(2px)',
        display: 'flex',
        justifyContent: 'center',
        alignItems: 'flex-start',
        paddingTop: '12vh',
        zIndex: 80,
      }}
      onClick={e => { if (e.target === e.currentTarget) close() }}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-label="Command palette"
        style={{
          width: 'min(560px, 92vw)',
          background: 'var(--surface)',
          border: '1px solid var(--border)',
          borderRadius: 16,
          boxShadow: 'var(--shadow)',
          overflow: 'hidden',
        }}
      >
        <input
          autoFocus
          value={query}
          placeholder="Jump to a page…"
          onChange={e => { setQuery(e.target.value); setActive(0) }}
          onKeyDown={e => {
            if (e.key === 'ArrowDown') {
              e.preventDefault()
              if (filtered.length) setActive(prev => (prev + 1) % filtered.length)
            } else if (e.key === 'ArrowUp') {
              e.preventDefault()
              if (filtered.length) setActive(prev => (prev - 1 + filtered.length) % filtered.length)
            } else if (e.key === 'Enter') {
              e.preventDefault()
              const item = filtered[clampedActive]
              if (item) activate(item)
            }
          }}
          style={{
            width: '100%',
            boxSizing: 'border-box',
            background: 'transparent',
            border: 0,
            borderBottom: '1px solid var(--border)',
            color: 'var(--text)',
            fontSize: 16,
            fontFamily: 'inherit',
            padding: '14px 16px',
            outline: 'none',
          }}
        />
        <div style={{ maxHeight: 'min(320px, 55vh)', overflowY: 'auto', padding: 8 }}>
          {filtered.length === 0 ? (
            <div style={{ padding: '20px 16px', color: 'var(--text-dim)', textAlign: 'center', fontSize: 14 }}>
              No matches
            </div>
          ) : (
            filtered.map((item, i) => (
              <button
                key={`${item.path}:${item.label}:${i}`}
                type="button"
                role="option"
                aria-selected={i === clampedActive}
                onMouseEnter={() => setActive(i)}
                onClick={() => activate(item)}
                style={{
                  display: 'flex',
                  alignItems: 'center',
                  gap: 12,
                  width: '100%',
                  boxSizing: 'border-box',
                  padding: '10px 12px',
                  border: 0,
                  borderRadius: 10,
                  background: i === clampedActive ? 'var(--accent-soft)' : 'transparent',
                  color: 'var(--text)',
                  fontFamily: 'inherit',
                  fontSize: 15,
                  textAlign: 'left',
                  cursor: 'pointer',
                }}
              >
                <span style={{ width: 24, flexShrink: 0, textAlign: 'center', color: 'var(--text-dim)' }}>
                  {item.icon}
                </span>
                <span style={{ flex: 1 }}>{item.label}</span>
                {item.hint && (
                  <span style={{ color: 'var(--text-dim)', fontSize: 12, flexShrink: 0 }}>{item.hint}</span>
                )}
              </button>
            ))
          )}
        </div>
      </div>
    </div>
  )
}
