import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent, type DragEvent } from 'react'
import { api, ApiError, getAccessToken } from '../api/client'
import type { Occurrence, EventColor, EventDto, TimeSlot, Conflict, CalendarConnection } from '../api/types'

const WEEKDAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']
const COLORS: EventColor[] = ['Blue', 'Red', 'Orange', 'Yellow', 'Green', 'Purple']
const SWATCH: Record<EventColor, string> = {
  Default: '#94a3b8',
  Blue: '#3b82f6',
  Red: '#ef4444',
  Orange: '#f97316',
  Yellow: '#eab308',
  Green: '#22c55e',
  Purple: '#8b5cf6',
}
const HOUR_PX = 56
const HOURS = Array.from({ length: 24 }, (_, i) => i)

type View = 'month' | 'week' | 'day'
const startOfWeek = (d: Date) => {
  const x = new Date(d.getFullYear(), d.getMonth(), d.getDate())
  x.setDate(x.getDate() - ((x.getDay() + 6) % 7))
  return x
}
const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate())
const addDays = (d: Date, n: number) => { const c = new Date(d); c.setDate(c.getDate() + n); return c }
const iso = (d: Date) => d.toISOString()
const dateKey = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`

interface DragPayload { id: string; source: Occurrence['source']; recurring: boolean; start: string; end: string }

const pad2 = (n: number) => String(n).padStart(2, '0')

const SOURCE_ICON: Record<string, string> = { Task: '✓ ', Study: '🎓 ', Workout: '🏋 ', External: '📅 ' }
const SOURCE_LABEL: Record<string, string> = { Task: 'task', Study: 'study review', Workout: 'workout', Manual: 'event', External: 'external calendar' }
const sourceLabel = (ev: Occurrence) => ev.source === 'External' ? (ev.externalProvider ?? 'external') : (SOURCE_LABEL[ev.source] ?? ev.source)

export default function CalendarPage() {
  const [view, setView] = useState<View>('month')
  const [cursor, setCursor] = useState(() => startOfDay(new Date()))
  const [events, setEvents] = useState<Occurrence[]>([])
  const [conflicts, setConflicts] = useState<Conflict[]>([])
  const [freeSlots, setFreeSlots] = useState<TimeSlot[]>([])
  const [selected, setSelected] = useState<Occurrence | null>(null)
  const [selectedDay, setSelectedDay] = useState<Date | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)
  const [bannerDismissed, setBannerDismissed] = useState(false)

  const [title, setTitle] = useState('')
  const [date, setDate] = useState('')
  const [startTime, setStartTime] = useState('09:00')
  const [endTime, setEndTime] = useState('09:30')
  const [color, setColor] = useState<EventColor>('Blue')
  const [allDay, setAllDay] = useState(false)
  const [editingId, setEditingId] = useState<string | null>(null)
  const [connectionsOpen, setConnectionsOpen] = useState(false)
  const [connections, setConnections] = useState<CalendarConnection[]>([])
  const [feedUrl, setFeedUrl] = useState('')
  const [caldavUrl, setCaldavUrl] = useState('')
  const [caldavUser, setCaldavUser] = useState('')
  const [caldavPass, setCaldavPass] = useState('')
  const [editingTitleId, setEditingTitleId] = useState<string | null>(null)
  const [draftTitle, setDraftTitle] = useState('')
  const inlineCancelRef = useRef(false)
  const inlineSavingRef = useRef<string | null>(null)
  const titleRef = useRef<HTMLInputElement>(null)
  const scrollRef = useRef<HTMLDivElement>(null)

  const tz = Intl.DateTimeFormat().resolvedOptions().timeZone

  // Visible range depends on the view
  const range = useMemo(() => {
    if (view === 'month') {
      const first = new Date(cursor.getFullYear(), cursor.getMonth(), 1)
      const gridStart = addDays(first, -((first.getDay() + 6) % 7))
      return { from: gridStart, to: addDays(gridStart, 42), cells: Array.from({ length: 42 }, (_, i) => addDays(gridStart, i)) }
    }
    if (view === 'week') {
      const ws = startOfWeek(cursor)
      return { from: ws, to: addDays(ws, 7), cells: Array.from({ length: 7 }, (_, i) => addDays(ws, i)) }
    }
    const d = startOfDay(cursor)
    return { from: d, to: addDays(d, 1), cells: [d] }
  }, [view, cursor])

  const load = useCallback(async () => {
    setError(null)
    try {
      const params = new URLSearchParams({ from: iso(range.from), to: iso(range.to), includeTasks: 'true' })
      const [evs, conf] = await Promise.all([
        api<Occurrence[]>(`/api/calendar/events?${params}`),
        api<Conflict[]>(`/api/calendar/conflicts?from=${iso(range.from)}&to=${iso(range.to)}`).catch(() => [] as Conflict[]),
      ])
      setEvents(evs)
      setConflicts(conf)
      if (view === 'day') {
        const slots = await api<TimeSlot[]>(`/api/calendar/free-slots?date=${dateKey(cursor)}&durationMinutes=30&tz=${encodeURIComponent(tz)}`)
        setFreeSlots(slots)
      } else {
        setFreeSlots([])
      }
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load calendar')
    }
  }, [range, view, cursor, tz])

  useEffect(() => { load() }, [load])
  // Fresh range => fresh conflict banner; scroll week/day to a sane hour instead of midnight.
  useEffect(() => { setBannerDismissed(false) }, [view, cursor])
  useEffect(() => {
    if (view === 'month') return
    const nowHour = new Date().getHours()
    const el = scrollRef.current
    if (el) el.scrollTop = Math.max(0, nowHour - 1) * HOUR_PX
  }, [view])
  useEffect(() => {
    if (!toast) return
    const id = setTimeout(() => setToast(null), 3500)
    return () => clearTimeout(id)
  }, [toast])

  const eventsOn = useCallback((day: Date) => {
    const dayStart = startOfDay(day)
    const dayEnd = addDays(dayStart, 1)
    return events.filter(e => {
      const s = new Date(e.start)
      const eEnd = new Date(e.end)
      return s < dayEnd && eEnd > dayStart
    })
  }, [events])

  // Clicking a day/hour pre-fills the event form (date, and time for hour cells).
  const panelOpen = selectedDay !== null || selected !== null || editingId !== null || connectionsOpen

  function selectDay(day: Date, hour?: number) {
    setSelected(null)
    setSelectedDay(startOfDay(day))
    setEditingId(null)
    setAllDay(false)
    setDate(dateKey(day))
    if (hour !== undefined) {
      setStartTime(`${pad2(hour)}:00`)
      setEndTime(`${pad2(hour)}:${hour === 23 ? '30' : '30'}`)
    }
    requestAnimationFrame(() => titleRef.current?.focus())
  }

  async function startEdit(ev: Occurrence) {
    try {
      const full = await api<EventDto>(`/api/calendar/events/${ev.eventId}`)
      setEditingId(full.id)
      setSelected(null)
      setSelectedDay(startOfDay(new Date(full.start)))
      setTitle(full.title)
      setDate(dateKey(new Date(full.start)))
      setStartTime(new Date(full.start).toTimeString().slice(0, 5))
      setEndTime(new Date(full.end).getTime() > new Date(full.start).getTime()
        ? new Date(full.end).toTimeString().slice(0, 5) : '09:30')
      setAllDay(full.isAllDay)
      setColor(full.color)
      requestAnimationFrame(() => titleRef.current?.focus())
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not load event')
    }
  }

  function cancelEdit() {
    setEditingId(null)
    setAllDay(false)
    setTitle('')
    setDate('')
  }

  async function addEvent(e: FormEvent) {
    e.preventDefault()
    if (!title.trim() || !date) return
    const start = allDay ? new Date(`${date}T00:00:00`) : new Date(`${date}T${startTime}:00`)
    const end = allDay ? addDays(start, 1) : new Date(`${date}T${endTime}:00`)
    if (!allDay && !(end.getTime() > start.getTime())) {
      setError('End time must be after start time')
      return
    }
    try {
      if (editingId) {
        const full = await api<EventDto>(`/api/calendar/events/${editingId}`)
        await api(`/api/calendar/events/${editingId}`, {
          method: 'PUT',
          body: JSON.stringify({
            title: title.trim(),
            start: start.toISOString(),
            end: end.toISOString(),
            description: full.description,
            location: full.location,
            isAllDay: allDay,
            color,
            reminderMinutesBefore: full.reminderMinutesBefore,
            recurrence: full.recurrence,
            recurrenceInterval: full.recurrenceInterval,
            recurrenceEndDate: full.recurrenceEndDate,
          }),
        })
        setToast('Event updated')
      } else {
        await api('/api/calendar/events', {
          method: 'POST',
          body: JSON.stringify({
            title: title.trim(),
            start: start.toISOString(),
            end: end.toISOString(),
            isAllDay: allDay,
            color,
          }),
        })
      }
      cancelEdit()
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not save event')
    }
  }

  async function deleteEvent(id: string) {
    if (!window.confirm('Delete this event?')) return
    try {
      await api(`/api/calendar/events/${id}`, { method: 'DELETE' })
      setSelected(null)
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not delete event')
    }
  }

  // ── Inline title edit (selected-day agenda, Manual events only) ──
  function startInlineTitleEdit(ev: Occurrence) {
    inlineCancelRef.current = false
    inlineSavingRef.current = null
    setEditingTitleId(ev.eventId)
    setDraftTitle(ev.title)
  }

  function cancelInlineTitle() {
    inlineCancelRef.current = true
    setEditingTitleId(null)
    setDraftTitle('')
  }

  async function saveInlineTitle(ev: Occurrence) {
    if (inlineCancelRef.current) {
      inlineCancelRef.current = false
      setEditingTitleId(null)
      setDraftTitle('')
      return
    }
    if (inlineSavingRef.current === ev.eventId) return
    const newTitle = draftTitle.trim()
    if (!newTitle || newTitle === ev.title) {
      setEditingTitleId(null)
      setDraftTitle('')
      return
    }
    inlineSavingRef.current = ev.eventId
    setEditingTitleId(null)
    try {
      const full = await api<EventDto>(`/api/calendar/events/${ev.eventId}`)
      await api(`/api/calendar/events/${ev.eventId}`, {
        method: 'PUT',
        body: JSON.stringify({
          title: newTitle,
          start: full.start,
          end: full.end,
          description: full.description,
          location: full.location,
          isAllDay: full.isAllDay,
          color: full.color,
          reminderMinutesBefore: full.reminderMinutesBefore,
          recurrence: full.recurrence,
          recurrenceInterval: full.recurrenceInterval,
          recurrenceEndDate: full.recurrenceEndDate,
        }),
      })
      setToast('Event updated')
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not update event')
    } finally {
      inlineSavingRef.current = null
      setDraftTitle('')
    }
  }

  // ── Drag & drop rescheduling ─────────────────────────────────────
  function onDragStart(e: DragEvent, ev: Occurrence) {
    const payload: DragPayload = { id: ev.eventId, source: ev.source, recurring: ev.isRecurring, start: ev.start, end: ev.end }
    e.dataTransfer.setData('application/x-ps-event', JSON.stringify(payload))
    e.dataTransfer.effectAllowed = 'move'
  }

  async function reschedule(p: DragPayload, newStart: Date) {
    const duration = new Date(p.end).getTime() - new Date(p.start).getTime()
    const newEnd = new Date(newStart.getTime() + duration)
    if (p.source !== 'Manual') { setToast(`That event mirrors a ${SOURCE_LABEL[p.source] ?? p.source} — reschedule it in its own module instead`); return }
    if (p.recurring) { setToast('Recurring event series — edit it to change all occurrences'); return }
    try {
      const full = await api<EventDto>(`/api/calendar/events/${p.id}`)
      await api(`/api/calendar/events/${p.id}`, {
        method: 'PUT',
        body: JSON.stringify({
          title: full.title,
          start: newStart.toISOString(),
          end: newEnd.toISOString(),
          description: full.description,
          location: full.location,
          isAllDay: full.isAllDay,
          color: full.color,
          reminderMinutesBefore: full.reminderMinutesBefore,
          recurrence: full.recurrence,
          recurrenceInterval: full.recurrenceInterval,
          recurrenceEndDate: full.recurrenceEndDate,
        }),
      })
      setToast('Event rescheduled')
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not reschedule event')
    }
  }

  function dropOnDay(day: Date, data: DragPayload) {
    const orig = new Date(data.start)
    const target = new Date(day)
    target.setHours(orig.getHours(), orig.getMinutes(), 0, 0)
    reschedule(data, target)
  }

  function dropOnHour(day: Date, hour: number, data: DragPayload) {
    const target = new Date(day)
    target.setHours(hour, new Date(data.start).getMinutes(), 0, 0)
    reschedule(data, target)
  }

  const loadConnections = useCallback(async () => {
    try { setConnections(await api<CalendarConnection[]>('/api/calendar/connections')) } catch { /* panel shows error on action */ }
  }, [])

  useEffect(() => {
    const params = new URLSearchParams(window.location.search)
    const connected = params.get('connected')
    const connectError = params.get('connect_error')
    if (connected) { setToast(`Connected to ${connected} — syncing your events`); setConnectionsOpen(true); loadConnections(); load() }
    if (connectError) setError('The calendar connection was cancelled or failed — try again from Connections.')
    if (connected || connectError) window.history.replaceState({}, '', window.location.pathname)
  }, [loadConnections, load])

  async function connectOAuth(provider: string) {
    try {
      const res = await api<{ url: string }>(`/api/calendar/connections/${provider}/start`, { method: 'POST' })
      window.location.href = res.url
    } catch (err) {
      setError(err instanceof ApiError ? err.message : `Could not start ${provider} connection`)
    }
  }

  async function disconnectProvider(provider: string) {
    if (!window.confirm(`Disconnect ${provider}? Its synced events will be removed from this calendar.`)) return
    try {
      await api(`/api/calendar/connections/${provider}`, { method: 'DELETE' })
      setToast(`${provider} disconnected`)
      await Promise.all([loadConnections(), load()])
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not disconnect')
    }
  }

  async function syncProvider(provider: string) {
    try {
      await api(`/api/calendar/connections/${provider}/sync`, { method: 'POST' })
      setToast(`${provider} synced`)
      await Promise.all([loadConnections(), load()])
    } catch (err) {
      setError(err instanceof ApiError ? err.message : `${provider} sync failed`)
    }
  }

  async function connectCalDav(e: FormEvent) {
    e.preventDefault()
    try {
      await api('/api/calendar/connections/caldav', {
        method: 'POST',
        body: JSON.stringify({ serverUrl: caldavUrl.trim(), username: caldavUser.trim(), password: caldavPass }),
      })
      setCaldavPass('')
      setToast('CalDAV connected and synced')
      await Promise.all([loadConnections(), load()])
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'CalDAV connection failed')
    }
  }

  async function createFeed() {
    try {
      const res = await api<{ token: string; url: string }>('/api/calendar/feed-token', { method: 'POST' })
      setFeedUrl(res.url)
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not create feed URL')
    }
  }

  async function revokeFeed() {
    try {
      await api('/api/calendar/feed-token', { method: 'DELETE' })
      setFeedUrl('')
      setToast('Feed URL revoked')
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not revoke feed URL')
    }
  }

  async function importIcsFile(file: File) {
    try {
      const ics = await file.text()
      const res = await api<{ imported: number; skipped: number }>('/api/calendar/import', {
        method: 'POST',
        body: JSON.stringify({ ics }),
      })
      setToast(`Imported ${res.imported} event${res.imported === 1 ? '' : 's'}${res.skipped ? `, skipped ${res.skipped} duplicate${res.skipped === 1 ? '' : 's'}` : ''}`)
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'ICS import failed')
    }
  }

  async function exportIcs() {
    try {
      const res = await fetch('/api/calendar/export.ics?days=60', {
        headers: { Authorization: `Bearer ${getAccessToken() ?? ''}` },
      })
      if (!res.ok) throw new Error(`Export failed (${res.status})`)
      const blob = await res.blob()
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = 'productivity-suite.ics'
      a.click()
      URL.revokeObjectURL(url)
      setToast('Exported the next 60 days as .ics')
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not export calendar')
    }
  }

  const today = startOfDay(new Date())
  const heading = view === 'month'
    ? cursor.toLocaleDateString(undefined, { month: 'long', year: 'numeric' })
    : view === 'week'
      ? `${startOfWeek(cursor).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })} – ${addDays(startOfWeek(cursor), 6).toLocaleDateString(undefined, { month: 'short', day: 'numeric', year: 'numeric' })}`
      : cursor.toLocaleDateString(undefined, { weekday: 'long', month: 'long', day: 'numeric', year: 'numeric' })

  const nav = (dir: -1 | 1) => {
    if (view === 'month') setCursor(new Date(cursor.getFullYear(), cursor.getMonth() + dir, 1))
    else if (view === 'week') setCursor(addDays(cursor, dir * 7))
    else setCursor(addDays(cursor, dir))
  }

  // Events spanning a whole day (multi-day timed blocks) render in the all-day strip
  // instead of becoming a full-height wall that overlaps everything beneath it.
  const coversWholeDay = (e: Occurrence, day: Date) => {
    const ds = startOfDay(day).getTime()
    const de = addDays(new Date(ds), 1).getTime()
    return new Date(e.start).getTime() <= ds && new Date(e.end).getTime() >= de
  }
  const allDayFor = (day: Date) => eventsOn(day).filter(e => e.isAllDay || coversWholeDay(e, day))
  const timedFor = (day: Date) => eventsOn(day).filter(e => !e.isAllDay && !coversWholeDay(e, day))

  function layoutTimed(day: Date) {
    const dayStartTs = startOfDay(day).getTime()
    const items = timedFor(day)
      .map(ev => ({
        ev,
        startMin: Math.max(0, Math.floor((new Date(ev.start).getTime() - dayStartTs) / 60000)),
        endMin: Math.min(1440, Math.ceil((new Date(ev.end).getTime() - dayStartTs) / 60000)),
      }))
      .filter(i => i.endMin > 0 && i.startMin < 1440 && i.endMin > i.startMin)
      .sort((a, b) => a.startMin - b.startMin || (b.endMin - b.startMin) - (a.endMin - a.startMin))

    const placed: { ev: Occurrence; top: number; height: number; left: number; width: number }[] = []
    let cluster: typeof items = []
    let clusterEnd = -1
    const flush = () => {
      if (!cluster.length) return
      const colEnds: number[] = []
      const colOf = new Map<object, number>()
      for (const item of cluster) {
        let col = colEnds.findIndex(end => end <= item.startMin)
        if (col === -1) { col = colEnds.length; colEnds.push(0) }
        colEnds[col] = item.endMin
        colOf.set(item, col)
      }
      const width = 100 / colEnds.length
      for (const item of cluster) {
        placed.push({
          ev: item.ev,
          top: (item.startMin / 60) * HOUR_PX,
          height: Math.max(22, ((item.endMin - item.startMin) / 60) * HOUR_PX - 2),
          left: colOf.get(item)! * width,
          width,
        })
      }
      cluster = []
      clusterEnd = -1
    }
    for (const item of items) {
      if (cluster.length && item.startMin >= clusterEnd) flush()
      cluster.push(item)
      clusterEnd = Math.max(clusterEnd, item.endMin)
    }
    flush()
    return placed
  }

  const dropProps = (day: Date, hour?: number) => ({
    onDragOver: (e: DragEvent) => { e.preventDefault(); e.dataTransfer.dropEffect = 'move' },
    onDrop: (e: DragEvent) => {
      e.preventDefault()
      const raw = e.dataTransfer.getData('application/x-ps-event')
      if (!raw) return
      try {
        const payload = JSON.parse(raw) as DragPayload
        if (hour === undefined) dropOnDay(day, payload)
        else dropOnHour(day, hour, payload)
      } catch { /* ignore malformed drops */ }
    },
  })

  const eventChip = (ev: Occurrence) => (
    <button
      key={`${ev.eventId}-${ev.start}`}
      className={`cal-event${ev.source !== 'Manual' ? ` ${ev.source.toLowerCase()}` : ''}`}
      draggable={ev.source === 'Manual' && !ev.isRecurring}
      onDragStart={e => onDragStart(e, ev)}
      title={`${ev.title}${ev.source !== 'Manual' ? ` (${sourceLabel(ev)}) — reschedule in its module` : ''}`}
      onClick={e => { e.stopPropagation(); setSelectedDay(startOfDay(new Date(ev.start))); setSelected(ev) }}>
      {SOURCE_ICON[ev.source] ?? ''}{ev.isAllDay ? '' : `${new Date(ev.start).toTimeString().slice(0, 5)} `}{ev.title}
    </button>
  )

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Calendar</h1>
          <div className="sub">Drag a manual event to reschedule it. Tasks, study reviews and workouts sync in automatically.</div>
        </div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
          <div className="seg" role="tablist" aria-label="View">
            {(['month', 'week', 'day'] as View[]).map(v => (
              <button key={v} role="tab" aria-selected={view === v} className={view === v ? 'active' : ''}
                onClick={() => setView(v)}>{v[0].toUpperCase() + v.slice(1)}</button>
            ))}
          </div>
          <button className="btn btn-ghost" onClick={() => nav(-1)} aria-label="Previous">←</button>
          <strong style={{ minWidth: 190, textAlign: 'center' }}>{heading}</strong>
          <button className="btn btn-ghost" onClick={() => nav(1)} aria-label="Next">→</button>
          <button className="btn btn-ghost" onClick={() => setCursor(startOfDay(new Date()))}>Today</button>
          <button className="btn btn-ghost" title="Download the next 60 days as an .ics file for any calendar app"
            onClick={exportIcs}>⬇ .ics</button>
          <button className="btn btn-ghost" title="Connect Google, Microsoft or CalDAV calendars; manage the ICS feed"
            onClick={() => { setConnectionsOpen(o => !o); loadConnections() }}>🔗 Connections</button>
          <button className="btn btn-primary" onClick={() => {
            const d = startOfDay(cursor)
            setSelected(null)
            setEditingId(null)
            setAllDay(false)
            setSelectedDay(d)
            setDate(prev => prev || dateKey(d))
            requestAnimationFrame(() => titleRef.current?.focus())
          }}>+ Add event</button>
        </div>
      </div>

      {conflicts.length > 0 && !bannerDismissed && (
        <div className="conflict-banner" style={{ display: 'flex', justifyContent: 'space-between', gap: 10 }}>
          <span>⚠️ {conflicts.length} overlapping event{conflicts.length > 1 ? 's' : ''} in view — e.g. “{conflicts[0].first.title}” vs “{conflicts[0].second.title}”</span>
          <button className="icon-btn" onClick={() => setBannerDismissed(true)} aria-label="Dismiss">✕</button>
        </div>
      )}
      {error && <div className="error-banner">{error}</div>}

      <div className={`cal-layout${panelOpen ? ' has-panel' : ''}`}>
        {view === 'month' ? (
          <div className="card cal-month-card">
            <div className="cal-grid">
              {WEEKDAYS.map(d => <div key={d} className="cal-dow">{d}</div>)}
              {range.cells.map(day => {
                const inMonth = day.getMonth() === cursor.getMonth()
                const isToday = day.toDateString() === today.toDateString()
                const dayEvents = eventsOn(day)
                return (
                  <div key={day.toISOString()} {...dropProps(day)} title="Click to add an event on this day"
                    onClick={() => selectDay(day)}
                    className={`cal-cell${inMonth ? '' : ' other'}${isToday ? ' today' : ''}${date === dateKey(day) ? ' picked' : ''}`}>
                    <div className="cal-daynum">{day.getDate()}</div>
                    {dayEvents.slice(0, 3).map(ev => eventChip(ev))}
                    {dayEvents.length > 3 && (
                      <button className="cal-more"
                        onClick={e => { e.stopPropagation(); setCursor(day); setView('day'); selectDay(day) }}>
                        +{dayEvents.length - 3} more
                      </button>
                    )}
                  </div>
                )
              })}
            </div>
          </div>
        ) : (
          <div className="card cal-scroll" style={{ padding: 0 }} ref={scrollRef}>
            <div className="cal-week" style={{ gridTemplateColumns: `48px repeat(${range.cells.length}, minmax(0, 1fr))` }}>
              {/* Weekday header: click a day to open it (week) / pre-fill the form */}
              <div className="cal-week-head-corner" />
              {range.cells.map(day => (
                <button key={`hd-${day.toISOString()}`}
                  className={`cal-day-head${day.toDateString() === today.toDateString() ? ' today' : ''}${date === dateKey(day) ? ' picked' : ''}`}
                  title={view === 'week' ? 'Open this day' : 'Add an event on this day'}
                  onClick={() => {
                    if (view === 'week') { setCursor(day); setView('day') }
                    selectDay(day)
                  }}>
                  <span className="dow">{WEEKDAYS[(day.getDay() + 6) % 7]}</span>
                  <span className="dnum">{day.getDate()}</span>
                </button>
              ))}

              {/* All-day strip */}
              <div className="cal-hour-label" style={{ borderTop: 0, fontSize: 10, paddingTop: 6 }}>all-day</div>
              {range.cells.map(day => (
                <div key={`ad-${day.toISOString()}`} className="cal-allday" {...dropProps(day)} onClick={() => selectDay(day)}>
                  {allDayFor(day).map(ev => (
                    <button key={ev.eventId} className="cal-allday-ev" title={ev.title}
                      onClick={e => { e.stopPropagation(); setSelectedDay(startOfDay(new Date(ev.start))); setSelected(ev) }}>
                      {SOURCE_ICON[ev.source] ?? ''}{ev.title.slice(0, 24)}{ev.title.length > 24 ? '…' : ''}
                    </button>
                  ))}
                </div>
              ))}

              {/* Time grid: time gutter + one column per day, 24 hour rows */}
              <div>
                {HOURS.map(h => <div key={h} className="cal-hour-label">{String(h).padStart(2, '0')}:00</div>)}
              </div>
              {range.cells.map(day => {
                const positioned = layoutTimed(day)
                return (
                  <div key={day.toISOString()} className="cal-col">
                    {HOURS.map(h => (
                      <div key={h} className="cal-hour-cell" title="Click to add an event at this time"
                        {...dropProps(day, h)} onClick={() => selectDay(day, h)} />
                    ))}
                    {positioned.map(({ ev, top, height, left, width }) => (
                      <button
                        key={`${ev.eventId}-${ev.start}`}
                        className={`cal-ev ${ev.source === 'Task' ? 'task' : ev.source === 'Workout' ? 'workout' : ev.source === 'Study' ? 'study' : ev.source === 'External' ? 'external' : 'manual'}`}
                        style={{ top, height, left: `${left}%`, width: `calc(${width}% - 4px)` }}
                        draggable={ev.source === 'Manual' && !ev.isRecurring}
                        onDragStart={e => onDragStart(e, ev)}
                        title={`${ev.title} · ${new Date(ev.start).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })}`}
                        onClick={e => { e.stopPropagation(); setSelectedDay(startOfDay(new Date(ev.start))); setSelected(ev) }}
                      >
                        <span className="t">{SOURCE_ICON[ev.source] ?? ''}{ev.title}</span>
                        {width >= 30 && new Date(ev.start).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })}
                      </button>
                    ))}
                    <div style={{ position: 'absolute', inset: 0, pointerEvents: 'none' }}>
                      {day.toDateString() === today.toDateString() && (
                        <div style={{ position: 'absolute', top: (new Date().getHours() * 60 + new Date().getMinutes()) / 60 * HOUR_PX, left: 0, right: 0, borderTop: '2px solid var(--danger)', opacity: 0.7 }} />
                      )}
                    </div>
                  </div>
                )
              })}
            </div>
          </div>
        )}

        {panelOpen && (
        <div className="card side-panel">
          {connectionsOpen ? (
            <>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <h3 style={{ margin: 0 }}>🔗 Calendar connections</h3>
                <button className="icon-btn" title="Close panel" aria-label="Close panel" onClick={() => setConnectionsOpen(false)}>✕</button>
              </div>
              <p className="muted" style={{ fontSize: 13 }}>
                Two-way sync for manual events; events from Google/Microsoft/CalDAV appear read-only here. Set
                <code> GOOGLE_CLIENT_ID/SECRET</code> or <code> MICROSOFT_CLIENT_ID/SECRET</code> in .env to enable OAuth providers.
              </p>
              <div style={{ display: 'grid', gap: 10 }}>
                {connections.map(conn => (
                  <div key={conn.provider} style={{ border: '1px solid var(--border)', borderRadius: 10, padding: 12 }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                      <strong>{conn.provider === 'Google' ? '📅 Google Calendar' : conn.provider === 'Microsoft' ? '🟦 Microsoft Calendar' : '🗂 CalDAV'}</strong>
                      <span className="chip" style={{ background: conn.connected ? 'rgba(16,185,129,.18)' : 'var(--surface-2)' }}>
                        {conn.connected ? 'Connected' : conn.configured ? 'Not connected' : 'Not configured'}
                      </span>
                    </div>
                    {conn.connected ? (
                      <>
                        <div className="muted" style={{ fontSize: 12, marginTop: 6 }}>
                          {conn.accountEmail ?? conn.serverUrl}
                          {conn.calendarName ? ` · ${conn.calendarName}` : ''}
                          {conn.lastSyncedAt ? ` · synced ${new Date(conn.lastSyncedAt).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })}` : ''}
                        </div>
                        {conn.lastSyncError && <div style={{ color: 'var(--danger)', fontSize: 12, marginTop: 4 }}>{conn.lastSyncError}</div>}
                        <div style={{ display: 'flex', gap: 6, marginTop: 8 }}>
                          <button className="btn btn-ghost btn-sm" onClick={() => syncProvider(conn.provider.toLowerCase())}>↻ Sync now</button>
                          <button className="btn btn-danger btn-sm" onClick={() => disconnectProvider(conn.provider.toLowerCase())}>Disconnect</button>
                        </div>
                      </>
                    ) : conn.provider === 'CalDAV' ? (
                      <form onSubmit={connectCalDav} style={{ display: 'grid', gap: 6, marginTop: 8 }}>
                        <input className="input" placeholder="Calendar URL (https://dav.example.com/calendars/user/default/)" value={caldavUrl}
                          onChange={e => setCaldavUrl(e.target.value)} required aria-label="CalDAV calendar URL" />
                        <input className="input" placeholder="Username" value={caldavUser} onChange={e => setCaldavUser(e.target.value)} required aria-label="CalDAV username" />
                        <input className="input" type="password" placeholder="Password / app password" value={caldavPass}
                          onChange={e => setCaldavPass(e.target.value)} required aria-label="CalDAV password" />
                        <button className="btn btn-primary btn-sm" type="submit" disabled={!caldavUrl.trim() || !caldavUser.trim() || !caldavPass}>Connect CalDAV</button>
                      </form>
                    ) : (
                      <div style={{ marginTop: 8, display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
                        <button className="btn btn-primary btn-sm" disabled={!conn.configured}
                          onClick={() => connectOAuth(conn.provider.toLowerCase())}>Connect</button>
                        {!conn.configured && <span className="muted" style={{ fontSize: 12 }}>Add {conn.provider.toUpperCase()}_CLIENT_ID/SECRET to .env</span>}
                      </div>
                    )}
                  </div>
                ))}
                {connections.length === 0 && <div className="muted" style={{ fontSize: 13 }}>Loading connections…</div>}
              </div>

              <h3 style={{ marginTop: 18 }}>ICS subscription feed</h3>
              <p className="muted" style={{ fontSize: 13 }}>
                Subscribe any calendar app (Google, Apple, Thunderbird…) to this read-only feed of the next 90 days.
                Treat the URL like a password.
              </p>
              {feedUrl ? (
                <>
                  <input className="input" readOnly value={feedUrl} onFocus={e => e.target.select()} aria-label="Feed URL" />
                  <div style={{ display: 'flex', gap: 6, marginTop: 8 }}>
                    <button className="btn btn-ghost btn-sm" onClick={() => { navigator.clipboard?.writeText(feedUrl).catch(() => {}); setToast('Feed URL copied') }}>Copy URL</button>
                    <button className="btn btn-danger btn-sm" onClick={revokeFeed}>Revoke</button>
                  </div>
                </>
              ) : (
                <button className="btn btn-ghost btn-sm" onClick={createFeed}>Create / rotate feed URL</button>
              )}

              <h3 style={{ marginTop: 18 }}>Import .ics</h3>
              <p className="muted" style={{ fontSize: 13 }}>Import events from any calendar export. Duplicates (same UID) are skipped.</p>
              <input type="file" accept=".ics,text/calendar" aria-label="Import ICS file"
                onChange={e => { const f = e.target.files?.[0]; if (f) importIcsFile(f); e.target.value = '' }} />
            </>
          ) : selected ? (
            <>
              <h3>{selected.title}</h3>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, padding: '8px 0', borderBottom: '1px solid var(--border)' }}>
                <span>Start</span>
                <span>{new Date(selected.start).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' })}</span>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, padding: '8px 0', borderBottom: '1px solid var(--border)' }}>
                <span>End</span>
                <span>{new Date(selected.end).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' })}</span>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, padding: '8px 0', borderBottom: '1px solid var(--border)' }}>
                <span>Source</span>
                <span>{SOURCE_LABEL[selected.source] ?? selected.source}{selected.taskStatus ? ` (${selected.taskStatus})` : ''}</span>
              </div>
              {selected.source !== 'Manual' && (
                <p style={{ fontSize: 13 }}>Mirrored from {sourceLabel(selected)}{selected.taskStatus ? ` (${selected.taskStatus})` : ''}. Reschedule it in its own module to move it.</p>
              )}
              {selected.isRecurring && <p style={{ fontSize: 13 }}>Repeating event</p>}
              <div style={{ display: 'flex', gap: 8, marginTop: 14 }}>
                {selected.source === 'Manual' && !selected.isRecurring && (
                  <button className="btn btn-primary btn-sm" onClick={() => startEdit(selected)}>Edit</button>
                )}
                {selected.source === 'Manual' && (
                  <button className="btn btn-danger btn-sm" onClick={() => deleteEvent(selected.eventId)}>Delete</button>
                )}
                <button className="btn btn-ghost btn-sm" onClick={() => setSelected(null)}>{selectedDay ? '← Day list' : 'Close'}</button>
              </div>
            </>
          ) : (
            <>
              {selectedDay && !editingId && (
                <>
                  <h3 style={{ marginBottom: 0 }}>
                    {selectedDay.toLocaleDateString(undefined, { weekday: 'long', month: 'short', day: 'numeric' })}
                  </h3>
                  {eventsOn(selectedDay).length === 0 ? (
                    <div className="panel-empty">Nothing scheduled this day.<br />Add an event below.</div>
                  ) : (
                    <div className="day-agenda">
                      {[...eventsOn(selectedDay)]
                        .sort((a, b) => new Date(a.start).getTime() - new Date(b.start).getTime())
                        .map(ev => (
                          <div key={`${ev.eventId}-${ev.start}`} className="day-ev"
                            style={{ cursor: 'pointer' }}
                            onClick={() => { if (editingTitleId !== ev.eventId) setSelected(ev) }}>
                            <time>{ev.isAllDay ? 'All-day' : new Date(ev.start).toTimeString().slice(0, 5)}</time>
                            {editingTitleId === ev.eventId ? (
                              <input autoFocus className="input" aria-label="Event title"
                                style={{ flex: 1, padding: '4px 8px', fontSize: 13 }}
                                value={draftTitle}
                                onChange={e => setDraftTitle(e.target.value)}
                                onClick={e => e.stopPropagation()}
                                onBlur={() => saveInlineTitle(ev)}
                                onKeyDown={e => {
                                  if (e.key === 'Enter') { e.preventDefault(); e.currentTarget.blur() }
                                  else if (e.key === 'Escape') { e.preventDefault(); cancelInlineTitle() }
                                }} />
                            ) : (
                              <span>{SOURCE_ICON[ev.source] ?? ''}{ev.title}</span>
                            )}
                            <span className="src">{sourceLabel(ev)}</span>
                            {ev.source === 'Manual' && editingTitleId !== ev.eventId && (
                              <button type="button" className="icon-btn" title="Rename event" aria-label={`Rename ${ev.title}`}
                                style={{ padding: '2px 4px', fontSize: 12, flex: 'none' }}
                                onClick={e => { e.stopPropagation(); startInlineTitleEdit(ev) }}>✎</button>
                            )}
                          </div>
                        ))}
                    </div>
                  )}
                </>
              )}
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <h3 style={{ margin: 0 }}>{editingId ? 'Edit event' : selectedDay ? 'Add event' : 'New event'}</h3>
                <button className="icon-btn" title="Close panel" aria-label="Close panel"
                  onClick={() => { setSelectedDay(null); setSelected(null); cancelEdit() }}>✕</button>
              </div>
              <form onSubmit={addEvent}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, padding: '8px 0', borderBottom: '1px solid var(--border)' }}>
                  <label htmlFor="cal-event-title">Title</label>
                  <input id="cal-event-title" ref={titleRef} className="input" style={{ flex: 1 }} placeholder="Title" value={title} onChange={e => setTitle(e.target.value)} required autoFocus={false} />
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, padding: '8px 0', borderBottom: '1px solid var(--border)' }}>
                  <label htmlFor="cal-event-date">Date</label>
                  <input id="cal-event-date" className="input" type="date" style={{ flex: 1, maxWidth: 190 }} value={date} onChange={e => setDate(e.target.value)} required aria-label="Date" />
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, padding: '8px 0', borderBottom: '1px solid var(--border)' }}>
                  <label htmlFor="cal-event-all-day">All-day</label>
                  <input id="cal-event-all-day" type="checkbox" checked={allDay} onChange={e => setAllDay(e.target.checked)} />
                </div>
                {!allDay && (
                  <>
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, padding: '8px 0', borderBottom: '1px solid var(--border)' }}>
                      <label htmlFor="cal-event-start">Start</label>
                      <input id="cal-event-start" className="input" type="time" style={{ flex: 1, maxWidth: 190 }} value={startTime} onChange={e => setStartTime(e.target.value)} aria-label="Start" />
                    </div>
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, padding: '8px 0', borderBottom: '1px solid var(--border)' }}>
                      <label htmlFor="cal-event-end">End</label>
                      <input id="cal-event-end" className="input" type="time" style={{ flex: 1, maxWidth: 190 }} value={endTime} onChange={e => setEndTime(e.target.value)} aria-label="End" />
                    </div>
                  </>
                )}
                <div style={{ display: 'flex', gap: 8, marginTop: 12 }}>
                  {COLORS.map(c => (
                    <button key={c} type="button" title={c} aria-label={`Colour ${c}`}
                      className={`swatch${color === c ? ' selected' : ''}`}
                      style={{ background: SWATCH[c] }}
                      onClick={() => setColor(c)} />
                  ))}
                </div>
                <div style={{ display: 'flex', gap: 8, marginTop: 12 }}>
                  <button className="btn btn-primary" type="submit" style={{ flex: 1 }}>{editingId ? 'Save changes' : 'Add event'}</button>
                  {editingId && <button type="button" className="btn btn-ghost" onClick={cancelEdit}>Cancel edit</button>}
                </div>
              </form>

              {view === 'day' && (
                <>
                  <h3 style={{ marginTop: 18 }}>Free time · 09:00–17:00</h3>
                  {freeSlots.length === 0
                    ? <p className="muted" style={{ fontSize: 13 }}>No free time right now — the day is fully booked.</p>
                    : freeSlots.map(slot => (
                      <div key={slot.start} className="free-slot">
                        <span>
                          {new Date(slot.start).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })} – {new Date(slot.end).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })}
                          <span className="muted"> · {slot.minutes} min</span>
                        </span>
                        <button className="btn btn-ghost btn-sm" onClick={() => {
                          setDate(dateKey(new Date(slot.start)))
                          setStartTime(new Date(slot.start).toTimeString().slice(0, 5))
                          setEndTime(new Date(new Date(slot.start).getTime() + Math.min(30, slot.minutes) * 60000).toTimeString().slice(0, 5))
                        }}>Use</button>
                      </div>
                    ))}
                </>
              )}
            </>
          )}
        </div>
        )}
      </div>
      {toast && <div className="toast">{toast}</div>}
    </>
  )
}
