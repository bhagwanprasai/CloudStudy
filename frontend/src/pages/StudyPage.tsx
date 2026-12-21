import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { api, ApiError } from '../api/client'
import type { ReviewCard, StudySession, StudyStats, Subject } from '../api/types'

const toLocal = (d: Date) => {
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

export default function StudyPage() {
  const [subjects, setSubjects] = useState<Subject[]>([])
  const [cards, setCards] = useState<ReviewCard[]>([])
  const [sessions, setSessions] = useState<StudySession[]>([])
  const [stats, setStats] = useState<StudyStats | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)

  const [subjectName, setSubjectName] = useState('')
  const [cardTitle, setCardTitle] = useState('')
  const [cardSubject, setCardSubject] = useState('')
  const [cardDue, setCardDue] = useState(() => {
    const d = new Date()
    d.setDate(d.getDate() + 1)
    d.setHours(9, 0, 0, 0)
    return toLocal(d)
  })
  const [sessionTopic, setSessionTopic] = useState('')
  const [sessionSubject, setSessionSubject] = useState('')
  const [sessionMinutes, setSessionMinutes] = useState(25)

  const load = useCallback(async () => {
    setError(null)
    try {
      const [subs, cd, ss, st] = await Promise.all([
        api<Subject[]>('/api/study/subjects'),
        api<ReviewCard[]>('/api/study/cards'),
        api<StudySession[]>('/api/study/sessions'),
        api<StudyStats>(`/api/study/stats?tz=${encodeURIComponent(Intl.DateTimeFormat().resolvedOptions().timeZone)}`),
      ])
      setSubjects(subs.filter(s => !s.isArchived))
      setCards(cd)
      setSessions(ss)
      setStats(st)
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load study data')
    }
  }, [])

  useEffect(() => { load() }, [load])
  useEffect(() => {
    if (!toast) return
    const id = setTimeout(() => setToast(null), 3500)
    return () => clearTimeout(id)
  }, [toast])

  const subjectNameOf = (id: string | null) => subjects.find(s => s.id === id)?.name ?? 'General'

  async function addSubject(e: FormEvent) {
    e.preventDefault()
    if (!subjectName.trim()) return
    try {
      await api('/api/study/subjects', { method: 'POST', body: JSON.stringify({ name: subjectName.trim() }) })
      setSubjectName('')
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not add subject') }
  }

  async function deleteSubject(s: Subject) {
    if (!window.confirm(`Delete subject “${s.name}”? Its cards stay, unfiled.`)) return
    try {
      await api(`/api/study/subjects/${s.id}`, { method: 'DELETE' })
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not delete subject') }
  }

  async function addCard(e: FormEvent) {
    e.preventDefault()
    if (!cardTitle.trim()) return
    try {
      await api('/api/study/cards', {
        method: 'POST',
        body: JSON.stringify({
          title: cardTitle.trim(),
          subjectId: cardSubject || null,
          dueAt: cardDue ? new Date(cardDue).toISOString() : null,
        }),
      })
      setCardTitle('')
      setToast('Card added — a review task and calendar block were created')
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not add card') }
  }

  async function grade(card: ReviewCard, g: 'Again' | 'Good' | 'Easy') {
    try {
      const updated = await api<ReviewCard>(`/api/study/cards/${card.id}/grade`, {
        method: 'POST',
        body: JSON.stringify({ grade: g }),
      })
      setToast(`"${updated.title}" next review ${new Date(updated.nextDueAt).toLocaleDateString()} (interval ${Math.round(updated.intervalDays)}d)`)
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not grade card') }
  }

  async function deleteCard(card: ReviewCard) {
    if (!window.confirm(`Delete review card “${card.title}”?`)) return
    try {
      await api(`/api/study/cards/${card.id}`, { method: 'DELETE' })
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not delete card') }
  }

  async function logSession(e: FormEvent) {
    e.preventDefault()
    if (!sessionTopic.trim()) return
    try {
      await api('/api/study/sessions', {
        method: 'POST',
        body: JSON.stringify({
          topic: sessionTopic.trim(),
          subjectId: sessionSubject || null,
          minutes: sessionMinutes,
        }),
      })
      setSessionTopic('')
      await load()
    } catch (err) { setError(err instanceof ApiError ? err.message : 'Could not log session') }
  }

  async function deleteSession(s: StudySession) {
    try {
      await api(`/api/study/sessions/${s.id}`, { method: 'DELETE' })
      await load()
    } catch { /* best effort */ }
  }

  const dueCards = cards.filter(c => c.isDue)
  const upcoming = cards.filter(c => !c.isDue)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Study</h1>
          <div className="sub">
            {stats
              ? `${stats.dueNow} reviews due · ${stats.totalCards} cards · ${stats.minutesLast7Days}m focused this week · ${stats.reviewsDone} reviews done`
              : 'Loading…'}
          </div>
        </div>
      </div>

      {error && <div className="error-banner">{error}</div>}

      <div style={{ display: 'grid', gap: 16 }}>
        <section className="card" style={{ padding: 16 }}>
          <h3 style={{ marginTop: 0 }}>Subjects</h3>
          <form onSubmit={addSubject} style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <input className="input" style={{ maxWidth: 260 }} placeholder="New subject (e.g. Biology)" value={subjectName}
              onChange={e => setSubjectName(e.target.value)} aria-label="Subject name" />
            <button className="btn btn-primary" type="submit">Add subject</button>
          </form>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginTop: 12 }}>
            {subjects.map(s => (
              <span key={s.id} className="chip" style={{ background: 'var(--surface-2)' }}>
                {s.name}
                <button className="icon-btn" style={{ padding: '0 2px' }} title="Delete subject" aria-label={`Delete ${s.name}`}
                  onClick={() => deleteSubject(s)}>×</button>
              </span>
            ))}
            {subjects.length === 0 && <span className="muted">No subjects yet.</span>}
          </div>
        </section>

        <section className="card" style={{ padding: 16 }}>
          <h3 style={{ marginTop: 0 }}>Review cards (spaced repetition)</h3>
          <form onSubmit={addCard} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 12 }}>
            <input className="input" style={{ flex: '1 1 220px' }} placeholder="Concept to review (e.g. Photosynthesis equation)" value={cardTitle}
              onChange={e => setCardTitle(e.target.value)} aria-label="Card title" />
            <select className="input" style={{ maxWidth: 180 }} value={cardSubject} onChange={e => setCardSubject(e.target.value)} aria-label="Subject">
              <option value="">General</option>
              {subjects.map(s => <option key={s.id} value={s.id}>{s.name}</option>)}
            </select>
            <input className="input" style={{ maxWidth: 200 }} type="datetime-local" value={cardDue}
              onChange={e => setCardDue(e.target.value)} aria-label="First review" />
            <button className="btn btn-primary" type="submit">Add card</button>
          </form>

          <h4 style={{ marginBottom: 6 }}>Due now ({dueCards.length})</h4>
          {dueCards.length === 0 ? (
            <p className="muted" style={{ marginTop: 0 }}>Nothing due — nice. Reviews also appear as tasks and calendar blocks.</p>
          ) : (
            <div className="task-list">
              {dueCards.map(card => (
                <div key={card.id} className="task-row">
                  <div style={{ flex: 1, minWidth: 0 }}>
                    <div className="task-title">{card.title}</div>
                    <div className="task-meta">
                      <span>📚 {subjectNameOf(card.subjectId)}</span>
                      <span>interval {Math.round(card.intervalDays)}d · ease {card.easeFactor.toFixed(1)}</span>
                      <span className="overdue">due {new Date(card.nextDueAt).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })}</span>
                    </div>
                    {card.details && <p className="muted" style={{ marginBottom: 0, fontSize: 13 }}>{card.details}</p>}
                  </div>
                  <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                    <button className="btn btn-danger btn-sm" onClick={() => grade(card, 'Again')}>Again</button>
                    <button className="btn btn-ghost btn-sm" onClick={() => grade(card, 'Good')}>Good</button>
                    <button className="btn btn-primary btn-sm" onClick={() => grade(card, 'Easy')}>Easy</button>
                    <button className="icon-btn" title="Delete card" aria-label="Delete card" onClick={() => deleteCard(card)}>🗑</button>
                  </div>
                </div>
              ))}
            </div>
          )}

          {upcoming.length > 0 && (
            <>
              <h4 style={{ marginBottom: 6, marginTop: 16 }}>Upcoming ({upcoming.length})</h4>
              <div className="task-list">
                {upcoming.map(card => (
                  <div key={card.id} className="task-row">
                    <div style={{ flex: 1, minWidth: 0 }}>
                      <div className="task-title">{card.title}</div>
                      <div className="task-meta">
                        <span>📚 {subjectNameOf(card.subjectId)}</span>
                        <span>next {new Date(card.nextDueAt).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })} · {Math.round(card.intervalDays)}d interval · {card.reviewsDone} done</span>
                      </div>
                    </div>
                    <button className="icon-btn" title="Delete card" aria-label="Delete card" onClick={() => deleteCard(card)}>🗑</button>
                  </div>
                ))}
              </div>
            </>
          )}
        </section>

        <section className="card" style={{ padding: 16 }}>
          <h3 style={{ marginTop: 0 }}>Session log</h3>
          <form onSubmit={logSession} style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 12 }}>
            <input className="input" style={{ flex: '1 1 220px' }} placeholder="What did you study?" value={sessionTopic}
              onChange={e => setSessionTopic(e.target.value)} aria-label="Topic" />
            <select className="input" style={{ maxWidth: 180 }} value={sessionSubject} onChange={e => setSessionSubject(e.target.value)} aria-label="Subject">
              <option value="">General</option>
              {subjects.map(s => <option key={s.id} value={s.id}>{s.name}</option>)}
            </select>
            <input className="input" style={{ maxWidth: 110 }} type="number" min={1} max={1440} value={sessionMinutes}
              onChange={e => setSessionMinutes(Number(e.target.value))} aria-label="Minutes" />
            <button className="btn btn-primary" type="submit">Log session</button>
          </form>
          {sessions.length === 0 ? (
            <p className="muted" style={{ margin: 0 }}>No sessions logged yet.</p>
          ) : (
            <div className="task-list">
              {sessions.map(s => (
                <div key={s.id} className="task-row">
                  <div style={{ flex: 1, minWidth: 0 }}>
                    <div className="task-title">{s.topic}</div>
                    <div className="task-meta">
                      <span>📚 {subjectNameOf(s.subjectId)}</span>
                      <span>{s.minutes}m</span>
                      <span>{new Date(s.startedAt).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}</span>
                    </div>
                  </div>
                  <button className="icon-btn" title="Delete session" aria-label="Delete session" onClick={() => deleteSession(s)}>🗑</button>
                </div>
              ))}
            </div>
          )}
        </section>
      </div>
      {toast && <div className="toast">{toast}</div>}
    </>
  )
}
