import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { api, ApiError } from '../api/client'
import type { PagedResult, Task, TaskPriority, TaskStats } from '../api/types'
import TaskEditModal from '../components/TaskEditModal'

type Tab = 'all' | 'today' | 'upcoming' | 'overdue' | 'done'

const PRIORITIES: TaskPriority[] = ['Low', 'Medium', 'High', 'Urgent']

export default function TasksPage() {
  const [tab, setTab] = useState<Tab>('all')
  const [tasks, setTasks] = useState<Task[]>([])
  const [stats, setStats] = useState<TaskStats | null>(null)
  const [search, setSearch] = useState('')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)
  const [editing, setEditing] = useState<Task | null>(null)

  const [title, setTitle] = useState('')
  const [due, setDue] = useState('')
  const [priority, setPriority] = useState<TaskPriority>('Medium')

  const tz = Intl.DateTimeFormat().resolvedOptions().timeZone

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      let items: Task[]
      if (tab === 'today') {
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

  useEffect(() => { load() }, [load])
  useEffect(() => { loadStats() }, [loadStats])
  useEffect(() => {
    if (!toast) return
    const id = setTimeout(() => setToast(null), 3500)
    return () => clearTimeout(id)
  }, [toast])

  async function addTask(e: FormEvent) {
    e.preventDefault()
    if (!title.trim()) return
    try {
      await api('/api/tasks', {
        method: 'POST',
        body: JSON.stringify({
          title: title.trim(),
          priority,
          dueDate: due ? new Date(due).toISOString() : null,
        }),
      })
      setTitle('')
      setDue('')
      setPriority('Medium')
      await Promise.all([load(), loadStats()])
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not create task')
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

      <form className="card task-add" onSubmit={addTask}>
        <input className="input" placeholder="Add a task and press Enter…" value={title}
          onChange={e => setTitle(e.target.value)} aria-label="Task title" />
        <input className="input" type="datetime-local" value={due} onChange={e => setDue(e.target.value)} aria-label="Due date" />
        <select className="input" value={priority} onChange={e => setPriority(e.target.value as TaskPriority)} aria-label="Priority">
          {PRIORITIES.map(p => <option key={p} value={p}>{p}</option>)}
        </select>
        <button className="btn btn-primary" type="submit">Add</button>
      </form>

      <div className="tabs" role="tablist">
        {([['all', 'All'], ['today', 'Today'], ['upcoming', 'Upcoming'], ['overdue', 'Overdue'], ['done', 'Done']] as [Tab, string][]).map(([key, label]) => (
          <button key={key} role="tab" aria-selected={tab === key}
            className={`tab${tab === key ? ' active' : ''}`}
            onClick={() => setTab(key)}>{label}</button>
        ))}
      </div>

      {error && <div className="error-banner">{error}</div>}

      <div className="card">
        {loading ? (
          <div className="empty">Loading…</div>
        ) : tasks.length === 0 ? (
          <div className="empty">Nothing here. {tab === 'all' && 'Add your first task above.'}</div>
        ) : (
          <div className="task-list">
            {tasks.map(t => (
              <TaskRow key={t.id} task={t} onEdit={() => setEditing(t)} onComplete={complete} onReopen={reopen} onDelete={remove} onDuplicate={duplicate} />
            ))}
          </div>
        )}
      </div>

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

function TaskRow({ task, onEdit, onComplete, onReopen, onDelete, onDuplicate }: {
  task: Task
  onEdit: () => void
  onComplete: (t: Task) => void
  onReopen: (t: Task) => void
  onDelete: (t: Task) => void
  onDuplicate: (t: Task) => void
}): ReactNode {
  const done = task.status === 'Done'
  const due = task.dueDate ? new Date(task.dueDate) : null
  const dueLabel = due
    ? due.toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })
    : null
  const recurring = task.recurrence !== 'None'
  const subDone = task.subTasks.filter(s => s.isCompleted).length

  return (
    <div className="task-row">
      <input type="checkbox" className="task-check" checked={done}
        onChange={() => (done ? onReopen(task) : onComplete(task))} aria-label={done ? 'Reopen task' : 'Complete task'} />
      <div style={{ flex: 1, minWidth: 0 }}>
        <button className={`task-title task-link${done ? ' done' : ''}`} onClick={onEdit} title="Edit task">
          {task.title}
        </button>
        <div className="task-meta">
          <span className={`chip badge-priority-${task.priority}`}>{task.priority}</span>
          {dueLabel && (
            <span className={task.isOverdue && !done ? 'overdue' : ''}>
              {dueLabel}{task.isOverdue && !done ? ' · overdue' : ''}
            </span>
          )}
          {recurring && <span title={`Repeats ${task.recurrence.toLowerCase()}`}>🔁 {task.recurrence}</span>}
          {task.reminderAt && <span title={`Reminder ${new Date(task.reminderAt).toLocaleString()}`}>🔔 {new Date(task.reminderAt).toLocaleDateString()}</span>}
          {task.tags.map(tag => <span key={tag} className="chip" style={{ background: 'var(--surface-2)' }}>#{tag}</span>)}
          {task.subTasks.length > 0 && <span>{subDone}/{task.subTasks.length} subtasks</span>}
        </div>
      </div>
      <button className="icon-btn" title="Duplicate task" aria-label="Duplicate task" onClick={() => onDuplicate(task)}>⧉</button>
      <button className="icon-btn" title="Delete task" aria-label="Delete task" onClick={() => onDelete(task)}>🗑</button>
    </div>
  )
}
