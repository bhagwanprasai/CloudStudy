import { Fragment, useEffect, useState } from 'react'
import { NavLink, Outlet, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'
import { getTheme, toggleTheme, type Theme } from '../theme'
import { MODULES, type ModuleDef } from '../modules/registry'

export default function Layout() {
  const { user, logout, singleUser } = useAuth()
  const navigate = useNavigate()
  const [theme, setThemeState] = useState<Theme>(() => getTheme())
  // Optional modules (compose profiles) hide their nav entry when their service
  // isn't Healthy. The gateway's aggregated /health lists every cluster's status;
  // until it answers we show everything (core-first fallback).
  const [healthy, setHealthy] = useState<Set<string> | null>(null)
  useEffect(() => {
    let cancelled = false
    fetch('/health')
      .then(r => (r.ok ? r.json() : null))
      .then((data: { services?: Record<string, string> } | null) => {
        if (cancelled || !data?.services) return
        setHealthy(new Set(Object.entries(data.services)
          .filter(([, status]) => status === 'Healthy')
          .map(([id]) => id)))
      })
      .catch(() => { /* keep all entries visible */ })
    return () => { cancelled = true }
  }, [])
  const nav = MODULES.filter(m => !m.service || healthy === null || healthy.has(m.service))
  // Group the (already health-filtered) entries: ungrouped first, then each
  // named group in a fixed order; empty groups render no label.
  const GROUP_ORDER = ['Plan', 'Focus', 'Capture', 'Progress']
  const navSections: { label?: string; items: ModuleDef[] }[] = [
    { items: nav.filter(m => !m.group) },
    ...GROUP_ORDER.map(label => ({ label, items: nav.filter(m => m.group === label) })),
  ].filter(section => section.items.length > 0)
  const renderNavItem = (item: ModuleDef) => (
    <NavLink key={item.path} to={item.path} end={item.path === '/'} className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}>
      <span className="nav-icon">{item.icon}</span>
      {item.label}
    </NavLink>
  )
  const initial = (user?.displayName || user?.email || '?').trim().charAt(0).toUpperCase()

  return (
    <div className="shell">
      <aside className="sidebar">
        <div className="brand">
          <div className="brand-badge">✓</div>
          <div>
            <b>Productivity Suite</b>
            <span>self-hosted</span>
          </div>
        </div>

        <nav className="sidebar-nav" aria-label="Primary">
          {navSections.map(section => (
            <Fragment key={section.label ?? ''}>
              {section.label && <div className="nav-group-label">{section.label}</div>}
              {section.items.map(renderNavItem)}
            </Fragment>
          ))}
        </nav>

        <div className="sidebar-foot">
          <div className="user-chip">
            <div className="avatar">{initial}</div>
            <div style={{ minWidth: 0 }}>
              <div className="user-name">{user?.displayName || 'Account'}</div>
              <small>{user?.email}</small>
            </div>
          </div>
          <button className="ghost-btn theme-toggle" onClick={() => setThemeState(toggleTheme())}
            aria-label={theme === 'dark' ? 'Switch to light mode' : 'Switch to dark mode'}>
            <span aria-hidden="true">{theme === 'dark' ? '☀️' : '🌙'}</span>
            {theme === 'dark' ? 'Light mode' : 'Dark mode'}
          </button>
          {!singleUser && (
            <button
              className="ghost-btn signout-btn"
              onClick={() => {
                logout()
                navigate('/login')
              }}
            >
              Sign out
            </button>
          )}
        </div>
      </aside>

      <main className="content">
        <Outlet />
      </main>
    </div>
  )
}
