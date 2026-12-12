import { NavLink, Outlet, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthContext'

const NAV = [
  { to: '/tasks', label: 'Tasks', icon: '✓' },
  { to: '/calendar', label: 'Calendar', icon: '▦' },
  { to: '/notes', label: 'Notes', icon: '✎' },
  { to: '/pomodoro', label: 'Pomodoro', icon: '◔' },
]

export default function Layout() {
  const { user, logout } = useAuth()
  const navigate = useNavigate()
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

        {NAV.map(item => (
          <NavLink key={item.to} to={item.to} className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}>
            <span className="nav-icon">{item.icon}</span>
            {item.label}
          </NavLink>
        ))}

        <div className="sidebar-foot">
          <div className="user-chip">
            <div className="avatar">{initial}</div>
            <div style={{ minWidth: 0 }}>
              <div style={{ color: '#fff', fontSize: 13, fontWeight: 600 }}>{user?.displayName || 'Account'}</div>
              <small>{user?.email}</small>
            </div>
          </div>
          <button
            className="ghost-btn"
            onClick={() => {
              logout()
              navigate('/login')
            }}
          >
            Sign out
          </button>
        </div>
      </aside>

      <main className="content">
        <Outlet />
      </main>
    </div>
  )
}
