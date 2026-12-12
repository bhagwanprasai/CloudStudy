import { useEffect, useState, type FormEvent, type KeyboardEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { api, ApiError } from '../api/client'
import type { PagedResult, Note, SubTask, Task, TaskPriority, TaskStatus } from '../api/types'

const PRIORITIES: TaskPriority[] = ['Low', 'Medium', 'High', 'Urgent']
const STATUSES: TaskStatus[] = ['Todo', 'InProgress', 'Done', 'Cancelled']
const RECURRENCE = ['None', 'Daily', 'Weekly', 'Monthly', 'Yearly'] as const

const toLocal = (iso: string | null) => {
  if (!iso) return ''
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return ''
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}
const fromLocal = (v: string) => (v ? new Date(v).toISOString() : null)

export default function TaskEditModal({ task, onClose, onSaved, onToast }: {
  task: Task
  onClose: () => void
  onSaved: () => void
  onToast: (msg: string) => void
}) {
  const navigate = useNavigate()
  const [current, setCurrent] = useState(task)
  const [title, setTitle] = useState(task.title)
  const [description, setDescription] = useState(task.description ?? '')
  const [status, setStatus] = useState<TaskStatus>(task.status)
  const [priority, setPriority] = useState<TaskPriority>(task.priority)
  const [start, setStart] = useState(toLocal(task.startDate))
  const [due, setDue] = useState(toLocal(task.dueDate))
  const [isAllDay, setIsAllDay] = useState(task.isAllDay)
  const [reminder, setReminder] = useState(toLocal(task.reminderAt))
  const [recurrence, setRecurrence] = useState(task.recurrence)
  const [recurrenceInterval, setRecurrenceInterval] = useState(task.recurrenceInterval)
  const [recurrenceEnd, setRecurrenceEnd] = useState(toLocal(task.recurrenceEndDate))
  const [tags, setTags] = useState(task.tags.join(', '))
  const [newSubTask, setNewSubTask] = useState('')
  const [linkedNotes, setLinkedNotes] = useState<Note[]>([])
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    api<PagedResult<Note>>(`/api/notes?taskId=${task.id}&pageSize=10`)
      .then(r => setLinkedNotes(r.items))
      .catch(() => setLinkedNotes([]))
  }, [task.id])

  useEffect(() => {
    const onKey = (e: globalThis.KeyboardEvent) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  async function save(e?: FormEvent) {
    e?.preventDefault()
    if (!title.trim()) { setError('Title is required'); return }
    setSaving(true)
    setError(null)
    try {
      await api(`/api/tasks/${task.id}`, {
        method: 'PUT',
        body: JSON.stringify({
          title: title.trim(),
          description: description.trim() || null,
          status,
          priority,
          startDate: fromLocal(start),
          dueDate: fromLocal(due),
          isAllDay,
          estimatedMinutes: current.estimatedMinutes,
          reminderAt: fromLocal(reminder),
          recurrence,
          recurrenceInterval: recurrence === 'None' ? 1 : recurrenceInterval,
          recurrenceEndDate: recurrence === 'None' ? null : fromLocal(recurrenceEnd),
          tags: tags.split(',').map(t => t.trim()).filter(Boolean),
        }),
      })
      onToast('Task saved')
      onSaved()
      onClose()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not save task')
    } finally {
      setSaving(false)
    }
  }

  async function subTaskAction(action: () => Promise<Task>) {
    setError(null)
    try {
      setCurrent(await action())
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Subtask action failed')
    }
  }
  const addSubTask = () => {
    const t = newSubTask.trim()
    if (!t) return
    subTaskAction(() =>
      api<Task>(`/api/tasks/${task.id}/subtasks`, { method: 'POST', body: JSON.stringify({ title: t }) })
    ).then(() => setNewSubTask(''))
  }
  const toggleSubTask = (st: SubTask) =>
    subTaskAction(() =>
      api<Task>(`/api/tasks/${task.id}/subtasks/${st.id}`, {
        method: 'PATCH',
        body: JSON.stringify({ isCompleted: !st.isCompleted }),
      }))
  const deleteSubTask = (st: SubTask) =>
    subTaskAction(() =>
      api<Task>(`/api/tasks/${task.id}/subtasks/${st.id}`, { method: 'DELETE' }))

  const done = current.subTasks.filter(s => s.isCompleted).length

  return (
    <div className="modal-overlay" onMouseDown={onClose} role="dialog" aria-modal="true" aria-label="Edit task">
      <form className="modal" onSubmit={save} onMouseDown={e => e.stopPropagation()}>
        <div className="modal-head">
          <h3>Edit task</h3>
          <button type="button" className="icon-btn" onClick={onClose} aria-label="Close">✕</button>
        </div>

        {error && <div className="error-banner">{error}</div>}

        <div className="form-grid">
          <div className="full">
            <label className="field" htmlFor="ef-title">Title</label>
            <input id="ef-title" className="input" value={title} onChange={e => setTitle(e.target.value)} autoFocus />
          </div>

          <div className="full">
            <label className="field" htmlFor="ef-desc">Description</label>
            <textarea id="ef-desc" className="input" rows={3} value={description} onChange={e => setDescription(e.target.value)} />
          </div>

          <div>
            <label className="field" htmlFor="ef-priority">Priority</label>
            <select id="ef-priority" className="input" value={priority} onChange={e => setPriority(e.target.value as TaskPriority)}>
              {PRIORITIES.map(p => <option key={p}>{p}</option>)}
            </select>
          </div>
          <div>
            <label className="field" htmlFor="ef-status">Status</label>
            <select id="ef-status" className="input" value={status} onChange={e => setStatus(e.target.value as TaskStatus)}>
              {STATUSES.map(s => <option key={s}>{s}</option>)}
            </select>
          </div>

          <div>
            <label className="field" htmlFor="ef-start">Start</label>
            <input id="ef-start" className="input" type="datetime-local" value={start} onChange={e => setStart(e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="ef-due">Due</label>
            <input id="ef-due" className="input" type="datetime-local" value={due} onChange={e => setDue(e.target.value)} />
          </div>

          <div>
            <label className="field" htmlFor="ef-reminder">Reminder</label>
            <div style={{ display: 'flex', gap: 6 }}>
              <input id="ef-reminder" className="input" type="datetime-local" value={reminder} onChange={e => setReminder(e.target.value)} />
              {reminder && <button type="button" className="btn btn-ghost btn-sm" onClick={() => setReminder('')}>Clear</button>}
            </div>
          </div>
          <div>
            <label className="field" htmlFor="ef-recur">Repeat</label>
            <select id="ef-recur" className="input" value={recurrence} onChange={e => setRecurrence(e.target.value)}>
              {RECURRENCE.map(r => <option key={r} value={r}>{r === 'None' ? 'Does not repeat' : r}</option>)}
            </select>
          </div>

          {recurrence !== 'None' && (
            <>
              <div>
                <label className="field" htmlFor="ef-interval">Every</label>
                <input id="ef-interval" className="input" type="number" min={1} max={365} value={recurrenceInterval}
                  onChange={e => setRecurrenceInterval(Math.max(1, Number(e.target.value) || 1))} />
              </div>
              <div>
                <label className="field" htmlFor="ef-recur-end">Repeat until (optional)</label>
                <input id="ef-recur-end" className="input" type="datetime-local" value={recurrenceEnd} onChange={e => setRecurrenceEnd(e.target.value)} />
              </div>
            </>
          )}

          <div className="full">
            <label className="field" htmlFor="ef-tags">Tags (comma separated)</label>
            <input id="ef-tags" className="input" value={tags} onChange={e => setTags(e.target.value)} placeholder="home, finance" />
          </div>

          <div className="full">
            <label className="field">Subtasks{current.subTasks.length > 0 ? ` — ${done}/${current.subTasks.length} done` : ''}</label>
            <div>
              {current.subTasks.map(st => (
                <div key={st.id} className={`subtask-row${st.isCompleted ? ' done' : ''}`}>
                  <input type="checkbox" checked={st.isCompleted} onChange={() => toggleSubTask(st)} aria-label={`Toggle ${st.title}`} />
                  <span style={{ flex: 1 }}>{st.title}</span>
                  <button type="button" className="icon-btn" onClick={() => deleteSubTask(st)} aria-label="Delete subtask">✕</button>
                </div>
              ))}
              <div style={{ display: 'flex', gap: 6, marginTop: 6 }}>
                <input className="input" value={newSubTask} placeholder="Add a subtask…"
                  onChange={e => setNewSubTask(e.target.value)}
                  onKeyDown={(e: KeyboardEvent<HTMLInputElement>) => e.key === 'Enter' && (e.preventDefault(), addSubTask())} />
                <button type="button" className="btn btn-ghost" onClick={addSubTask}>Add</button>
              </div>
            </div>
          </div>

          {linkedNotes.length > 0 && (
            <div className="full">
              <span className="field">Linked notes</span>
              <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                {linkedNotes.map(n => (
                  <button key={n.id} type="button" className="chip-link"
                    onClick={() => { onClose(); navigate(`/notes?note=${n.id}`) }}>
                    ✎ {n.title || 'Untitled'}
                  </button>
                ))}
              </div>
            </div>
          )}
        </div>

        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginTop: 16 }}>
          <label style={{ display: 'flex', gap: 8, alignItems: 'center', fontSize: 13 }}>
            <input type="checkbox" checked={isAllDay} onChange={e => setIsAllDay(e.target.checked)} /> All day
          </label>
          <div style={{ display: 'flex', gap: 8 }}>
            <button type="button" className="btn btn-ghost" onClick={onClose}>Cancel</button>
            <button type="submit" className="btn btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save changes'}</button>
          </div>
        </div>
      </form>
    </div>
  )
}
