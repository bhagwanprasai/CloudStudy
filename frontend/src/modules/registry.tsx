import type { ReactNode } from 'react'
import HomePage from '../pages/HomePage'
import TasksPage from '../pages/TasksPage'
import CalendarPage from '../pages/CalendarPage'
import NotesPage from '../pages/NotesPage'
import PomodoroPage from '../pages/PomodoroPage'
import InsightsPage from '../pages/InsightsPage'
import StudyPage from '../pages/StudyPage'
import WorkoutPage from '../pages/WorkoutPage'

export interface ModuleDef {
  id: string
  label: string
  icon: string
  path: string
  /** Gateway cluster id; when set, the nav entry hides if that service is not Healthy. */
  service?: string
  /** Nav section label (Plan/Focus/Capture/Progress); undefined renders at the top. */
  group?: string
  element: ReactNode
}

// Adding a module = add a page + one entry here. Core modules have no `service`
// gate; optional (profile-based) modules name their gateway cluster so the layout
// can hide them when the deployment doesn't run them (see Layout's /health check).
export const MODULES: ModuleDef[] = [
  { id: 'home', label: 'Home', icon: '⌂', path: '/', element: <HomePage /> },
  { id: 'tasks', label: 'Tasks', icon: '✓', path: '/tasks', service: 'tasks', group: 'Plan', element: <TasksPage /> },
  { id: 'calendar', label: 'Calendar', icon: '▦', path: '/calendar', service: 'calendar', group: 'Plan', element: <CalendarPage /> },
  { id: 'notes', label: 'Notes', icon: '✎', path: '/notes', service: 'notes', group: 'Capture', element: <NotesPage /> },
  { id: 'pomodoro', label: 'Pomodoro', icon: '◔', path: '/pomodoro', service: 'pomodoro', group: 'Focus', element: <PomodoroPage /> },
  { id: 'insights', label: 'Insights', icon: '📊', path: '/insights', service: 'tasks', group: 'Progress', element: <InsightsPage /> },
  { id: 'study', label: 'Study', icon: '🎓', path: '/study', service: 'study', group: 'Focus', element: <StudyPage /> },
  { id: 'workout', label: 'Workout', icon: '🏋', path: '/workout', service: 'workout', group: 'Focus', element: <WorkoutPage /> },
]
