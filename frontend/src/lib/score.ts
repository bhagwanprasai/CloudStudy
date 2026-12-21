import type { PomodoroStats, TaskAnalytics } from '../api/types'

export interface ScoreBreakdown {
  score: number
  grade: string
  title: string
  completionRate: number
  onTimeRate: number
  consistencyRate: number
  focusRate: number
}

const clamp01 = (value: number) => Math.max(0, Math.min(1, value))

export function computeScore(tasks: TaskAnalytics | null, pomo: PomodoroStats | null): ScoreBreakdown {
  const completionRate = tasks
    ? tasks.createdInWindow > 0
      ? clamp01(tasks.completedInWindow / tasks.createdInWindow)
      : tasks.completedInWindow > 0
        ? 1
        : 0
    : 0

  const onTimeRate = tasks
    ? tasks.onTimeCompleted + tasks.lateCompleted > 0
      ? clamp01(tasks.onTimeCompleted / (tasks.onTimeCompleted + tasks.lateCompleted))
      : 0.5
    : 0

  const consistencyRate = tasks
    ? clamp01(tasks.daily.filter(d => d.completed > 0).length / Math.max(1, tasks.daily.length))
    : 0

  const focusRate = pomo ? clamp01(pomo.todayGoalProgress) : 0

  const score = Math.max(
    0,
    Math.min(
      100,
      Math.round(100 * (0.4 * completionRate + 0.3 * onTimeRate + 0.2 * consistencyRate + 0.1 * focusRate)),
    ),
  )

  let grade: string
  let title: string
  if (score >= 90) {
    grade = 'S'
    title = 'Unstoppable'
  } else if (score >= 80) {
    grade = 'A'
    title = 'Locked in'
  } else if (score >= 70) {
    grade = 'B'
    title = 'Steady'
  } else if (score >= 55) {
    grade = 'C'
    title = 'Warming up'
  } else if (score >= 40) {
    grade = 'D'
    title = 'Getting started'
  } else {
    grade = 'F'
    title = 'Fresh start'
  }

  return { score, grade, title, completionRate, onTimeRate, consistencyRate, focusRate }
}
