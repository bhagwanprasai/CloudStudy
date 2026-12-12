import { useCallback, useEffect, useState } from 'react'
import * as signalR from '@microsoft/signalr'
import { api, getAccessToken, ApiError } from '../api/client'
import type { NextSession, PomodoroSession, PomodoroStats } from '../api/types'

const TYPE_LABEL: Record<string, string> = {
  Focus: 'Focus',
  ShortBreak: 'Short break',
  LongBreak: 'Long break',
}

function formatClock(totalSeconds: number) {
  const s = Math.max(0, Math.floor(totalSeconds))
  return `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`
}

export default function PomodoroPage() {
  const [session, setSession] = useState<PomodoroSession | null>(null)
  const [next, setNext] = useState<NextSession | null>(null)
  const [stats, setStats] = useState<PomodoroStats | null>(null)
  const [now, setNow] = useState(() => Date.now())
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)
  const tz = Intl.DateTimeFormat().resolvedOptions().timeZone

  const loadStats = useCallback(async () => {
    try {
      setStats(await api<PomodoroStats>(`/api/pomodoro/stats?tz=${encodeURIComponent(tz)}`))
    } catch { /* stats are decorative */ }
  }, [tz])

  const loadNext = useCallback(async () => {
    try {
      setNext(await api<NextSession>('/api/pomodoro/next'))
    } catch { /* ignore */ }
  }, [])

  const loadCurrent = useCallback(async () => {
    try {
      const s = await api<PomodoroSession | null>('/api/pomodoro/current')
      setSession(s ?? null)
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load timer')
    }
  }, [])

  useEffect(() => {
    loadCurrent(); loadNext(); loadStats()
  }, [loadCurrent, loadNext, loadStats])

  // Live updates over SignalR (server pushes TimerUpdated / SessionCompleted)
  useEffect(() => {
    const connection = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/pomodoro', { accessTokenFactory: () => getAccessToken() ?? '' })
      .withAutomaticReconnect()
      .build()

    connection.on('TimerUpdated', (s: PomodoroSession | null) => {
      setSession(s)
      if (!s) { loadNext(); loadStats() }
    })
    connection.on('SessionCompleted', (s: PomodoroSession) => {
      setSession(s)
      setToast(s.type === 'Focus' ? 'Focus session complete — take a break!' : 'Break over — ready to focus?')
      loadStats(); loadNext()
    })

    connection.start().catch(() => setError('Live updates unavailable (real-time connection failed)'))
    return () => { connection.stop() }
  }, [loadNext, loadStats])

  // Tick while running so the countdown animates between server pushes
  const running = session?.status === 'Running'
  useEffect(() => {
    if (!running) return
    const id = setInterval(() => setNow(Date.now()), 250)
    return () => clearInterval(id)
  }, [running])

  useEffect(() => {
    if (!toast) return
    const id = setTimeout(() => setToast(null), 4000)
    return () => clearTimeout(id)
  }, [toast])

  async function act(action: 'start' | 'pause' | 'resume' | 'complete' | 'cancel') {
    setBusy(true)
    setError(null)
    try {
      const updated = await api<PomodoroSession | undefined>(`/api/pomodoro/${action}`, {
        method: 'POST',
        ...(action === 'start' ? { body: '{}' } : {}),
      })
      // start/pause/resume return the live session; complete/cancel end it
      if (action === 'start' || action === 'pause' || action === 'resume') setSession(updated ?? null)
      else setSession(null)
      await Promise.all([loadNext(), loadStats()])
    } catch (err) {
      setError(err instanceof ApiError ? err.message : `Could not ${action}`)
    } finally {
      setBusy(false)
    }
  }

  const remaining = session
    ? session.status === 'Running' && session.endsAt
      ? Math.max(0, (new Date(session.endsAt).getTime() - now) / 1000)
      : session.remainingSeconds
    : 0
  const total = session?.plannedSeconds ?? 1
  const progress = session ? remaining / total : 0
  const radius = 96
  const circumference = 2 * Math.PI * radius

  const maxDay = Math.max(1, ...(stats?.last7Days.map(d => d.focusMinutes) ?? [1]))

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Pomodoro</h1>
          <div className="sub">{next ? `Up next: ${TYPE_LABEL[next.type]} · ${next.minutes} min` : 'Focus timer'}</div>
        </div>
      </div>

      {error && <div className="error-banner">{error}</div>}

      <div className="pomo-wrap">
        <div className="card timer-card">
          <div className="timer-center" style={{ width: 240, height: 240 }}>
            <svg width="240" height="240" className="ring" viewBox="0 0 240 240" role="timer" aria-label={`Time remaining ${formatClock(remaining)}`}>
              <circle className="ring-bg" cx="120" cy="120" r={radius} strokeWidth="12" fill="none" />
              <circle
                className="ring-fg" cx="120" cy="120" r={radius} strokeWidth="12" fill="none"
                strokeDasharray={circumference}
                strokeDashoffset={circumference * (1 - progress)}
              />
            </svg>
            <div className="timer-inner">
              <div className="timer-type">{session ? TYPE_LABEL[session.type] : 'Ready'}</div>
              <div className="timer-time">{session ? formatClock(remaining) : formatClock((next?.minutes ?? 25) * 60)}</div>
              {session?.taskTitle && <div className="sub" style={{ fontSize: 12, maxWidth: 180, textAlign: 'center' }}>{session.taskTitle}</div>}
            </div>
          </div>

          <div className="timer-controls">
            {!session && (
              <button className="btn btn-primary" style={{ padding: '12px 34px', fontSize: 15 }} disabled={busy} onClick={() => act('start')}>
                Start {next ? TYPE_LABEL[next.type].toLowerCase() : 'focus'}
              </button>
            )}
            {session?.status === 'Running' && (
              <>
                <button className="btn btn-ghost" style={{ padding: '12px 22px' }} disabled={busy} onClick={() => act('pause')}>Pause</button>
                <button className="btn btn-primary" style={{ padding: '12px 22px' }} disabled={busy} onClick={() => act('complete')}>Done early</button>
              </>
            )}
            {session?.status === 'Paused' && (
              <>
                <button className="btn btn-primary" style={{ padding: '12px 26px' }} disabled={busy} onClick={() => act('resume')}>Resume</button>
                <button className="btn btn-ghost" disabled={busy} onClick={() => act('cancel')}>Cancel</button>
                <button className="btn btn-ghost" disabled={busy} onClick={() => act('complete')}>Complete</button>
              </>
            )}
          </div>
        </div>

        <div className="card side-panel">
          <h3>Today</h3>
          {stats ? (
            <>
              <div className="stat-grid">
                <div className="stat"><b>{stats.todayFocusSessions}</b><span>sessions today</span></div>
                <div className="stat"><b>{stats.todayFocusMinutes}m</b><span>focused today</span></div>
                <div className="stat"><b>{stats.currentStreakDays}d</b><span>current streak</span></div>
                <div className="stat"><b>{Math.round(stats.todayGoalProgress * 100)}%</b><span>of daily goal ({stats.dailyGoal})</span></div>
              </div>

              <h3 style={{ marginTop: 18 }}>Last 7 days</h3>
              <div className="bar-chart" aria-hidden="true">
                {stats.last7Days.map(d => (
                  <div key={d.date} style={{ flex: 1, display: 'flex', flexDirection: 'column', justifyContent: 'flex-end' }}>
                    <div className="bar" style={{ height: `${(d.focusMinutes / maxDay) * 72 + 3}px` }} title={`${d.focusMinutes} min`} />
                    <div className="bar-label">{new Date(d.date).toLocaleDateString(undefined, { weekday: 'short' })}</div>
                  </div>
                ))}
              </div>

              {stats.topTasks.length > 0 && (
                <>
                  <h3 style={{ marginTop: 18 }}>Top focus tasks</h3>
                  {stats.topTasks.map(t => (
                    <div key={t.taskId} style={{ display: 'flex', justifyContent: 'space-between', gap: 8, fontSize: 13, padding: '5px 0', borderBottom: '1px solid var(--border)' }}>
                      <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{t.taskTitle ?? 'Untitled task'}</span>
                      <span className="muted">{t.focusMinutes}m</span>
                    </div>
                  ))}
                </>
              )}
            </>
          ) : (
            <p className="muted">Loading stats…</p>
          )}
        </div>
      </div>

      {toast && <div className="toast">{toast}</div>}
    </>
  )
}
