import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { api, ApiError } from '../api/client'
import type { Exercise, WorkoutSession, WorkoutStats, WorkoutTemplate } from '../api/types'

const toLocal = (d: Date) => {
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

type SetEdit = { reps: string; weight: string }

export default function WorkoutPage() {
  const [exercises, setExercises] = useState<Exercise[]>([])
  const [templates, setTemplates] = useState<WorkoutTemplate[]>([])
  const [sessions, setSessions] = useState<WorkoutSession[]>([])
  const [stats, setStats] = useState<WorkoutStats | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)
  const [setEdits, setSetEdits] = useState<Record<string, SetEdit>>({})

  const [exerciseName, setExerciseName] = useState('')
  const [muscleGroup, setMuscleGroup] = useState('')
  const [templateName, setTemplateName] = useState('')
  const [templateItems, setTemplateItems] = useState('Bench Press|4|8\nSquat|3|5')
  const [schedule, setSchedule] = useState<Record<string, string>>({})

  const load = useCallback(async () => {
    setError(null)
    try {
      const [ex, tp, ss, st] = await Promise.all([
        api<Exercise[]>('/api/workout/exercises'),
        api<WorkoutTemplate[]>('/api/workout/templates'),
        api<WorkoutSession[]>('/api/workout/sessions'),
        api<WorkoutStats>('/api/workout/stats'),
      ])
      setExercises(ex)
      setTemplates(tp)
      setSessions(ss)
      setStats(st)
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load workouts')
    }
  }, [])

  useEffect(() => { load() }, [load])
  useEffect(() => {
    if (!toast) return
    const id = setTimeout(() => setToast(null), 3500)
    return () => clearTimeout(id)
  }, [toast])

  async function addExercise(e: FormEvent) {
    e.preventDefault()
    if (!exerciseName.trim()) return
    try {
      await api('/api/workout/exercises', {
        method: 'POST',
        body: JSON.stringify({ name: exerciseName.trim(), muscleGroup: muscleGroup.trim() || null }),
      })
      setExerciseName('')
      setMuscleGroup('')
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not add exercise') }
  }

  async function deleteExercise(ex: Exercise) {
    if (!window.confirm(`Delete “${ex.name}” from your library? Past workouts keep their logged names.`)) return
    try {
      await api(`/api/workout/exercises/${ex.id}`, { method: 'DELETE' })
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not delete exercise') }
  }

  async function addTemplate(e: FormEvent) {
    e.preventDefault()
    if (!templateName.trim()) return
    const items = templateItems.split('\n').map(line => line.trim()).filter(Boolean).map((line, i) => {
      const [name, sets, reps] = line.split('|').map(x => x?.trim() ?? '')
      return {
        exerciseName: name,
        targetSets: Math.max(1, Number(sets) || 1),
        targetReps: Math.max(1, Number(reps) || 1),
        order: i,
      }
    })
    try {
      await api('/api/workout/templates', {
        method: 'POST',
        body: JSON.stringify({ name: templateName.trim(), items }),
      })
      setTemplateName('')
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not create template') }
  }

  async function deleteTemplate(t: WorkoutTemplate) {
    if (!window.confirm(`Delete template “${t.name}”?`)) return
    try {
      await api(`/api/workout/templates/${t.id}`, { method: 'DELETE' })
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not delete template') }
  }

  async function scheduleTemplate(t: WorkoutTemplate) {
    // Default to tomorrow evening instead of "right now" (which is already in the past by the time you look).
    const fallback = (() => { const d = new Date(); d.setDate(d.getDate() + 1); d.setHours(18, 0, 0, 0); return toLocal(d) })()
    const when = schedule[t.id] || fallback
    try {
      await api('/api/workout/sessions/from-template', {
        method: 'POST',
        body: JSON.stringify({ templateId: t.id, scheduledAt: new Date(when).toISOString(), durationMinutes: 60 }),
      })
      setToast(`"${t.name}" scheduled — it's on your calendar too`)
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not schedule workout') }
  }

  function editKey(sessionId: string, exIdx: number, setIdx: number) {
    return `${sessionId}:${exIdx}:${setIdx}`
  }

  function setEdit(sessionId: string, exIdx: number, setIdx: number, field: 'reps' | 'weight', value: string, fallbackReps: string) {
    const key = editKey(sessionId, exIdx, setIdx)
    setSetEdits(prev => ({
      ...prev,
      [key]: {
        reps: prev[key]?.reps ?? fallbackReps,
        weight: prev[key]?.weight ?? '',
        [field]: value,
      },
    }))
  }

  async function completeSession(s: WorkoutSession) {
    const exercises = s.exercises.map((ex, exIdx) => ({
      exerciseName: ex.exerciseName,
      order: ex.order,
      sets: ex.sets.map((set, setIdx) => {
        const edit = setEdits[editKey(s.id, exIdx, setIdx)]
        return {
          setNumber: set.setNumber,
          reps: Number(edit?.reps ?? set.reps) || 0,
          weightKg: edit?.weight ? Number(edit.weight) : set.weightKg,
        }
      }),
    }))
    try {
      await api(`/api/workout/sessions/${s.id}/complete`, { method: 'POST', body: JSON.stringify({ exercises }) })
      setToast(`"${s.title}" completed — nice work 💪`)
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not complete workout') }
  }

  async function skipSession(s: WorkoutSession) {
    try {
      await api(`/api/workout/sessions/${s.id}/skip`, { method: 'POST' })
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not skip workout') }
  }

  async function deleteSession(s: WorkoutSession) {
    if (!window.confirm(`Delete workout “${s.title}”?`)) return
    try {
      await api(`/api/workout/sessions/${s.id}`, { method: 'DELETE' })
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not delete workout') }
  }

  // Backend returns newest-first; planned should read soonest-first, history newest-first.
  const planned = sessions.filter(s => s.status === 'Planned')
    .sort((a, b) => new Date(a.scheduledAt).getTime() - new Date(b.scheduledAt).getTime())
  const history = sessions.filter(s => s.status !== 'Planned')

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Workout</h1>
          <div className="sub">
            {stats
              ? `${stats.plannedSessions} planned · ${stats.completedThisWeek} done this week · 🔥 ${stats.currentStreakWeeks}w streak · ${stats.minutesCompleted}m total`
              : 'Loading…'}
          </div>
        </div>
      </div>

      {error && <div className="error-banner">{error}</div>}

      <div style={{ display: 'grid', gap: 16 }}>
        <section className="card" style={{ padding: 16 }}>
          <h3 style={{ marginTop: 0 }}>Exercise library</h3>
          <form onSubmit={addExercise} style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <input className="input" style={{ flex: '1 1 200px' }} placeholder="Exercise (e.g. Bench Press)" value={exerciseName}
              onChange={e => setExerciseName(e.target.value)} aria-label="Exercise name" />
            <input className="input" style={{ maxWidth: 200 }} placeholder="Muscle group (optional)" value={muscleGroup}
              onChange={e => setMuscleGroup(e.target.value)} aria-label="Muscle group" />
            <button className="btn btn-primary" type="submit">Add</button>
          </form>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginTop: 12 }}>
            {exercises.map(ex => (
              <span key={ex.id} className="chip" style={{ background: 'var(--surface-2)' }}>
                {ex.name}{ex.muscleGroup ? ` · ${ex.muscleGroup}` : ''}
                <button className="icon-btn" style={{ padding: '0 2px' }} title="Delete exercise" aria-label={`Delete ${ex.name}`}
                  onClick={() => deleteExercise(ex)}>×</button>
              </span>
            ))}
            {exercises.length === 0 && <span className="muted">No exercises yet — templates below can still name any movement.</span>}
          </div>
        </section>

        <section className="card" style={{ padding: 16 }}>
          <h3 style={{ marginTop: 0 }}>Workout templates</h3>
          <form onSubmit={addTemplate} style={{ display: 'grid', gap: 8, marginBottom: 14 }}>
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              <input className="input" style={{ flex: '1 1 220px' }} placeholder="Template name (e.g. Push Day)" value={templateName}
                onChange={e => setTemplateName(e.target.value)} aria-label="Template name" />
              <button className="btn btn-primary" type="submit">Create template</button>
            </div>
            <textarea className="input" rows={3} value={templateItems} onChange={e => setTemplateItems(e.target.value)}
              aria-label="Template items" placeholder={'One per line: Exercise|sets|reps'} />
            <span className="muted" style={{ fontSize: 12 }}>One exercise per line as <code>Exercise|sets|reps</code> — e.g. <code>Bench Press|4|8</code></span>
          </form>
          {templates.length === 0 ? (
            <p className="muted" style={{ margin: 0 }}>No templates yet.</p>
          ) : (
            <div style={{ display: 'grid', gap: 10 }}>
              {templates.map(t => (
                <div key={t.id} style={{ border: '1px solid var(--border)', borderRadius: 10, padding: 12 }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
                    <strong>🏋 {t.name}</strong>
                    <div style={{ display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
                      <input className="input" style={{ maxWidth: 200 }} type="datetime-local" value={schedule[t.id] ?? ''}
                        onChange={e => setSchedule(prev => ({ ...prev, [t.id]: e.target.value }))} aria-label={`Schedule ${t.name}`} />
                      <button className="btn btn-primary btn-sm" onClick={() => scheduleTemplate(t)}>Schedule</button>
                      <button className="icon-btn" title="Delete template" aria-label="Delete template" onClick={() => deleteTemplate(t)}>🗑</button>
                    </div>
                  </div>
                  <div className="task-meta" style={{ marginTop: 6 }}>
                    {t.items.map((i, idx) => <span key={idx}>{i.exerciseName} {i.targetSets}×{i.targetReps}</span>)}
                  </div>
                </div>
              ))}
            </div>
          )}
        </section>

        <section className="card" style={{ padding: 16 }}>
          <h3 style={{ marginTop: 0 }}>Planned workouts ({planned.length})</h3>
          {planned.length === 0 ? (
            <p className="muted" style={{ margin: 0 }}>Nothing scheduled. Schedule a template above — it lands on your calendar automatically.</p>
          ) : (
            <div style={{ display: 'grid', gap: 12 }}>
              {planned.map(s => (
                <div key={s.id} style={{ border: '1px solid var(--border)', borderRadius: 10, padding: 12 }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
                    <strong>{s.title}</strong>
                    <span className="muted">{new Date(s.scheduledAt).toLocaleString(undefined, { weekday: 'short', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })} · {s.durationMinutes}m</span>
                  </div>
                  <div style={{ display: 'grid', gap: 6, marginTop: 10 }}>
                    {s.exercises.map((ex, exIdx) => (
                      <div key={exIdx}>
                        <div style={{ fontWeight: 600, fontSize: 13 }}>{ex.exerciseName}</div>
                        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', marginTop: 4 }}>
                          {ex.sets.map((set, setIdx) => {
                            const key = editKey(s.id, exIdx, setIdx)
                            const edit = setEdits[key]
                            return (
                              <span key={setIdx} className="chip" style={{ background: 'var(--surface-2)' }}>
                                #{set.setNumber}
                                <input className="input" style={{ width: 56, padding: '2px 6px' }} type="number" min={0}
                                  value={edit?.reps ?? set.reps} aria-label="Reps"
                                  onChange={e => setEdit(s.id, exIdx, setIdx, 'reps', e.target.value, String(set.reps))} />
                                ×
                                <input className="input" style={{ width: 64, padding: '2px 6px' }} type="number" min={0} step="0.5"
                                  value={edit?.weight ?? (set.weightKg ?? '')} placeholder="kg" aria-label="Weight kg"
                                  onChange={e => setEdit(s.id, exIdx, setIdx, 'weight', e.target.value, String(set.reps))} />
                              </span>
                            )
                          })}
                        </div>
                      </div>
                    ))}
                  </div>
                  <div style={{ display: 'flex', gap: 6, marginTop: 12 }}>
                    <button className="btn btn-primary btn-sm" onClick={() => completeSession(s)}>Complete workout</button>
                    <button className="btn btn-ghost btn-sm" onClick={() => skipSession(s)}>Skip</button>
                    <button className="icon-btn" title="Delete" aria-label="Delete workout" onClick={() => deleteSession(s)}>🗑</button>
                  </div>
                </div>
              ))}
            </div>
          )}
        </section>

        {history.length > 0 && (
          <section className="card" style={{ padding: 16 }}>
            <h3 style={{ marginTop: 0 }}>History</h3>
            <div className="task-list">
              {history.map(s => (
                <div key={s.id} className="task-row">
                  <div style={{ flex: 1, minWidth: 0 }}>
                    <div className="task-title">{s.title} <span className="chip" style={{ background: s.status === 'Completed' ? 'rgba(16,185,129,.18)' : 'var(--surface-2)' }}>{s.status}</span></div>
                    <div className="task-meta">
                      <span>{new Date(s.scheduledAt).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}</span>
                      {s.exercises.map((ex, i) => (
                        <span key={i}>{ex.exerciseName}: {ex.sets.map(x => `${x.reps}${x.weightKg ? `×${x.weightKg}kg` : ''}`).join(', ') || '—'}</span>
                      ))}
                    </div>
                  </div>
                  <button className="icon-btn" title="Delete" aria-label="Delete workout" onClick={() => deleteSession(s)}>🗑</button>
                </div>
              ))}
            </div>
          </section>
        )}
      </div>
      {toast && <div className="toast">{toast}</div>}
    </>
  )
}
