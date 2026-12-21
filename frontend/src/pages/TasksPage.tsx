import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api, ApiError } from '../api/client'
import type { PagedResult, Routine, Task, TaskPriority, TaskStats } from '../api/types'
import TaskEditModal from '../components/TaskEditModal'
import { describeParsed, parseQuickTitle } from '../lib/taskParse'

type Tab = 'all' | 'today' | 'upcoming' | 'overdue' | 'done' | 'routines'

const PRIORITIES: TaskPriority[] = ['Low', 'Medium', 'High', 'Urgent']
const DAY_LABELS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']
const RECURRENCES = ['None', 'Daily', 'Weekly', 'Monthly', 'Yearly'] as const
const DURATIONS = [15, 30, 45, 60, 90, 120, 240]
const pad2 = (n: number) => String(n).padStart(2, '0')
const localDateStr = (d: Date) => `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`
const addMinutesToTime = (time: string, mins: number) => {
  const [h, m] = time.split(':').map(Number)
  const total = (((h * 60 + m + mins) % 1440) + 1440) % 1440
  return `${pad2(Math.floor(total / 60))}:${pad2(total % 60)}`
}

export default function TasksPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const [tab, setTab] = useState<Tab>('all')
  const [tasks, setTasks] = useState<Task[]>([])
  const [stats, setStats] = useState<TaskStats | null>(null)
  const [search, setSearch] = useState('')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)
  const [editing, setEditing] = useState<Task | null>(null)
  const [routines, setRoutines] = useState<Routine[]>([])
  const [editingTitleId, setEditingTitleId] = useState<string | null>(null)
  const [titleDraft, setTitleDraft] = useState('')

  // --- Task composer state (single form for tasks, recurring tasks, and routines) ---
  const [title, setTitle] = useState('')
  const [date, setDate] = useState('')
  const [startTime, setStartTime] = useState('09:00')
  const [endTime, setEndTime] = useState('09:30')
  const [allDay, setAllDay] = useState(false)
  const [priority, setPriority] = useState<TaskPriority>('Medium')
  const [priorityTouched, setPriorityTouched] = useState(false)
  const [estimatedMinutes, setEstimatedMinutes] = useState(30)
  const [recurrence, setRecurrence] = useState<(typeof RECURRENCES)[number]>('None')
  const [recurrenceInterval, setRecurrenceInterval] = useState(1)
  const [recurrenceEnd, setRecurrenceEnd] = useState('')
  const [reminder, setReminder] = useState('none') // minutes before start: none|15|60|1440
  const [tagsText, setTagsText] = useState('')
  const [subtasksText, setSubtasksText] = useState('')
  const [isRoutine, setIsRoutine] = useState(false)
  const [weekdays, setWeekdays] = useState(() => 1 << ((new Date().getDay() + 6) % 7))
  const [formError, setFormError] = useState<string | null>(null)

  const tz = Intl.DateTimeFormat().resolvedOptions().timeZone

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      let items: Task[]
      if (tab === 'routines') {
        const page = await api<PagedResult<Task>>('/api/tasks?routineOnly=true&pageSize=100&sortBy=dueDate')
        items = page.items
      } else if (tab === 'today') {
        items = await api<Task[]>(`/api/tasks/today?tz=${encodeURIComponent(tz)}`)
      } else if (tab === 'upcoming') {
        items = await api<Task[]>(`/api/tasks/upcoming?days=7&tz=${encodeURIComponent(tz)}`)
      } else if (tab === 'overdue') {
        const page = await api<PagedResult<Task>>('/api/tasks/overdue?pageSize=100')
        items = page.items
      } else {
        const params = new URLSearchParams({ pageSize: '100', sortBy: 'dueDate' })
        if (tab === 'done') params.set('status', 'Done')
        else params.set('includeCompleted', 'false')
        if (search.trim()) params.set('search', search.trim())
        const page = await api<PagedResult<Task>>(`/api/tasks?${params}`)
        items = page.items
      }
      if (search.trim() && tab !== 'all' && tab !== 'done') {
        const q = search.trim().toLowerCase()
        items = items.filter(t => t.title.toLowerCase().includes(q))
      }
      setTasks(items)
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load tasks')
    } finally {
      setLoading(false)
    }
  }, [tab, search, tz])

  const loadStats = useCallback(async () => {
    try {
      setStats(await api<TaskStats>(`/api/tasks/stats?tz=${encodeURIComponent(tz)}`))
    } catch {
      /* stats are decorative */
    }
  }, [tz])

  const loadRoutines = useCallback(async () => {
    try {
      setRoutines(await api<Routine[]>('/api/tasks/routines'))
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load routines')
    }
  }, [])

  useEffect(() => { if (tab === 'routines') loadRoutines() }, [tab, loadRoutines])
  useEffect(() => { load() }, [load])
  useEffect(() => { loadStats() }, [loadStats])
  // Deep link from Home: /tasks?task=<id> opens that task's editor.
  useEffect(() => {
    const id = searchParams.get('task')
    if (!id) return
    const t = tasks.find(x => x.id === id)
    if (t) {
      setEditing(t)
      const next = new URLSearchParams(searchParams)
      next.delete('task')
      setSearchParams(next, { replace: true })
    }
  }, [tasks, searchParams, setSearchParams])
  useEffect(() => {
    if (!toast) return
    const id = setTimeout(() => setToast(null), 3500)
    return () => clearTimeout(id)
  }, [toast])

  function startTitleEdit(t: Task) {
    setEditingTitleId(t.id)
    setTitleDraft(t.title)
  }

  function cancelTitleEdit() {
    setEditingTitleId(null)
    setTitleDraft('')
  }

  async function saveTitleEdit(t: Task) {
    const trimmed = titleDraft.trim()
    if (!trimmed || trimmed === t.title) { cancelTitleEdit(); return }
    try {
      await api(`/api/tasks/${t.id}`, {
        method: 'PUT',
        body: JSON.stringify({
          title: trimmed,
          description: t.description,
          status: t.status,
          priority: t.priority,
          startDate: t.startDate,
          dueDate: t.dueDate,
          isAllDay: t.isAllDay,
          estimatedMinutes: t.estimatedMinutes,
          reminderAt: t.reminderAt,
          recurrence: t.recurrence,
          recurrenceInterval: t.recurrenceInterval,
          recurrenceEndDate: t.recurrenceEndDate,
          tags: t.tags,
        }),
      })
      cancelTitleEdit()
      await Promise.all([load(), loadStats()])
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not update task title')
    }
  }

  async function addTask(e: FormEvent) {
    e.preventDefault()
    setFormError(null)
    if (!title.trim()) { setFormError('Give the task a title'); return }
    if (isRoutine && weekdays === 0) { setFormError('Pick at least one weekday for the routine'); return }

    const todayStr = localDateStr(new Date())
    // Inline tokens in the title ("tomorrow 9am #work !high") fill fields that
    // weren't set explicitly; explicit form choices always win.
    const parsed = title.trim() ? parseQuickTitle(title) : null
    const effectiveTitle = (parsed?.title ?? '').trim() || title.trim()
    const effectiveDate = date || parsed?.date || ''
    const effectiveStart = !allDay && parsed?.time ? parsed.time : startTime
    const effectiveEnd = !allDay && parsed?.time ? addMinutesToTime(parsed.time, 30) : endTime
    const effectivePriority = !priorityTouched && parsed?.priority ? parsed.priority : priority
    const effectiveTags = [...new Set([
      ...tagsText.split(',').map(t => t.trim()).filter(Boolean),
      ...(parsed?.tags ?? []),
    ])]

    let startDate: Date | null = null
    let dueDate: Date | null = null
    if (effectiveDate) {
      startDate = new Date(allDay ? `${effectiveDate}T00:00:00` : `${effectiveDate}T${effectiveStart}:00`)
      dueDate = allDay ? startDate : new Date(`${effectiveDate}T${effectiveEnd}:00`)
      if (!allDay && dueDate <= startDate) { setFormError('End time must be after start time'); return }
    } else if (isRoutine && !allDay) {
      // Routine time-of-day with no explicit date means today at the start time.
      dueDate = new Date(`${todayStr}T${effectiveStart}:00`)
    } else if (!isRoutine && recurrence !== 'None') {
      // A recurring task needs an anchor date: default to today.
      dueDate = new Date(allDay ? `${todayStr}T00:00:00` : `${todayStr}T${effectiveEnd}:00`)
      startDate = allDay ? dueDate : new Date(`${todayStr}T${effectiveStart}:00`)
    }

    const reminderAt = reminder !== 'none' && (startDate ?? dueDate)
      ? new Date((startDate ?? dueDate)!.getTime() - Number(reminder) * 60000)
      : null

    try {
      const created = await api<Task>('/api/tasks', {
        method: 'POST',
        body: JSON.stringify({
          title: effectiveTitle,
          priority: effectivePriority,
          startDate: startDate?.toISOString() ?? null,
          dueDate: dueDate?.toISOString() ?? null,
          isAllDay: allDay,
          estimatedMinutes,
          reminderAt: reminderAt?.toISOString() ?? null,
          recurrence: isRoutine ? 'None' : recurrence,
          recurrenceInterval: recurrence === 'None' ? 1 : Math.max(1, recurrenceInterval),
          recurrenceEndDate: !isRoutine && recurrence !== 'None' && recurrenceEnd
            ? new Date(`${recurrenceEnd}T23:59:59`).toISOString() : null,
          tags: effectiveTags,
          subTasks: subtasksText.split('\n').map(t => t.trim()).filter(Boolean),
          isRoutine,
          weekdays: isRoutine ? weekdays : null,
          timeZoneId: tz,
        }),
      })
      setTitle('')
      setSubtasksText('')
      setTagsText('')
      setRecurrence('None')
      setRecurrenceInterval(1)
      setRecurrenceEnd('')
      setIsRoutine(false)
      setPriorityTouched(false)
      if (isRoutine) {
        const isToday = created.routineDate === todayStr
        setToast(isToday
          ? 'Routine created — today\'s instance was added'
          : 'Routine created — instances appear on scheduled weekdays')
      }
      await Promise.all([load(), loadStats(), loadRoutines()])
    } catch (err) {
      setFormError(err instanceof ApiError ? err.message : 'Could not create task')
    }
  }

  async function complete(t: Task) {
    setTasks(prev => prev.map(x => (x.id === t.id ? { ...x, status: 'Done' } : x)))
    try {
      const res = await api<{ completed: Task; nextOccurrence: Task | null }>(`/api/tasks/${t.id}/complete`, { method: 'POST' })
      if (res.nextOccurrence) {
        const next = new Date(res.nextOccurrence.dueDate ?? res.nextOccurrence.startDate ?? '')
        setToast(`Done! Next occurrence created${next.getTime() ? ` for ${next.toLocaleDateString()}` : ''}.`)
      }
      loadStats()
      load()
    } catch {
      load()
    }
  }

  async function reopen(t: Task) {
    try {
      await api(`/api/tasks/${t.id}/reopen`, { method: 'POST' })
      await Promise.all([load(), loadStats()])
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not reopen task')
    }
  }

  async function duplicate(t: Task) {
    try {
      await api(`/api/tasks/${t.id}/duplicate`, { method: 'POST' })
      await Promise.all([load(), loadStats()])
      setToast('Task duplicated')
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not duplicate task')
    }
  }

  async function remove(t: Task) {
    if (!window.confirm(`Delete “${t.title}”?`)) return
    try {
      await api(`/api/tasks/${t.id}`, { method: 'DELETE' })
      setTasks(prev => prev.filter(x => x.id !== t.id))
      loadStats()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not delete task')
    }
  }

  async function skipTask(t: Task) {
    try {
      await api(`/api/tasks/${t.id}/status`, { method: 'PATCH', body: JSON.stringify({ status: 'Cancelled' }) })
      setToast(`Skipped today — it won't come back until tomorrow`)
      await Promise.all([load(), loadStats()])
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not skip task')
    }
  }

  async function toggleRoutine(r: Routine) {
    try {
      await api(`/api/tasks/routines/${r.id}`, {
        method: 'PUT',
        body: JSON.stringify({
          title: r.title, description: r.description, weekdays: r.weekdays,
          timeOfDayMinutes: r.timeOfDayMinutes, estimatedMinutes: r.estimatedMinutes,
          priority: r.priority, reminderMinutesBefore: r.reminderMinutesBefore,
          tags: r.tags, checklist: r.checklist, startDate: r.startDate, endDate: r.endDate,
          timeZoneId: r.timeZoneId, isActive: !r.isActive,
        }),
      })
      await loadRoutines()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not update routine')
    }
  }

  async function removeRoutine(r: Routine) {
    if (!window.confirm(`Delete routine “${r.title}”? Today's instance stays as a normal task.`)) return
    try {
      await api(`/api/tasks/routines/${r.id}`, { method: 'DELETE' })
      setRoutines(prev => prev.filter(x => x.id !== r.id))
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not delete routine')
    }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Tasks</h1>
          <div className="sub">
            {stats
              ? `${stats.todo} to do · ${stats.overdue} overdue · ${stats.dueToday} due today · ${stats.completedThisWeek} done this week`
              : 'Loading overview…'}
          </div>
        </div>
        <input className="input" style={{ maxWidth: 240 }} placeholder="Search tasks…"
          value={search} onChange={e => setSearch(e.target.value)} />
      </div>

      <form className="card task-add-v2" onSubmit={addTask}>
        {formError && <div className="error-banner" style={{ marginBottom: 0 }}>{formError}</div>}
        <div className="task-add-row">
          <input className="input" placeholder="Add a task… try: report tomorrow 9am #work !high" value={title}
            onChange={e => setTitle(e.target.value)} aria-label="Task title" />
          <button className="btn btn-primary" type="submit" disabled={!title.trim()}>Add task</button>
        </div>
        {title.trim() && describeParsed(parseQuickTitle(title)).length > 0 && (
          <div className="task-meta" style={{ marginTop: -4 }} aria-live="polite">
            <span className="muted">Parsed:</span>
            {describeParsed(parseQuickTitle(title)).map(chip => (
              <span key={chip} className="chip" style={{ background: 'var(--accent-soft)', color: 'var(--accent)' }}>{chip}</span>
            ))}
          </div>
        )}
        <div className="task-add-controls">
          <label>Due date
            <input className="input" type="date" value={date} onChange={e => setDate(e.target.value)} aria-label="Due date" />
          </label>
          {!allDay && (
            <>
              <label>Start
                <input className="input" type="time" value={startTime} onChange={e => setStartTime(e.target.value)} aria-label="Start time" />
              </label>
              <label>End
                <input className="input" type="time" value={endTime} onChange={e => setEndTime(e.target.value)} aria-label="End time" />
              </label>
            </>
          )}
          <label className="check">
            <input type="checkbox" checked={allDay} onChange={e => setAllDay(e.target.checked)} /> All-day
          </label>
          <label>Priority
            <select className="input" value={priority} onChange={e => { setPriority(e.target.value as TaskPriority); setPriorityTouched(true) }} aria-label="Priority">
              {PRIORITIES.map(p => <option key={p} value={p}>{p}</option>)}
            </select>
          </label>
          <label>Duration
            <select className="input" value={estimatedMinutes} onChange={e => setEstimatedMinutes(Number(e.target.value))} aria-label="Estimated minutes">
              {DURATIONS.map(m => <option key={m} value={m}>{m} min</option>)}
            </select>
          </label>
        </div>
        <div className="task-add-controls">
          <label>Repeats
            <select className="input" value={recurrence} disabled={isRoutine}
              onChange={e => setRecurrence(e.target.value as (typeof RECURRENCES)[number])} aria-label="Recurrence">
              {RECURRENCES.map(r => <option key={r} value={r}>{r === 'None' ? 'Does not repeat' : `Every ${r.toLowerCase().replace('daily', 'day').replace('weekly', 'week').replace('monthly', 'month').replace('yearly', 'year')}`}</option>)}
            </select>
          </label>
          {recurrence !== 'None' && !isRoutine && (
            <>
              <label>Every #
                <input className="input" type="number" min={1} max={365} style={{ width: 72 }}
                  value={recurrenceInterval} onChange={e => setRecurrenceInterval(Number(e.target.value))} aria-label="Recurrence interval" />
              </label>
              <label>Until
                <input className="input" type="date" value={recurrenceEnd} onChange={e => setRecurrenceEnd(e.target.value)} aria-label="Recurrence end date" />
              </label>
            </>
          )}
          <label>Remind me
            <select className="input" value={reminder} onChange={e => setReminder(e.target.value)} aria-label="Reminder">
              <option value="none">No reminder</option>
              <option value="15">15 min before</option>
              <option value="60">1 hour before</option>
              <option value="1440">1 day before</option>
            </select>
          </label>
          <label style={{ flex: '1 1 180px' }}>Tags
            <input className="input" placeholder="work, urgent…" value={tagsText}
              onChange={e => setTagsText(e.target.value)} aria-label="Tags" />
          </label>
        </div>
        <div className="task-add-controls">
          <label className="check">
            <input type="checkbox" checked={isRoutine}
              onChange={e => setIsRoutine(e.target.checked)} aria-label="Make this a routine" />
            <span><strong>Routine</strong> <span className="muted">— repeats on chosen weekdays as its own task each day (manage under the Routines tab)</span></span>
          </label>
          {isRoutine && (
            <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }} role="group" aria-label="Routine weekdays">
              {DAY_LABELS.map((d, i) => (
                <button key={d} type="button" className={`tab${weekdays & (1 << i) ? ' active' : ''}`}
                  onClick={() => setWeekdays(prev => (prev & (1 << i) ? prev & ~(1 << i) : prev | (1 << i)))}>{d}</button>
              ))}
            </div>
          )}
        </div>
        <textarea className="input" rows={2} value={subtasksText} onChange={e => setSubtasksText(e.target.value)}
          aria-label="Subtasks or checklist"
          placeholder={isRoutine ? 'Routine checklist — one item per line (optional)' : 'Subtasks — one per line (optional)'} />
      </form>

      <div className="tabs" role="tablist">
        {([['all', 'All'], ['today', 'Today'], ['upcoming', 'Upcoming'], ['overdue', 'Overdue'], ['done', 'Done'], ['routines', 'Routines']] as [Tab, string][]).map(([key, label]) => (
          <button key={key} role="tab" aria-selected={tab === key}
            className={`tab${tab === key ? ' active' : ''}`}
            onClick={() => setTab(key)}>{label}</button>
        ))}
      </div>

      {error && <div className="error-banner">{error}</div>}

      {tab === 'routines' ? (
        <div style={{ display: 'grid', gap: 12 }}>
          <p className="muted" style={{ margin: 0, fontSize: 13 }}>
            Routines are just tasks with a weekday schedule — create one from the task box above by ticking
            <strong> Routine</strong> and picking days. Each scheduled day materializes a normal task (with the ↻ badge)
            that shows up in Today and on the Calendar. Skip an instance from its task row (⏭) and it stays gone today.
          </p>
          {routines.length === 0 ? (
            <div className="card empty">No routines yet. Tick “Routine” in the task box above — e.g. “Morning pages”, Mon–Fri at 07:00.</div>
          ) : routines.map(r => (
            <div key={r.id} className="card" style={{ padding: '14px 16px', opacity: r.isActive ? 1 : 0.65 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 10, flexWrap: 'wrap', alignItems: 'flex-start' }}>
                <div>
                  <strong>{r.title}</strong>
                  <div className="task-meta" style={{ marginTop: 6 }}>
                    {DAY_LABELS.map((d, i) => (
                      <span key={d} className="chip" style={r.weekdays & (1 << i)
                        ? { background: 'var(--accent)', color: '#fff' }
                        : { background: 'var(--surface-2)' }}>{d}</span>
                    ))}
                    <span>{r.timeOfDayMinutes == null
                      ? 'All-day'
                      : `${String(Math.floor(r.timeOfDayMinutes / 60)).padStart(2, '0')}:${String(r.timeOfDayMinutes % 60).padStart(2, '0')} · ${r.estimatedMinutes}m`}</span>
                    {!r.isActive && <span className="chip" style={{ background: 'var(--surface-2)' }}>Paused</span>}
                    <span title="Current streak of completed scheduled days">🔥 {r.currentStreakDays}d streak</span>
                    <span>{r.completedLast7}/{r.scheduledLast7} this week</span>
                    <span>{r.completionPercent30}% (30d)</span>
                    {r.checklist.length > 0 && <span>{r.checklist.length} checklist items</span>}
                  </div>
                </div>
                <div style={{ display: 'flex', gap: 6 }}>
                  <button className="btn btn-ghost btn-sm" onClick={() => toggleRoutine(r)}>{r.isActive ? 'Pause' : 'Resume'}</button>
                  <button className="btn btn-danger btn-sm" onClick={() => removeRoutine(r)}>Delete</button>
                </div>
              </div>
            </div>
          ))}

          <div className="card">
            <div style={{ padding: '12px 16px 4px' }}>
              <strong>Routine tasks</strong>
              <span className="muted" style={{ fontSize: 13 }}> — instances materialized from the templates above (normal tasks don't appear here)</span>
            </div>
            {tasks.length === 0 ? (
              <div className="empty" style={{ padding: 20 }}>No routine instances yet.</div>
            ) : (
              <div className="task-list">
                {tasks.map(t => (
                  <TaskRow key={t.id} task={t} onEdit={() => setEditing(t)} onComplete={complete} onReopen={reopen} onDelete={remove} onDuplicate={duplicate} onSkip={skipTask}
                    editingTitle={editingTitleId === t.id} titleDraft={titleDraft}
                    onTitleDraft={setTitleDraft} onStartTitleEdit={() => startTitleEdit(t)}
                    onSaveTitle={() => saveTitleEdit(t)} onCancelTitle={cancelTitleEdit} />
                ))}
              </div>
            )}
          </div>
        </div>
      ) : (
      <div className="card">
        {loading ? (
          <div className="empty">Loading…</div>
        ) : tasks.length === 0 ? (
          <div className="empty">Nothing here. {tab === 'all' && 'Add your first task above.'}</div>
        ) : (
          <div className="task-list">
            {tasks.map(t => (
              <TaskRow key={t.id} task={t} onEdit={() => setEditing(t)} onComplete={complete} onReopen={reopen} onDelete={remove} onDuplicate={duplicate} onSkip={skipTask}
                    editingTitle={editingTitleId === t.id} titleDraft={titleDraft}
                    onTitleDraft={setTitleDraft} onStartTitleEdit={() => startTitleEdit(t)}
                    onSaveTitle={() => saveTitleEdit(t)} onCancelTitle={cancelTitleEdit} />
            ))}
          </div>
        )}
      </div>

      )}

      {editing && (
        <TaskEditModal
          task={editing}
          onClose={() => setEditing(null)}
          onSaved={() => { load(); loadStats() }}
          onToast={setToast}
        />
      )}
      {toast && <div className="toast">{toast}</div>}
    </>
  )
}

function TaskRow({ task, onEdit, onComplete, onReopen, onDelete, onDuplicate, onSkip,
  editingTitle, titleDraft, onTitleDraft, onStartTitleEdit, onSaveTitle, onCancelTitle }: {
  task: Task
  onEdit: () => void
  onComplete: (t: Task) => void
  onReopen: (t: Task) => void
  onDelete: (t: Task) => void
  onDuplicate: (t: Task) => void
  onSkip: (t: Task) => void
  editingTitle: boolean
  titleDraft: string
  onTitleDraft: (v: string) => void
  onStartTitleEdit: () => void
  onSaveTitle: () => void
  onCancelTitle: () => void
}): ReactNode {
  const done = task.status === 'Done'
  const due = task.dueDate ? new Date(task.dueDate) : null
  const dueLabel = due
    ? due.toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })
    : null
  const recurring = task.recurrence !== 'None'
  const subDone = task.subTasks.filter(s => s.isCompleted).length

  return (
    <div className="task-row task-row-clickable" onClick={onEdit} title="Click to edit">
      <span onClick={e => e.stopPropagation()} style={{ display: 'inline-flex' }}>
        <input type="checkbox" className="task-check" checked={done}
          onChange={() => (done ? onReopen(task) : onComplete(task))} aria-label={done ? 'Reopen task' : 'Complete task'} />
      </span>
      <div style={{ flex: 1, minWidth: 0 }}>
        {editingTitle ? (
          <input className="input" style={{ maxWidth: 420 }} autoFocus value={titleDraft}
            aria-label="Edit task title"
            onClick={e => e.stopPropagation()}
            onChange={e => onTitleDraft(e.target.value)}
            onKeyDown={e => {
              if (e.key === 'Enter') { e.preventDefault(); onSaveTitle() }
              else if (e.key === 'Escape') { e.preventDefault(); onCancelTitle() }
            }}
            onBlur={onSaveTitle} />
        ) : (
          <button className={`task-title task-link${done ? ' done' : ''}`} onClick={onEdit} title="Edit task">
            {task.title}
          </button>
        )}
        <div className="task-meta">
          <span className={`chip badge-priority-${task.priority}`}>{task.priority}</span>
          {dueLabel && (
            <span className={task.isOverdue && !done ? 'overdue' : ''}>
              {dueLabel}{task.isOverdue && !done ? ' · overdue' : ''}
            </span>
          )}
          {recurring && <span title={`Repeats ${task.recurrence.toLowerCase()}`}>🔁 {task.recurrence}</span>}
          {task.routineTemplateId && <span title="Materialized from a routine template">↻ Routine{task.routineDate ? ` · ${task.routineDate}` : ''}</span>}
          {task.reminderAt && <span title={`Reminder ${new Date(task.reminderAt).toLocaleString()}`}>🔔 {new Date(task.reminderAt).toLocaleDateString()}</span>}
          {task.tags.map(tag => <span key={tag} className="chip" style={{ background: 'var(--surface-2)' }}>#{tag}</span>)}
          {task.subTasks.length > 0 && <span>{subDone}/{task.subTasks.length} subtasks</span>}
        </div>
      </div>
      {task.routineTemplateId && !done && task.status !== 'Cancelled' && (
        <button className="icon-btn" title="Skip today (won't be recreated today)" aria-label="Skip today" onClick={e => { e.stopPropagation(); onSkip(task) }}>⏭</button>
      )}
      <button className="icon-btn" title="Quick-edit title" aria-label="Quick-edit title" onClick={e => { e.stopPropagation(); onStartTitleEdit() }}>✎</button>
      <button className="icon-btn" title="Open full editor" aria-label="Open full editor" onClick={e => { e.stopPropagation(); onEdit() }}>⋯</button>
      <button className="icon-btn" title="Duplicate task" aria-label="Duplicate task" onClick={e => { e.stopPropagation(); onDuplicate(task) }}>⧉</button>
      <button className="icon-btn" title="Delete task" aria-label="Delete task" onClick={e => { e.stopPropagation(); onDelete(task) }}>🗑</button>
    </div>
  )
}
