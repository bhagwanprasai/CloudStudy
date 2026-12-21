import { useEffect, useState } from 'react'
import { api } from '../api/client'
import type {
  PomodoroStats, StudyAnalytics, TaskAnalytics, WorkoutAnalytics,
} from '../api/types'
import { computeScore } from '../lib/score'
import Bars from '../components/charts/Bars'
import Donut from '../components/charts/Donut'
import Ring from '../components/charts/Ring'

const safe = <T,>(p: Promise<T>): Promise<T | null> => p.catch(() => null)

const PRIORITY_COLORS: Record<string, string> = {
  Urgent: 'var(--danger)',
  High: '#f97316',
  Medium: 'var(--accent)',
  Low: 'var(--ok)',
}
const FALLBACK_COLORS = ['var(--accent)', 'var(--ok)', 'var(--warn)', 'var(--danger)', '#0284c7', '#8b5cf6']

const shortDate = (date: string) =>
  new Date(`${date}T12:00:00`).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })

const pct = (rate: number) => `${Math.round(Math.max(0, Math.min(1, rate)) * 100)}%`

export default function InsightsPage() {
  const [loading, setLoading] = useState(true)
  const [tasks, setTasks] = useState<TaskAnalytics | null>(null)
  const [pomo, setPomo] = useState<PomodoroStats | null>(null)
  const [study, setStudy] = useState<StudyAnalytics | null>(null)
  const [workout, setWorkout] = useState<WorkoutAnalytics | null>(null)

  useEffect(() => {
    let cancelled = false
    async function load() {
      const tz = encodeURIComponent(Intl.DateTimeFormat().resolvedOptions().timeZone)
      const [taskAnalytics, pomoStats, studyAnalytics, workoutAnalytics] = await Promise.all([
        safe(api<TaskAnalytics>(`/api/tasks/analytics?days=30&tz=${tz}`)),
        safe(api<PomodoroStats>(`/api/pomodoro/stats?tz=${tz}&days=30`)),
        safe(api<StudyAnalytics>(`/api/study/analytics?days=30&tz=${tz}`)),
        safe(api<WorkoutAnalytics>(`/api/workout/analytics?days=30&tz=${tz}`)),
      ])
      if (cancelled) return
      setTasks(taskAnalytics)
      setPomo(pomoStats)
      setStudy(studyAnalytics)
      setWorkout(workoutAnalytics)
      setLoading(false)
    }
    load()
    return () => { cancelled = true }
  }, [])

  const score = computeScore(tasks, pomo)
  const breakdown = [
    { label: 'Completion', rate: score.completionRate },
    { label: 'On-time', rate: score.onTimeRate },
    { label: 'Consistency', rate: score.consistencyRate },
    { label: 'Focus', rate: score.focusRate },
  ]

  const donutSegments = (tasks?.byPriority ?? [])
    .filter(p => p.done > 0)
    .map((p, i) => ({
      label: `${p.priority} done`,
      value: p.done,
      color: PRIORITY_COLORS[p.priority] ?? FALLBACK_COLORS[i % FALLBACK_COLORS.length],
    }))
  const maxTagCompleted = Math.max(1, ...(tasks?.byTag.map(t => t.completed) ?? [1]))
  const studyMinutes = study?.daily.reduce((sum, d) => sum + d.minutes, 0) ?? 0
  const studySessions = study?.daily.reduce((sum, d) => sum + d.sessions, 0) ?? 0
  const workoutMinutes = workout?.daily.reduce((sum, d) => sum + d.minutes, 0) ?? 0
  const workoutSessions = workout?.daily.reduce((sum, d) => sum + d.completedSessions, 0) ?? 0

  return (
    <>
      <div className="page-head">
        <div>
          <h1>📊 Insights</h1>
          <div className="sub">Your last 30 days at a glance</div>
        </div>
      </div>

      {loading ? (
        <div className="empty">Loading…</div>
      ) : (
        <div style={{ display: 'grid', gap: 16 }}>
          {/* ── Score ── */}
          <section className="card" style={{ padding: 16 }}>
            <div className="section-head">
              <h3>📊 Score</h3>
              <span className="muted" style={{ fontSize: 13 }}>Last 30 days</span>
            </div>
            <div style={{ display: 'flex', gap: 18, alignItems: 'center', flexWrap: 'wrap' }}>
              <Ring value={score.score / 100} size={132} thickness={12}>
                <span style={{ fontSize: 40, fontWeight: 800, lineHeight: 1 }}>{score.grade}</span>
                <span className="muted" style={{ fontSize: 13, marginTop: 4 }}>{score.score}/100</span>
              </Ring>
              <div style={{ flex: 1, minWidth: 240 }}>
                <div className="big-stat">{score.score}<span style={{ fontSize: 16, color: 'var(--text-dim)' }}>/100 · {score.title}</span></div>
                <div style={{ marginTop: 8 }}>
                  {breakdown.map(row => (
                    <div key={row.label} style={{ marginBottom: 4 }}>
                      <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 13 }}>
                        <span>{row.label}</span>
                        <span className="muted">{pct(row.rate)}</span>
                      </div>
                      <div
                        className="goal-bar"
                        style={{ margin: '4px 0 8px' }}
                        aria-label={`${row.label} ${pct(row.rate)}`}
                      >
                        <div style={{ width: pct(row.rate) }} />
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            </div>
          </section>

          {/* ── Tasks ── */}
          <section className="card" style={{ padding: 16 }}>
            <div className="section-head">
              <h3>✓ Tasks</h3>
              {tasks && (
                <span className="muted" style={{ fontSize: 13 }}>
                  {tasks.completedInWindow} completed · {tasks.createdInWindow} created
                </span>
              )}
            </div>
            {tasks ? (
              <>
                <Bars
                  data={tasks.daily.map(d => d.completed)}
                  labels={tasks.daily.map(d => shortDate(d.date))}
                  height={110}
                />
                <div className="task-meta" style={{ marginTop: 10 }}>
                  <span>{tasks.completedInWindow} completed in window</span>
                  <span>{tasks.createdInWindow} created in window</span>
                  <span>{tasks.onTimeCompleted} on-time</span>
                  <span>{tasks.lateCompleted} late</span>
                </div>

                <div style={{ display: 'flex', gap: 20, flexWrap: 'wrap', marginTop: 14 }}>
                  <div style={{ minWidth: 220 }}>
                    <div className="group-label">Completed by priority</div>
                    {donutSegments.length > 0 ? (
                      <div style={{ display: 'flex', gap: 14, alignItems: 'center', flexWrap: 'wrap' }}>
                        <Donut segments={donutSegments} size={132} thickness={24} />
                        <div style={{ display: 'grid', gap: 5, fontSize: 13 }}>
                          {donutSegments.map(segment => (
                            <span key={segment.label} style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
                              <span style={{ width: 10, height: 10, borderRadius: 3, background: segment.color, flex: 'none' }} />
                              {segment.label} · {segment.value}
                            </span>
                          ))}
                        </div>
                      </div>
                    ) : (
                      <div className="muted" style={{ fontSize: 13 }}>No completed tasks in this window.</div>
                    )}
                  </div>

                  <div style={{ flex: 1, minWidth: 220 }}>
                    <div className="group-label">Completed by tag</div>
                    {tasks.byTag.length > 0 ? (
                      <div style={{ display: 'grid', gap: 8 }}>
                        {tasks.byTag.slice(0, 10).map(tag => (
                          <div key={tag.tag}>
                            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 13 }}>
                              <span>{tag.tag}</span>
                              <span className="muted">{tag.completed}</span>
                            </div>
                            <div className="goal-bar" style={{ margin: '4px 0 0', height: 8 }}>
                              <div style={{ width: `${(tag.completed / maxTagCompleted) * 100}%` }} />
                            </div>
                          </div>
                        ))}
                      </div>
                    ) : (
                      <div className="muted" style={{ fontSize: 13 }}>No tag completions in this window.</div>
                    )}
                  </div>
                </div>
              </>
            ) : (
              <div className="muted" style={{ fontSize: 13 }}>Task analytics unavailable right now.</div>
            )}
          </section>

          {/* ── Focus ── */}
          <section className="card" style={{ padding: 16 }}>
            <div className="section-head">
              <h3>◔ Focus</h3>
              {pomo && (
                <span className="muted" style={{ fontSize: 13 }}>
                  {pomo.todayFocusMinutes}m today · {pomo.weekFocusMinutes}m this week
                </span>
              )}
            </div>
            {pomo ? (
              <Bars
                data={pomo.last7Days.map(d => d.focusMinutes)}
                labels={pomo.last7Days.map(d => shortDate(d.date))}
                height={110}
              />
            ) : (
              <div className="muted" style={{ fontSize: 13 }}>Focus analytics unavailable right now.</div>
            )}
          </section>

          {/* ── Study (optional module) ── */}
          {study && (
            <section className="card" style={{ padding: 16 }}>
              <div className="section-head">
                <h3>🎓 Study</h3>
                <span className="muted" style={{ fontSize: 13 }}>
                  {studyMinutes}m · {studySessions} session{studySessions === 1 ? '' : 's'} in last 30 days
                </span>
              </div>
              <Bars
                data={study.daily.map(d => d.minutes)}
                labels={study.daily.map(d => shortDate(d.date))}
                height={110}
              />
            </section>
          )}

          {/* ── Workout (optional module) ── */}
          {workout && (
            <section className="card" style={{ padding: 16 }}>
              <div className="section-head">
                <h3>🏋 Workout</h3>
                <span className="muted" style={{ fontSize: 13 }}>
                  {workoutSessions} completed · {workoutMinutes}m in last 30 days
                </span>
              </div>
              <Bars
                data={workout.daily.map(d => d.completedSessions)}
                labels={workout.daily.map(d => shortDate(d.date))}
                height={110}
              />
            </section>
          )}
        </div>
      )}
    </>
  )
}
