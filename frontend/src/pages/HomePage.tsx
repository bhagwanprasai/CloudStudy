import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api, ApiError } from '../api/client'
import type {
  Note, Occurrence, PagedResult, PomodoroStats, ReviewCard, Routine, StudyStats,
  Task, TaskAnalytics, TaskStats, WorkoutSession, WorkoutStats,
} from '../api/types'
import DailyQuote from '../components/DailyQuote'
import Ring from '../components/charts/Ring'
import { computeScore } from '../lib/score'

interface AgendaDay { date: string; items: Occurrence[] }

interface WeatherData {
  place: string
  temp: number
  feelsLike: number
  humidity: number
  wind: number
  code: number
  todayMax: number
  todayMin: number
  todayPrecip: number | null
  tomorrowMax: number
  tomorrowMin: number
  tomorrowCode: number
  tomorrowPrecip: number | null
}

// WMO weather codes (Open-Meteo) -> label + icon
const WMO: Record<number, { icon: string; label: string }> = {
  0: { icon: '☀️', label: 'Clear sky' },
  1: { icon: '🌤️', label: 'Mainly clear' },
  2: { icon: '⛅', label: 'Partly cloudy' },
  3: { icon: '☁️', label: 'Overcast' },
  45: { icon: '🌫️', label: 'Fog' }, 48: { icon: '🌫️', label: 'Rime fog' },
  51: { icon: '🌦️', label: 'Light drizzle' }, 53: { icon: '🌦️', label: 'Drizzle' }, 55: { icon: '🌦️', label: 'Dense drizzle' },
  56: { icon: '🌦️', label: 'Freezing drizzle' }, 57: { icon: '🌦️', label: 'Freezing drizzle' },
  61: { icon: '🌧️', label: 'Slight rain' }, 63: { icon: '🌧️', label: 'Rain' }, 65: { icon: '🌧️', label: 'Heavy rain' },
  66: { icon: '🌧️', label: 'Freezing rain' }, 67: { icon: '🌧️', label: 'Freezing rain' },
  71: { icon: '🌨️', label: 'Light snow' }, 73: { icon: '🌨️', label: 'Snow' }, 75: { icon: '🌨️', label: 'Heavy snow' },
  77: { icon: '🌨️', label: 'Snow grains' },
  80: { icon: '🌦️', label: 'Light showers' }, 81: { icon: '🌧️', label: 'Rain showers' }, 82: { icon: '🌧️', label: 'Violent showers' },
  85: { icon: '🌨️', label: 'Snow showers' }, 86: { icon: '🌨️', label: 'Snow showers' },
  95: { icon: '⛈️', label: 'Thunderstorm' }, 96: { icon: '⛈️', label: 'Thunderstorm + hail' }, 99: { icon: '⛈️', label: 'Thunderstorm + hail' },
}
const wmo = (code: number) => WMO[code] ?? { icon: '🌤️', label: 'Unknown' }

const pad2 = (n: number) => String(n).padStart(2, '0')
const localDateStr = (d: Date) => `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`
const WEATHER_CACHE_KEY = 'ps.weatherCoords'
const WEATHER_CACHE_MS = 30 * 60_000

const SOURCE_ICON: Record<string, string> = { Task: '✓ ', Study: '🎓 ', Workout: '🏋 ' }
const SOURCE_LABEL: Record<string, string> = { Task: 'task', Study: 'study', Workout: 'workout', Manual: 'event' }

const safe = <T,>(p: Promise<T>): Promise<T | null> => p.catch(() => null)

export default function HomePage() {
  const navigate = useNavigate()
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [todayTasks, setTodayTasks] = useState<Task[]>([])
  const [taskStats, setTaskStats] = useState<TaskStats | null>(null)
  const [agenda, setAgenda] = useState<Occurrence[]>([])
  const [pomo, setPomo] = useState<PomodoroStats | null>(null)
  const [notes, setNotes] = useState<Note[]>([])
  const [noteTotal, setNoteTotal] = useState(0)
  const [studyStats, setStudyStats] = useState<StudyStats | null>(null)
  const [studyCards, setStudyCards] = useState<ReviewCard[]>([])
  const [tomorrowTasks, setTomorrowTasks] = useState<Task[]>([])
  const [tomorrowAgenda, setTomorrowAgenda] = useState<Occurrence[]>([])
  const [routineTemplates, setRoutineTemplates] = useState<Routine[]>([])
  const [weather, setWeather] = useState<WeatherData | null>(null)
  const [weatherBusy, setWeatherBusy] = useState(false)
  const [notifyPermission, setNotifyPermission] = useState<NotificationPermission | 'unsupported'>(
    typeof Notification === 'undefined' ? 'unsupported' : Notification.permission)
  const [workoutStats, setWorkoutStats] = useState<WorkoutStats | null>(null)
  const [plannedWorkouts, setPlannedWorkouts] = useState<WorkoutSession[]>([])
  const [taskAnalytics, setTaskAnalytics] = useState<TaskAnalytics | null>(null)

  const tz = Intl.DateTimeFormat().resolvedOptions().timeZone
  const now = new Date()
  const greeting = now.getHours() < 12 ? 'Good morning' : now.getHours() < 18 ? 'Good afternoon' : 'Good evening'

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    const tomorrowDate = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1)
    const dayAfter = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 2)
    const tmwFrom = tomorrowDate.toISOString()
    const tmwTo = new Date(dayAfter.getTime() - 1000).toISOString()
    const [tasks, tStats, ag, pom, notePage, sStats, sCards, wStats, wPlanned, tmwTasks, routinesList, tAnalytics] = await Promise.all([
      safe(api<Task[]>(`/api/tasks/today?tz=${encodeURIComponent(tz)}`)),
      safe(api<TaskStats>(`/api/tasks/stats?tz=${encodeURIComponent(tz)}`)),
      safe(api<AgendaDay[]>(`/api/calendar/agenda?days=2&tz=${encodeURIComponent(tz)}`)),
      safe(api<PomodoroStats>(`/api/pomodoro/stats?tz=${encodeURIComponent(tz)}&days=30`)),
      safe(api<PagedResult<Note>>('/api/notes?view=Active&pageSize=5')),
      safe(api<StudyStats>(`/api/study/stats?tz=${encodeURIComponent(tz)}`)),
      safe(api<ReviewCard[]>('/api/study/cards')),
      safe(api<WorkoutStats>('/api/workout/stats')),
      safe(api<WorkoutSession[]>('/api/workout/sessions?status=Planned')),
      safe(api<PagedResult<Task>>(`/api/tasks?dueFrom=${encodeURIComponent(tmwFrom)}&dueTo=${encodeURIComponent(tmwTo)}&pageSize=100&sortBy=dueDate`)),
      safe(api<Routine[]>('/api/tasks/routines')),
      safe(api<TaskAnalytics>(`/api/tasks/analytics?days=30&tz=${encodeURIComponent(tz)}`)),
    ])
    if (!tasks && !pom && !notePage) {
      setError('Could not load your day — is the stack healthy? (check /health)')
    }
    setTodayTasks(tasks ?? [])
    setTaskStats(tStats)
    // Agenda only returns days that have items — match by date, not by index.
    setAgenda(ag?.find(d => d.date === localDateStr(now))?.items ?? [])
    setTomorrowAgenda(ag?.find(d => d.date === localDateStr(tomorrowDate))?.items ?? [])
    setTomorrowTasks((tmwTasks?.items ?? []).filter(t =>
      t.status !== 'Done' && t.status !== 'Cancelled' && !t.tags.includes('study-review')))
    setRoutineTemplates(routinesList ?? [])
    setPomo(pom)
    setNotes(notePage?.items ?? [])
    setNoteTotal(notePage?.totalCount ?? 0)
    setStudyStats(sStats)
    setStudyCards(sCards ?? [])
    setWorkoutStats(wStats)
    setTaskAnalytics(tAnalytics)
    setPlannedWorkouts((wPlanned ?? []).sort((a, b) => +new Date(a.scheduledAt) - +new Date(b.scheduledAt)))
    setLoading(false)
  }, [tz])

  useEffect(() => { load() }, [load])

  const fetchWeather = useCallback(async (lat: number, lon: number, place: string): Promise<WeatherData | null> => {
    try {
      const url = `https://api.open-meteo.com/v1/forecast?latitude=${lat}&longitude=${lon}`
        + '&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m'
        + '&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max'
        + '&forecast_days=2&timezone=auto'
      const res = await fetch(url)
      if (!res.ok) return null
      const d = await res.json()
      return {
        place,
        temp: d.current.temperature_2m,
        feelsLike: d.current.apparent_temperature,
        humidity: d.current.relative_humidity_2m,
        wind: d.current.wind_speed_10m,
        code: d.current.weather_code,
        todayMax: d.daily.temperature_2m_max[0],
        todayMin: d.daily.temperature_2m_min[0],
        todayPrecip: d.daily.precipitation_probability_max?.[0] ?? null,
        tomorrowMax: d.daily.temperature_2m_max[1],
        tomorrowMin: d.daily.temperature_2m_min[1],
        tomorrowCode: d.daily.weather_code[1],
        tomorrowPrecip: d.daily.precipitation_probability_max?.[1] ?? null,
      }
    } catch {
      return null
    }
  }, [])

  const loadWeather = useCallback(async () => {
    // 1) Fresh cached coordinates (from a previous "My location" tap) — no prompt, no geo-IP call.
    try {
      const cached = JSON.parse(localStorage.getItem(WEATHER_CACHE_KEY) ?? 'null') as
        { lat: number; lon: number; place: string; at: number } | null
      if (cached && Date.now() - cached.at < WEATHER_CACHE_MS) {
        setWeather(await fetchWeather(cached.lat, cached.lon, cached.place))
        return
      }
    } catch { /* fall through to IP location */ }
    // 2) Rough IP-based location (no permission prompt), 3) Kathmandu default.
    try {
      const ip = await (await fetch('https://ipwho.is/')).json()
      if (ip && typeof ip.latitude === 'number') {
        const place = [ip.city, ip.country].filter(Boolean).join(', ') || 'Your area (IP)'
        setWeather(await fetchWeather(ip.latitude, ip.longitude, place))
        return
      }
    } catch { /* offline / blocked — try the default below */ }
    setWeather(await fetchWeather(27.7172, 85.3240, 'Kathmandu (default)'))
  }, [fetchWeather])

  useEffect(() => { loadWeather() }, [loadWeather])

  // Browser notifications for due task reminders while the app is open.
  // Deduped per (task, reminderAt) in localStorage so each reminder fires once.
  const REMINDED_KEY = 'ps.notifiedReminders'
  useEffect(() => {
    if (notifyPermission !== 'granted') return
    function check() {
      let seen: string[] = []
      try { seen = JSON.parse(localStorage.getItem(REMINDED_KEY) ?? '[]') } catch { /* fresh */ }
      const nowMs = Date.now()
      const fresh: string[] = []
      for (const t of todayTasks) {
        if (!t.reminderAt || t.status === 'Done' || t.status === 'Cancelled') continue
        const at = new Date(t.reminderAt).getTime()
        const key = `${t.id}:${t.reminderAt}`
        if (at > nowMs || at < nowMs - 60 * 60_000 || seen.includes(key)) continue
        new Notification(`🔔 ${t.title}`, {
          body: t.dueDate ? `Due ${new Date(t.dueDate).toLocaleString(undefined, { hour: '2-digit', minute: '2-digit' })}` : 'Task reminder',
          tag: key,
        })
        fresh.push(key)
      }
      if (fresh.length) {
        try {
          localStorage.setItem(REMINDED_KEY, JSON.stringify([...seen, ...fresh].slice(-100)))
        } catch { /* private mode */ }
      }
    }
    check()
    const id = setInterval(check, 60_000)
    return () => clearInterval(id)
  }, [notifyPermission, todayTasks])

  async function enableNotifications() {
    if (typeof Notification === 'undefined') return
    const permission = await Notification.requestPermission()
    setNotifyPermission(permission)
  }

  async function useMyLocation() {
    if (!navigator.geolocation) return
    setWeatherBusy(true)
    navigator.geolocation.getCurrentPosition(async pos => {
      const { latitude: lat, longitude: lon } = pos.coords
      let place = 'Your location'
      try {
        const rev = await (await fetch(
          `https://api.bigdatacloud.net/data/reverse-geocode-client?latitude=${lat}&longitude=${lon}&localityLanguage=en`)).json()
        place = rev.city || rev.locality || place
      } catch { /* name is best-effort */ }
      try { localStorage.setItem(WEATHER_CACHE_KEY, JSON.stringify({ lat, lon, place, at: Date.now() })) } catch { /* private mode */ }
      setWeather(await fetchWeather(lat, lon, place))
      setWeatherBusy(false)
    }, () => setWeatherBusy(false), { timeout: 8000 })
  }

  async function toggleTask(t: Task) {
    try {
      if (t.status === 'Done') {
        await api(`/api/tasks/${t.id}/reopen`, { method: 'POST' })
      } else {
        await api(`/api/tasks/${t.id}/complete`, { method: 'POST' })
      }
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not update task')
    }
  }

  const overdueCount = todayTasks.filter(t => t.isOverdue).length
  const routineTodayCount = todayTasks.filter(t => t.routineTemplateId).length
  const agendaSorted = [...agenda].sort((a, b) => +new Date(a.start) - +new Date(b.start))
  const todayStr = now.toDateString()
  const studyDue = studyCards.filter(c => c.isDue)
  const tomorrowDateObj = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1)
  const tomorrowKey = localDateStr(tomorrowDateObj)
  const tomorrowReviews = studyCards.filter(c => localDateStr(new Date(c.nextDueAt)) === tomorrowKey)
  const tomorrowWorkouts = plannedWorkouts.filter(w => localDateStr(new Date(w.scheduledAt)) === tomorrowKey)
  const tomorrowAgendaSorted = [...tomorrowAgenda].sort((a, b) => +new Date(a.start) - +new Date(b.start))
  const tomorrowRoutineTemplates = routineTemplates.filter(r => {
    if (!r.isActive) return false
    const bit = 1 << ((tomorrowDateObj.getDay() + 6) % 7)
    return (r.weekdays & bit) !== 0 && tomorrowKey >= r.startDate && (!r.endDate || tomorrowKey <= r.endDate)
  })
  const tomorrowIsEmpty = tomorrowAgendaSorted.length === 0 && tomorrowTasks.length === 0
    && tomorrowReviews.length === 0 && tomorrowWorkouts.length === 0 && tomorrowRoutineTemplates.length === 0
  const todaysWorkouts = plannedWorkouts.filter(w => new Date(w.scheduledAt).toDateString() === todayStr)
  const nextWorkout = plannedWorkouts.find(w => new Date(w.scheduledAt) >= startOfToday()) ?? plannedWorkouts[0]
  const maxDayMinutes = Math.max(1, ...(pomo?.last7Days.map(d => d.focusMinutes) ?? [1]))
  const scoreSummary = taskAnalytics ? computeScore(taskAnalytics, pomo) : null

  function startOfToday() {
    const d = new Date()
    d.setHours(0, 0, 0, 0)
    return d
  }

  const summaryParts = [
    `${todayTasks.length} task${todayTasks.length === 1 ? '' : 's'} due`,
    overdueCount > 0 ? `${overdueCount} overdue` : null,
    routineTodayCount > 0 ? `${routineTodayCount} routine` : null,
    pomo ? `${pomo.todayFocusMinutes}m focused` : null,
    studyStats && studyStats.dueNow > 0 ? `${studyStats.dueNow} reviews due` : null,
    todaysWorkouts.length > 0 ? `${todaysWorkouts.length} workout${todaysWorkouts.length === 1 ? '' : 's'} today` : null,
    agendaSorted.length > 0 ? `${agendaSorted.length} on the calendar` : null,
    tomorrowTasks.length > 0 ? `${tomorrowTasks.length} due tomorrow` : null,
  ].filter(Boolean)

  return (
    <>
      <DailyQuote />
      <div className="page-head">
        <div>
          <h1>{greeting} 👋</h1>
          <div className="sub">
            {now.toLocaleDateString(undefined, { weekday: 'long', month: 'long', day: 'numeric' })}
            {summaryParts.length > 0 && <> · {summaryParts.join(' · ')}</>}
          </div>
        </div>
        <button className="btn btn-ghost" onClick={() => load()} disabled={loading}>
          {loading ? 'Refreshing…' : '↻ Refresh'}
        </button>
      </div>

      <div className="quick-actions">
        <button className="btn btn-primary" onClick={() => navigate('/tasks')}>+ Add task</button>
        <button className="btn btn-ghost" onClick={() => navigate('/calendar')}>+ Event</button>
        <button className="btn btn-ghost" onClick={() => navigate('/notes')}>+ New note</button>
        <button className="btn btn-ghost" onClick={() => navigate('/pomodoro')}>◔ Start focus</button>
        {studyStats && <button className="btn btn-ghost" onClick={() => navigate('/study')}>🎓 Study</button>}
        {workoutStats && <button className="btn btn-ghost" onClick={() => navigate('/workout')}>🏋 Workout</button>}
        {notifyPermission === 'default' && (
          <button className="btn btn-ghost" onClick={enableNotifications} title="Get a browser notification when a task reminder is due">🔔 Enable reminders</button>
        )}
        {notifyPermission === 'denied' && (
          <span className="muted" style={{ fontSize: 12, alignSelf: 'center' }}>🔕 Notifications blocked in the browser settings</span>
        )}
      </div>

      {error && <div className="error-banner">{error}</div>}
      {loading && <div className="empty">Loading your day…</div>}

      {!loading && (
        <div className="home-grid">
          <div className="home-main">
            {/* ── Today's schedule ── */}
            <section className="card" style={{ padding: 16 }}>
              <div className="section-head">
                <h3>Today's schedule</h3>
                <button className="btn btn-ghost btn-sm" onClick={() => navigate('/calendar')}>Open calendar →</button>
              </div>
              {agendaSorted.length === 0 ? (
                <div className="panel-empty" style={{ margin: 0 }}>
                  Nothing on the calendar today.{' '}
                  <button className="cal-more" onClick={() => navigate('/calendar')}>Add an event</button>
                </div>
              ) : (
                <div className="day-agenda" style={{ margin: '0 0 4px' }}>
                  {agendaSorted.map(ev => (
                    <button key={`${ev.eventId}-${ev.start}`} className="day-ev" onClick={() => navigate('/calendar')}>
                      <time>{ev.isAllDay ? 'All-day' : new Date(ev.start).toTimeString().slice(0, 5)}</time>
                      <span>{SOURCE_ICON[ev.source] ?? ''}{ev.title}</span>
                      <span className="src">{SOURCE_LABEL[ev.source] ?? ev.source}</span>
                    </button>
                  ))}
                </div>
              )}
            </section>

            {/* ── Due today ── */}
            <section className="card">
              <div className="section-head" style={{ padding: '14px 16px 0' }}>
                <h3>Due today{overdueCount > 0 && <span className="overdue"> · {overdueCount} overdue</span>}</h3>
                <button className="btn btn-ghost btn-sm" onClick={() => navigate('/tasks')}>All tasks →</button>
              </div>
              {todayTasks.length === 0 ? (
                <div className="empty" style={{ padding: 24 }}>
                  All clear — nothing due today 🎉
                  {taskStats ? <div className="muted" style={{ marginTop: 4 }}>{taskStats.completedThisWeek} completed this week</div> : null}
                </div>
              ) : (
                <div className="task-list">
                  {todayTasks.map(t => (
                    <div key={t.id} className="task-row">
                      <input type="checkbox" className="task-check" checked={t.status === 'Done'}
                        onChange={() => toggleTask(t)} aria-label={t.status === 'Done' ? 'Reopen task' : 'Complete task'} />
                      <div style={{ flex: 1, minWidth: 0 }}>
                        <button className={`task-title task-link${t.status === 'Done' ? ' done' : ''}`}
                          onClick={() => navigate(`/tasks?task=${t.id}`)} title="Open in Tasks">
                          {t.title}
                        </button>
                        <div className="task-meta">
                          <span className={`chip badge-priority-${t.priority}`}>{t.priority}</span>
                          {t.dueDate && (
                            <span className={t.isOverdue ? 'overdue' : ''}>
                              {new Date(t.dueDate).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })}
                              {t.isOverdue ? ' · overdue' : ''}
                            </span>
                          )}
                          {t.recurrence !== 'None' && <span>🔁 {t.recurrence}</span>}
                          {t.routineTemplateId && <span>↻ Routine</span>}
                          {t.subTasks.length > 0 && <span>{t.subTasks.filter(s => s.isCompleted).length}/{t.subTasks.length} subtasks</span>}
                        </div>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </section>

            {/* ── Tomorrow ── */}
            <section className="card" style={{ padding: 16 }}>
              <div className="section-head">
                <h3>Tomorrow · {tomorrowDateObj.toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}</h3>
                <button className="btn btn-ghost btn-sm" onClick={() => navigate('/calendar')}>Calendar →</button>
              </div>
              {tomorrowIsEmpty ? (
                <div className="panel-empty" style={{ margin: 0 }}>
                  Nothing scheduled tomorrow — a clear day. Enjoy it, or plan ahead from Tasks.
                </div>
              ) : (
                <>
                  {tomorrowAgendaSorted.length > 0 && (
                    <>
                      <div className="group-label">Calendar</div>
                      <div className="day-agenda" style={{ margin: 0 }}>
                        {tomorrowAgendaSorted.map(ev => (
                          <button key={`${ev.eventId}-${ev.start}`} className="day-ev" onClick={() => navigate('/calendar')}>
                            <time>{ev.isAllDay ? 'All-day' : new Date(ev.start).toTimeString().slice(0, 5)}</time>
                            <span>{SOURCE_ICON[ev.source] ?? ''}{ev.title}</span>
                            <span className="src">{SOURCE_LABEL[ev.source] ?? ev.source}</span>
                          </button>
                        ))}
                      </div>
                    </>
                  )}
                  {tomorrowTasks.length > 0 && (
                    <>
                      <div className="group-label">Tasks due</div>
                      <div className="task-list" style={{ border: '1px solid var(--border)', borderRadius: 10, overflow: 'hidden' }}>
                        {tomorrowTasks.map(t => (
                          <div key={t.id} className="task-row">
                            <input type="checkbox" className="task-check" checked={t.status === 'Done'}
                              onChange={() => toggleTask(t)} aria-label="Complete task" />
                            <div style={{ flex: 1, minWidth: 0 }}>
                              <button className="task-title task-link" onClick={() => navigate(`/tasks?task=${t.id}`)} title="Open in Tasks">
                                {t.title}
                              </button>
                              <div className="task-meta">
                                <span className={`chip badge-priority-${t.priority}`}>{t.priority}</span>
                                {t.routineTemplateId && <span>↻ Routine</span>}
                                {t.recurrence !== 'None' && <span>🔁 {t.recurrence}</span>}
                              </div>
                            </div>
                          </div>
                        ))}
                      </div>
                    </>
                  )}
                  {tomorrowReviews.length > 0 && (
                    <>
                      <div className="group-label">Study reviews</div>
                      <div className="day-agenda" style={{ margin: 0 }}>
                        {tomorrowReviews.map(c => (
                          <button key={c.id} className="day-ev" onClick={() => navigate('/study')}>
                            <time>{new Date(c.nextDueAt).toTimeString().slice(0, 5)}</time>
                            <span>🎓 {c.title}</span>
                            <span className="src">{Math.round(c.intervalDays)}d cycle</span>
                          </button>
                        ))}
                      </div>
                    </>
                  )}
                  {tomorrowWorkouts.length > 0 && (
                    <>
                      <div className="group-label">Workouts</div>
                      <div className="day-agenda" style={{ margin: 0 }}>
                        {tomorrowWorkouts.map(w => (
                          <button key={w.id} className="day-ev" onClick={() => navigate('/workout')}>
                            <time>{new Date(w.scheduledAt).toTimeString().slice(0, 5)}</time>
                            <span>🏋 {w.title}</span>
                            <span className="src">{w.durationMinutes}m</span>
                          </button>
                        ))}
                      </div>
                    </>
                  )}
                  {tomorrowRoutineTemplates.length > 0 && (
                    <>
                      <div className="group-label">Routines scheduled</div>
                      <div className="task-meta" style={{ marginTop: 0 }}>
                        {tomorrowRoutineTemplates.map(r => <span key={r.id} className="chip" style={{ background: 'var(--surface-2)' }}>↻ {r.title}</span>)}
                        <span className="muted">instances materialize tomorrow morning</span>
                      </div>
                    </>
                  )}
                </>
              )}
            </section>
          </div>

          <div className="home-side">
            {/* ── Score ── */}
            {scoreSummary && (
              <section className="card" style={{ padding: 16 }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 14 }}>
                  <Ring value={scoreSummary.score / 100} size={84} thickness={9}>
                    <span style={{ fontSize: 24, fontWeight: 800, lineHeight: 1 }}>{scoreSummary.grade}</span>
                  </Ring>
                  <div style={{ minWidth: 0 }}>
                    <div style={{ fontWeight: 700 }}>{scoreSummary.score}/100 · {scoreSummary.title}</div>
                    <div className="muted" style={{ fontSize: 13 }}>
                      Completion {Math.round(scoreSummary.completionRate * 100)}%
                    </div>
                    <button
                      className="btn btn-ghost btn-sm"
                      style={{ marginTop: 8 }}
                      onClick={() => navigate('/insights')}
                    >
                      Insights →
                    </button>
                  </div>
                </div>
              </section>
            )}

            {/* ── Weather ── */}
            <section className="card" style={{ padding: 16 }}>
              <div className="section-head">
                <h3>🌦 Weather</h3>
                <button className="btn btn-ghost btn-sm" onClick={useMyLocation} disabled={weatherBusy}>
                  {weatherBusy ? 'Locating…' : '📍 My location'}
                </button>
              </div>
              {weather ? (
                <>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 14 }}>
                    <span style={{ fontSize: 42, lineHeight: 1 }} aria-hidden="true">{wmo(weather.code).icon}</span>
                    <div>
                      <div className="big-stat">{Math.round(weather.temp)}°</div>
                      <div className="muted" style={{ fontSize: 13 }}>{wmo(weather.code).label} · {weather.place}</div>
                    </div>
                  </div>
                  <div className="task-meta" style={{ marginTop: 10 }}>
                    <span>Feels {Math.round(weather.feelsLike)}°</span>
                    <span>H {Math.round(weather.todayMax)}° / L {Math.round(weather.todayMin)}°</span>
                    <span>Humidity {Math.round(weather.humidity)}%</span>
                    <span>Wind {Math.round(weather.wind)} km/h</span>
                    {weather.todayPrecip != null && <span>💧 {weather.todayPrecip}% rain</span>}
                  </div>
                  <div style={{ borderTop: '1px solid var(--border)', marginTop: 10, paddingTop: 10, display: 'flex', justifyContent: 'space-between', gap: 8, fontSize: 13, flexWrap: 'wrap' }}>
                    <span><strong>Tomorrow</strong> {wmo(weather.tomorrowCode).icon} {wmo(weather.tomorrowCode).label}</span>
                    <span>{Math.round(weather.tomorrowMin)}° – {Math.round(weather.tomorrowMax)}°{weather.tomorrowPrecip != null ? ` · 💧 ${weather.tomorrowPrecip}%` : ''}</span>
                  </div>
                </>
              ) : (
                <div className="muted" style={{ fontSize: 13 }}>
                  Weather unavailable right now (it needs internet). Tap “My location” to retry.
                </div>
              )}
            </section>

            {/* ── Focus ── */}
            {pomo && (
              <section className="card" style={{ padding: 16 }}>
                <div className="section-head">
                  <h3>◔ Focus today</h3>
                  <button className="btn btn-ghost btn-sm" onClick={() => navigate('/pomodoro')}>Timer →</button>
                </div>
                <div className="big-stat">{pomo.todayFocusMinutes}<span style={{ fontSize: 16, color: 'var(--text-dim)' }}>m</span></div>
                <div className="muted" style={{ fontSize: 13 }}>
                  {pomo.todayFocusSessions} session{pomo.todayFocusSessions === 1 ? '' : 's'} · goal {pomo.dailyGoal} · 🔥 {pomo.currentStreakDays}d streak
                </div>
                <div className="goal-bar" aria-label={`Daily goal progress ${Math.round(pomo.todayGoalProgress * 100)}%`}>
                  <div style={{ width: `${Math.min(100, pomo.todayGoalProgress * 100)}%` }} />
                </div>
                <div className="bar-chart" aria-hidden="true">
                  {pomo.last7Days.map(d => (
                    <div key={d.date} style={{ flex: 1, display: 'flex', flexDirection: 'column', alignItems: 'center', height: '100%', justifyContent: 'flex-end' }}>
                      <div className="bar" style={{ height: `${Math.max(4, (d.focusMinutes / maxDayMinutes) * 100)}%`, width: '70%' }} />
                      <div className="bar-label">{new Date(d.date + 'T12:00:00').toLocaleDateString(undefined, { weekday: 'narrow' })}</div>
                    </div>
                  ))}
                </div>
              </section>
            )}

            {/* ── Study (optional module) ── */}
            {studyStats && (
              <section className="card" style={{ padding: 16 }}>
                <div className="section-head">
                  <h3>🎓 Study</h3>
                  <button className="btn btn-ghost btn-sm" onClick={() => navigate('/study')}>Study →</button>
                </div>
                <div className="big-stat" style={{ color: studyStats.dueNow > 0 ? 'var(--danger)' : undefined }}>
                  {studyStats.dueNow}<span style={{ fontSize: 16, color: 'var(--text-dim)' }}> due</span>
                </div>
                <div className="muted" style={{ fontSize: 13, marginBottom: 8 }}>
                  {studyStats.dueToday} today · {studyStats.minutesLast7Days}m this week · {studyStats.reviewsDone} reviews done
                </div>
                {studyDue.slice(0, 4).map(c => (
                  <button key={c.id} className="day-ev" style={{ marginBottom: 6 }} onClick={() => navigate('/study')}>
                    <span>🎓 {c.title}</span>
                  </button>
                ))}
                {studyDue.length === 0 && <div className="muted" style={{ fontSize: 13 }}>No reviews due — you're current 🎉</div>}
              </section>
            )}

            {/* ── Workout (optional module) ── */}
            {workoutStats && (
              <section className="card" style={{ padding: 16 }}>
                <div className="section-head">
                  <h3>🏋 Workout</h3>
                  <button className="btn btn-ghost btn-sm" onClick={() => navigate('/workout')}>Workouts →</button>
                </div>
                {todaysWorkouts.length > 0 ? (
                  todaysWorkouts.map(w => (
                    <button key={w.id} className="day-ev" style={{ marginBottom: 6 }} onClick={() => navigate('/workout')}>
                      <time>{new Date(w.scheduledAt).toTimeString().slice(0, 5)}</time>
                      <span>{w.title}</span>
                      <span className="src">{w.durationMinutes}m</span>
                    </button>
                  ))
                ) : nextWorkout ? (
                  <div className="muted" style={{ fontSize: 13, marginBottom: 4 }}>
                    Next: <strong style={{ color: 'var(--text)' }}>{nextWorkout.title}</strong>
                    {' · '}{new Date(nextWorkout.scheduledAt).toLocaleString(undefined, { weekday: 'short', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })}
                  </div>
                ) : (
                  <div className="muted" style={{ fontSize: 13, marginBottom: 4 }}>No workout scheduled.</div>
                )}
                <div className="muted" style={{ fontSize: 13 }}>
                  {workoutStats.completedThisWeek} done this week · 🔥 {workoutStats.currentStreakWeeks}w streak · {workoutStats.completedSessions} total
                </div>
              </section>
            )}

            {/* ── Notes ── */}
            <section className="card" style={{ padding: 16 }}>
              <div className="section-head">
                <h3>✎ Recent notes</h3>
                <button className="btn btn-ghost btn-sm" onClick={() => navigate('/notes')}>
                  {noteTotal > 0 ? `All ${noteTotal} →` : 'Notes →'}
                </button>
              </div>
              {notes.length === 0 ? (
                <div className="muted" style={{ fontSize: 13 }}>
                  No notes yet.{' '}
                  <button className="cal-more" onClick={() => navigate('/notes')}>Write your first</button>
                </div>
              ) : notes.map(n => (
                <button key={n.id} className="dash-note" onClick={() => navigate(`/notes?note=${n.id}`)}>
                  <strong>{n.isPinned ? '📌 ' : ''}{n.title || 'Untitled'}</strong>
                  {n.content && <p>{n.content}</p>}
                </button>
              ))}
            </section>
          </div>
        </div>
      )}
    </>
  )
}
