import { useCallback, useEffect, useMemo, useState, type FormEvent, type DragEvent } from 'react'
import { api, ApiError } from '../api/client'
import type { Occurrence, EventColor, EventDto, TimeSlot, Conflict } from '../api/types'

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

interface DragPayload { id: string; source: 'Manual' | 'Task'; recurring: boolean; start: string; end: string }

export default function CalendarPage() {
  const [view, setView] = useState<View>('month')
  const [cursor, setCursor] = useState(() => startOfDay(new Date()))
  const [events, setEvents] = useState<Occurrence[]>([])
  const [conflicts, setConflicts] = useState<Conflict[]>([])
  const [freeSlots, setFreeSlots] = useState<TimeSlot[]>([])
  const [selected, setSelected] = useState<Occurrence | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)
  const [bannerDismissed, setBannerDismissed] = useState(false)

  const [title, setTitle] = useState('')
  const [date, setDate] = useState('')
  const [startTime, setStartTime] = useState('09:00')
  const [endTime, setEndTime] = useState('09:30')
  const [color, setColor] = useState<EventColor>('Blue')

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

  async function addEvent(e: FormEvent) {
    e.preventDefault()
    if (!title.trim() || !date) return
    try {
      await api('/api/calendar/events', {
        method: 'POST',
        body: JSON.stringify({
          title: title.trim(),
          start: new Date(`${date}T${startTime}:00`).toISOString(),
          end: new Date(`${date}T${endTime}:00`).toISOString(),
          color,
        }),
      })
      setTitle('')
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not create event')
    }
  }

  async function deleteEvent(id: string) {
    try {
      await api(`/api/calendar/events/${id}`, { method: 'DELETE' })
      setSelected(null)
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not delete event')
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
    if (p.source === 'Task') { setToast('That event mirrors a task — reschedule the task instead'); return }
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

  const allDayFor = (day: Date) => eventsOn(day).filter(e => e.isAllDay)
  const timedFor = (day: Date) => eventsOn(day).filter(e => !e.isAllDay)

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
      className={`cal-event${ev.source === 'Task' ? ' task' : ''}`}
      draggable={ev.source === 'Manual' && !ev.isRecurring}
      onDragStart={e => onDragStart(e, ev)}
      title={`${ev.title}${ev.source === 'Task' ? ' (task) — reschedule from the task' : ''}`}
      onClick={() => setSelected(ev)}>
      {ev.source === 'Task' ? '✓ ' : ''}{ev.title}
    </button>
  )

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Calendar</h1>
          <div className="sub">Drag an event to reschedule it. Tasks sync in automatically.</div>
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
        </div>
      </div>

      {conflicts.length > 0 && !bannerDismissed && (
        <div className="conflict-banner" style={{ display: 'flex', justifyContent: 'space-between', gap: 10 }}>
          <span>⚠️ {conflicts.length} overlapping event{conflicts.length > 1 ? 's' : ''} in view — e.g. “{conflicts[0].first.title}” vs “{conflicts[0].second.title}”</span>
          <button className="icon-btn" onClick={() => setBannerDismissed(true)} aria-label="Dismiss">✕</button>
        </div>
      )}
      {error && <div className="error-banner">{error}</div>}

      <div className="cal-layout">
        {view === 'month' ? (
          <div className="card" style={{ overflow: 'hidden' }}>
            <div className="cal-grid">
              {WEEKDAYS.map(d => <div key={d} className="cal-dow">{d}</div>)}
              {range.cells.map(day => {
                const inMonth = day.getMonth() === cursor.getMonth()
                const isToday = day.toDateString() === today.toDateString()
                const dayEvents = eventsOn(day)
                return (
                  <div key={day.toISOString()} {...dropProps(day)}
                    className={`cal-cell${inMonth ? '' : ' other'}${isToday ? ' today' : ''}`}>
                    <div className="cal-daynum">{day.getDate()}</div>
                    {dayEvents.slice(0, 3).map(ev => eventChip(ev))}
                    {dayEvents.length > 3 && <div className="muted" style={{ fontSize: 11 }}>+{dayEvents.length - 3} more</div>}
                  </div>
                )
              })}
            </div>
          </div>
        ) : (
          <div className="card cal-scroll" style={{ padding: 0 }}>
            <div className="cal-week" style={{ gridTemplateColumns: `48px repeat(${range.cells.length}, minmax(0, 1fr))` }}>
              {/* All-day strip */}
              <div className="cal-hour-label" style={{ borderTop: 0, fontSize: 10, paddingTop: 6 }}>all-day</div>
              {range.cells.map(day => (
                <div key={`ad-${day.toISOString()}`} className="cal-allday" {...dropProps(day)}>
                  {allDayFor(day).map(ev => (
                    <button key={ev.eventId} title={ev.title} onClick={() => setSelected(ev)}>
                      {ev.source === 'Task' ? '✓ ' : ''}{ev.title.slice(0, 24)}{ev.title.length > 24 ? '…' : ''}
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
                      <div key={h} className="cal-hour-cell" {...dropProps(day, h)} />
                    ))}
                    {positioned.map(({ ev, top, height, left, width }) => (
                      <button
                        key={`${ev.eventId}-${ev.start}`}
                        className={`cal-ev ${ev.source === 'Task' ? 'task' : 'manual'}`}
                        style={{ top, height, left: `${left}%`, width: `calc(${width}% - 4px)` }}
                        draggable={ev.source === 'Manual' && !ev.isRecurring}
                        onDragStart={e => onDragStart(e, ev)}
                        title={`${ev.title} · ${new Date(ev.start).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })}`}
                        onClick={() => setSelected(ev)}
                      >
                        <span className="t">{ev.source === 'Task' ? '✓ ' : ''}{ev.title}</span>
                        {new Date(ev.start).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })}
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

        <div className="card side-panel">
          {selected ? (
            <>
              <h3>{selected.title}</h3>
              <p className="muted" style={{ marginTop: 0 }}>
                {new Date(selected.start).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' })}
                {' → '}
                {new Date(selected.end).toLocaleTimeString(undefined, { timeStyle: 'short' })}
              </p>
              {selected.source === 'Task' && (
                <p style={{ fontSize: 13 }}>Mirrored from a task{selected.taskStatus ? ` (${selected.taskStatus})` : ''}. Reschedule the task to move it.</p>
              )}
              {selected.isRecurring && <p style={{ fontSize: 13 }}>Repeating event</p>}
              <div style={{ display: 'flex', gap: 8, marginTop: 14 }}>
                {selected.source === 'Manual' && (
                  <button className="btn btn-danger btn-sm" onClick={() => deleteEvent(selected.eventId)}>Delete</button>
                )}
                <button className="btn btn-ghost btn-sm" onClick={() => setSelected(null)}>Close</button>
              </div>
            </>
          ) : (
            <>
              <h3>New event</h3>
              <form onSubmit={addEvent} style={{ display: 'grid', gap: 10 }}>
                <input className="input" placeholder="Title" value={title} onChange={e => setTitle(e.target.value)} required autoFocus={false} />
                <input className="input" type="date" value={date} onChange={e => setDate(e.target.value)} required aria-label="Date" />
                <div style={{ display: 'flex', gap: 8 }}>
                  <input className="input" type="time" value={startTime} onChange={e => setStartTime(e.target.value)} aria-label="Start" />
                  <input className="input" type="time" value={endTime} onChange={e => setEndTime(e.target.value)} aria-label="End" />
                </div>
                <div style={{ display: 'flex', gap: 8 }}>
                  {COLORS.map(c => (
                    <button key={c} type="button" title={c} aria-label={`Colour ${c}`}
                      className={`swatch${color === c ? ' selected' : ''}`}
                      style={{ background: SWATCH[c] }}
                      onClick={() => setColor(c)} />
                  ))}
                </div>
                <button className="btn btn-primary" type="submit">Add event</button>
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
      </div>
      {toast && <div className="toast">{toast}</div>}
    </>
  )
}
