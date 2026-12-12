import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { api, ApiError } from '../api/client'
import type { Occurrence, EventColor } from '../api/types'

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

export default function CalendarPage() {
  const [cursor, setCursor] = useState(() => {
    const d = new Date()
    return new Date(d.getFullYear(), d.getMonth(), 1)
  })
  const [events, setEvents] = useState<Occurrence[]>([])
  const [selected, setSelected] = useState<Occurrence | null>(null)
  const [error, setError] = useState<string | null>(null)

  const [title, setTitle] = useState('')
  const [date, setDate] = useState('')
  const [startTime, setStartTime] = useState('09:00')
  const [endTime, setEndTime] = useState('09:30')
  const [color, setColor] = useState<EventColor>('Blue')

  const monthRange = useMemo(() => {
    const start = new Date(cursor.getFullYear(), cursor.getMonth(), 1)
    const end = new Date(cursor.getFullYear(), cursor.getMonth() + 1, 1)
    return { from: start, to: end }
  }, [cursor])

  const load = useCallback(async () => {
    setError(null)
    try {
      const params = new URLSearchParams({
        from: monthRange.from.toISOString(),
        to: monthRange.to.toISOString(),
        includeTasks: 'true',
      })
      setEvents(await api<Occurrence[]>(`/api/calendar/events?${params}`))
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load calendar')
    }
  }, [monthRange])

  useEffect(() => { load() }, [load])

  const cells = useMemo(() => {
    // Monday-first grid of 42 cells covering the visible month
    const first = new Date(cursor.getFullYear(), cursor.getMonth(), 1)
    const offset = (first.getDay() + 6) % 7
    const start = new Date(first)
    start.setDate(first.getDate() - offset)
    return Array.from({ length: 42 }, (_, i) => {
      const d = new Date(start)
      d.setDate(start.getDate() + i)
      return d
    })
  }, [cursor])

  function eventsOn(day: Date) {
    const dayStart = new Date(day); dayStart.setHours(0, 0, 0, 0)
    const dayEnd = new Date(day); dayEnd.setHours(24, 0, 0, 0)
    return events.filter(e => {
      const s = new Date(e.start)
      const eEnd = new Date(e.end)
      return s < dayEnd && eEnd > dayStart
    })
  }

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

  const today = new Date()
  const monthTitle = cursor.toLocaleDateString(undefined, { month: 'long', year: 'numeric' })

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Calendar</h1>
          <div className="sub">Scheduled tasks appear here automatically.</div>
        </div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <button className="btn btn-ghost" onClick={() => setCursor(new Date(cursor.getFullYear(), cursor.getMonth() - 1, 1))}>←</button>
          <strong style={{ minWidth: 150, textAlign: 'center' }}>{monthTitle}</strong>
          <button className="btn btn-ghost" onClick={() => setCursor(new Date(cursor.getFullYear(), cursor.getMonth() + 1, 1))}>→</button>
          <button className="btn btn-ghost" onClick={() => { const d = new Date(); setCursor(new Date(d.getFullYear(), d.getMonth(), 1)) }}>Today</button>
        </div>
      </div>

      {error && <div className="error-banner">{error}</div>}

      <div className="cal-layout">
        <div className="card" style={{ overflow: 'hidden' }}>
          <div className="cal-grid" style={{ background: 'var(--surface)' }}>
            {WEEKDAYS.map(d => <div key={d} className="cal-dow">{d}</div>)}
            {cells.map(day => {
              const inMonth = day.getMonth() === cursor.getMonth()
              const isToday = day.toDateString() === today.toDateString()
              const dayEvents = eventsOn(day)
              return (
                <div key={day.toISOString()} className={`cal-cell${inMonth ? '' : ' other'}${isToday ? ' today' : ''}`}>
                  <div className="cal-daynum">{day.getDate()}</div>
                  {dayEvents.slice(0, 3).map((ev, i) => (
                    <button key={`${ev.eventId}-${i}`} className={`cal-event${ev.source === 'Task' ? ' task' : ''}`}
                      title={ev.title} onClick={() => setSelected(ev)}>
                      {ev.source === 'Task' ? '✓ ' : ''}{ev.title}
                    </button>
                  ))}
                  {dayEvents.length > 3 && <div className="muted" style={{ fontSize: 11 }}>+{dayEvents.length - 3} more</div>}
                </div>
              )
            })}
          </div>
        </div>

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
                <input className="input" placeholder="Title" value={title} onChange={e => setTitle(e.target.value)} required />
                <input className="input" type="date" value={date} onChange={e => setDate(e.target.value)} required aria-label="Date" />
                <div style={{ display: 'flex', gap: 8 }}>
                  <input className="input" type="time" value={startTime} onChange={e => setStartTime(e.target.value)} aria-label="Start" />
                  <input className="input" type="time" value={endTime} onChange={e => setEndTime(e.target.value)} aria-label="End" />
                </div>
                <label className="field" style={{ marginBottom: 0 }}>Colour</label>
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
            </>
          )}
        </div>
      </div>
    </>
  )
}
