import type { PomodoroStats, StudyAnalytics, TaskAnalytics, WorkoutAnalytics } from '../api/types'
import { computeScore } from './score'

// Everything here is DERIVED from existing data (task/study/workout/focus stats)
// rather than persisted in a ledger: no new service, no drift, and the numbers are
// recomputable after a restore. If XP ever needs to survive deletions, add a ledger.

export interface LevelInfo {
  xp: number
  level: number
  title: string
  progress: number // 0..1 towards the next level
  xpIntoLevel: number
  xpForNext: number
}

const LEVEL_TITLES = ['Beginner', 'Apprentice', 'Practitioner', 'Specialist', 'Expert', 'Master', 'Grandmaster']
const XP_PER_LEVEL_STEP = 100

/** Cumulative XP needed to *reach* a level (level 1 = 0 XP). */
export const xpForLevel = (level: number) => (XP_PER_LEVEL_STEP * (level - 1) * level) / 2

export function computeLevel(
  tasks: TaskAnalytics | null,
  pomo: PomodoroStats | null,
  study: StudyAnalytics | null,
  workout: WorkoutAnalytics | null,
): LevelInfo {
  const studyMinutes = study?.daily.reduce((sum, d) => sum + d.minutes, 0) ?? 0
  const workoutMinutes = workout?.daily.reduce((sum, d) => sum + d.minutes, 0) ?? 0

  const xp = Math.round(
    (tasks ? tasks.completedInWindow * 10 + tasks.onTimeCompleted * 5 : 0)
    + (pomo ? pomo.totalFocusMinutes : 0)
    + studyMinutes * 1.5
    + workoutMinutes * 2,
  )

  const level = Math.max(1, Math.floor((1 + Math.sqrt(1 + (8 * xp) / XP_PER_LEVEL_STEP)) / 2))
  const floor = xpForLevel(level)
  const next = xpForLevel(level + 1)

  return {
    xp,
    level,
    title: LEVEL_TITLES[Math.min(level - 1, LEVEL_TITLES.length - 1)],
    progress: next > floor ? Math.max(0, Math.min(1, (xp - floor) / (next - floor))) : 0,
    xpIntoLevel: xp - floor,
    xpForNext: next - floor,
  }
}

export interface ScorePoint {
  date: string
  score: number
}

/**
 * Reconstructs a per-day score from the daily series. On-time rate is only
 * available for the whole window, so it is applied uniformly; the result is an
 * estimate meant for spotting trends, not an audited ledger.
 */
export function computeScoreHistory(tasks: TaskAnalytics | null, pomo: PomodoroStats | null): ScorePoint[] {
  if (!tasks) return []
  const overall = computeScore(tasks, pomo)
  const focusByDate = new Map((pomo?.last7Days ?? []).map(d => [d.date, d.focusMinutes]))
  const goal = pomo?.dailyGoal ?? 1

  return tasks.daily.map(day => {
    const completion = day.created > 0 ? Math.min(1, day.completed / day.created) : day.completed > 0 ? 1 : 0
    const consistency = day.completed > 0 ? 1 : 0
    const focus = Math.min(1, (focusByDate.get(day.date) ?? 0) / Math.max(1, goal))
    const score = Math.round(100 * (0.4 * completion + 0.3 * overall.onTimeRate + 0.2 * consistency + 0.1 * focus))
    return { date: day.date, score: Math.max(0, Math.min(100, score)) }
  })
}

export interface Badge {
  id: string
  icon: string
  label: string
  description: string
  earned: boolean
  progress: string
}

export function computeBadges(
  tasks: TaskAnalytics | null,
  pomo: PomodoroStats | null,
  study: StudyAnalytics | null,
  workout: WorkoutAnalytics | null,
  level: LevelInfo,
): Badge[] {
  const doneTotal = (tasks?.byPriority ?? []).reduce((sum, p) => sum + p.done, 0)
  const onTimeGraded = (tasks?.onTimeCompleted ?? 0) + (tasks?.lateCompleted ?? 0)
  const onTimeRate = onTimeGraded > 0 ? (tasks?.onTimeCompleted ?? 0) / onTimeGraded : 0
  const studyReviews = study?.daily.reduce((sum, d) => sum + d.sessions, 0) ?? 0
  const workoutDone = workout?.daily.reduce((sum, d) => sum + d.completedSessions, 0) ?? 0

  return [
    {
      id: 'first-steps', icon: '🌱', label: 'First steps',
      description: 'Complete tasks in the last 30 days',
      earned: (tasks?.completedInWindow ?? 0) >= 1,
      progress: `${tasks?.completedInWindow ?? 0}/1`,
    },
    {
      id: 'century', icon: '💯', label: 'Century',
      description: '100 tasks completed (all time)',
      earned: doneTotal >= 100,
      progress: `${doneTotal}/100`,
    },
    {
      id: 'on-time-ace', icon: '⏱️', label: 'On-time ace',
      description: 'Finish 90%+ of due tasks on time (10+ graded)',
      earned: onTimeGraded >= 10 && onTimeRate >= 0.9,
      progress: `${Math.round(onTimeRate * 100)}% · ${onTimeGraded} graded`,
    },
    {
      id: 'streak-7', icon: '🔥', label: 'Week streak',
      description: '7-day focus streak',
      earned: (pomo?.currentStreakDays ?? 0) >= 7,
      progress: `${pomo?.currentStreakDays ?? 0}/7 days`,
    },
    {
      id: 'focus-10h', icon: '◔', label: 'Deep work',
      description: '10 hours of focus time',
      earned: (pomo?.totalFocusMinutes ?? 0) >= 600,
      progress: `${pomo?.totalFocusMinutes ?? 0}/600 min`,
    },
    {
      id: 'student', icon: '🎓', label: 'Student',
      description: '50 study sessions logged',
      earned: studyReviews >= 50,
      progress: `${studyReviews}/50`,
    },
    {
      id: 'iron', icon: '🏋', label: 'Iron habit',
      description: '25 workouts completed',
      earned: workoutDone >= 25,
      progress: `${workoutDone}/25`,
    },
    {
      id: 'level-5', icon: '⭐', label: 'Level 5',
      description: 'Reach level 5',
      earned: level.level >= 5,
      progress: `Lv ${level.level}/5`,
    },
  ]
}
