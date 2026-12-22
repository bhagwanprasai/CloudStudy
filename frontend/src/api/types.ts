// DTOs mirroring the backend contracts (see services/*/Controllers).

export interface UserDto {
  id: string
  email: string
  displayName: string | null
  createdAt: string
}

export interface AuthResponse {
  token: string
  expiresAt: string
  refreshToken: string
  refreshTokenExpiresAt: string
  user: UserDto
}

export type TaskStatus = 'Todo' | 'InProgress' | 'Done' | 'Cancelled'
export type TaskPriority = 'Low' | 'Medium' | 'High' | 'Urgent'

export interface SubTask {
  id: string
  title: string
  isCompleted: boolean
  order: number
}

export interface Task {
  id: string
  title: string
  description: string | null
  status: TaskStatus
  priority: TaskPriority
  startDate: string | null
  dueDate: string | null
  isAllDay: boolean
  estimatedMinutes: number | null
  reminderAt: string | null
  recurrence: string
  recurrenceInterval: number
  recurrenceEndDate: string | null
  recurrenceSeriesId: string | null
  routineTemplateId: string | null
  routineDate: string | null
  tags: string[]
  subTasks: SubTask[]
  isOverdue: boolean
  isArchived: boolean
  completedAt: string | null
  createdAt: string
  updatedAt: string
}

export interface PagedResult<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export interface TaskStats {
  total: number
  todo: number
  inProgress: number
  done: number
  cancelled: number
  overdue: number
  dueToday: number
  completedThisWeek: number
}

export type EventSource = 'Manual' | 'Task' | 'Study' | 'Workout' | 'External'
export type EventColor = 'Default' | 'Red' | 'Orange' | 'Yellow' | 'Green' | 'Blue' | 'Purple'

export interface Occurrence {
  eventId: string
  title: string
  location: string | null
  start: string
  end: string
  isAllDay: boolean
  color: EventColor
  isRecurring: boolean
  source: EventSource
  sourceKind: string
  sourceId: string | null
  taskId: string | null
  taskStatus: string | null
  taskPriority: string | null
  externalId: string | null
  externalProvider: string | null
}

export interface CalendarEventInput {
  title: string
  start: string
  end: string
  description?: string | null
  location?: string | null
  isAllDay?: boolean
  color?: EventColor
  recurrence?: 'None' | 'Daily' | 'Weekly' | 'Monthly' | 'Yearly'
  recurrenceInterval?: number
}

export interface EventDto {
  id: string
  title: string
  description: string | null
  location: string | null
  start: string
  end: string
  isAllDay: boolean
  color: EventColor
  reminderMinutesBefore: number | null
  recurrence: string
  recurrenceInterval: number
  recurrenceEndDate: string | null
  source: EventSource
  sourceKind: string
  sourceId: string | null
  taskId: string | null
  taskStatus: string | null
  taskPriority: string | null
  externalId: string | null
  externalProvider: string | null
  createdAt: string
  updatedAt: string
}

export interface TimeSlot {
  start: string
  end: string
  minutes: number
}

export interface Conflict {
  first: Occurrence
  second: Occurrence
  overlapStart: string
  overlapEnd: string
}

export type NoteColor = 'Default' | 'Red' | 'Orange' | 'Yellow' | 'Green' | 'Blue' | 'Purple' | 'Gray'

export interface Note {
  id: string
  title: string
  content: string
  color: NoteColor
  tags: string[]
  taskId: string | null
  isPinned: boolean
  isArchived: boolean
  deletedAt: string | null
  createdAt: string
  updatedAt: string
}

export type SessionType = 'Focus' | 'ShortBreak' | 'LongBreak'
export type SessionStatus = 'Running' | 'Paused' | 'Completed' | 'Cancelled'

export interface PomodoroSession {
  id: string
  type: SessionType
  status: SessionStatus
  plannedSeconds: number
  elapsedSeconds: number
  remainingSeconds: number
  startedAt: string
  endsAt: string | null
  endedAt: string | null
  taskId: string | null
  taskTitle: string | null
  note: string | null
}

export interface NextSession {
  type: SessionType
  minutes: number
  focusSessionsUntilLongBreak: number
}

export interface PomodoroSettings {
  focusMinutes: number
  shortBreakMinutes: number
  longBreakMinutes: number
  longBreakEvery: number
  autoStartBreaks: boolean
  autoStartFocus: boolean
  dailyGoal: number
}

export interface DailyFocus {
  date: string
  focusSessions: number
  focusMinutes: number
}

export interface TaskFocus {
  taskId: string
  taskTitle: string | null
  focusSessions: number
  focusMinutes: number
}

export interface PomodoroStats {
  todayFocusSessions: number
  todayFocusMinutes: number
  dailyGoal: number
  todayGoalProgress: number
  weekFocusMinutes: number
  currentStreakDays: number
  totalFocusSessions: number
  totalFocusMinutes: number
  last7Days: DailyFocus[]
  topTasks: TaskFocus[]
}

// ---------- Routines (TaskService) ----------

export interface Routine {
  id: string
  title: string
  description: string | null
  weekdays: number // bitmask: bit0=Mon .. bit6=Sun
  timeOfDayMinutes: number | null
  estimatedMinutes: number
  priority: TaskPriority
  reminderMinutesBefore: number | null
  tags: string[]
  checklist: string[]
  isActive: boolean
  startDate: string
  endDate: string | null
  timeZoneId: string
  currentStreakDays: number
  completedLast7: number
  scheduledLast7: number
  completionPercent30: number
  todaysTaskId: string | null
  createdAt: string
  updatedAt: string
}

// ---------- Study (StudyService) ----------

export interface Subject {
  id: string
  name: string
  color: string | null
  description: string | null
  isArchived: boolean
  createdAt: string
  updatedAt: string
}

export interface ReviewCard {
  id: string
  subjectId: string | null
  title: string
  details: string | null
  nextDueAt: string
  intervalDays: number
  easeFactor: number
  repetitions: number
  lapses: number
  reviewsDone: number
  taskId: string | null
  isDue: boolean
  createdAt: string
  updatedAt: string
}

export interface StudySession {
  id: string
  subjectId: string | null
  topic: string
  startedAt: string
  minutes: number
  pomodoroSessionId: string | null
  note: string | null
  createdAt: string
}

export interface StudyStats {
  subjects: number
  totalCards: number
  dueNow: number
  dueToday: number
  reviewsDone: number
  sessionsLogged: number
  minutesLogged: number
  minutesLast7Days: number
}

// ---------- Workout (WorkoutService) ----------

export interface Exercise {
  id: string
  name: string
  muscleGroup: string | null
  notes: string | null
  createdAt: string
  updatedAt: string
}

export interface TemplateItem {
  exerciseName: string
  targetSets: number
  targetReps: number
  order: number
}

export interface WorkoutTemplate {
  id: string
  name: string
  description: string | null
  items: TemplateItem[]
  createdAt: string
  updatedAt: string
}

export interface SetLog {
  setNumber: number
  reps: number
  weightKg: number | null
}

export interface SessionExercise {
  exerciseName: string
  order: number
  sets: SetLog[]
}

export type WorkoutStatus = 'Planned' | 'Completed' | 'Skipped'

export interface WorkoutSession {
  id: string
  templateId: string | null
  title: string
  scheduledAt: string
  durationMinutes: number
  status: WorkoutStatus
  notes: string | null
  exercises: SessionExercise[]
  createdAt: string
  updatedAt: string
}

export interface WorkoutStats {
  totalSessions: number
  completedSessions: number
  plannedSessions: number
  completedThisWeek: number
  minutesCompleted: number
  currentStreakWeeks: number
  exerciseLibrary: number
}

// ---------- Analytics (Phase 1) ----------

export interface TaskDayCount {
  date: string
  created: number
  completed: number
}

export interface PriorityCount {
  priority: string
  todo: number
  done: number
}

export interface TagCount {
  tag: string
  completed: number
}

export interface TaskAnalytics {
  days: number
  daily: TaskDayCount[]
  completedInWindow: number
  createdInWindow: number
  onTimeCompleted: number
  lateCompleted: number
  byPriority: PriorityCount[]
  byTag: TagCount[]
}

export interface StudyDayMinutes {
  date: string
  minutes: number
  sessions: number
}

export interface StudyAnalytics {
  days: number
  daily: StudyDayMinutes[]
}

export interface WorkoutDayMinutes {
  date: string
  completedSessions: number
  minutes: number
}

export interface WorkoutAnalytics {
  days: number
  daily: WorkoutDayMinutes[]
}

// ---------- External calendar connections ----------

export interface CalendarConnection {
  provider: string
  configured: boolean
  connected: boolean
  accountEmail: string | null
  calendarName: string | null
  serverUrl: string | null
  lastSyncedAt: string | null
  lastSyncError: string | null
}
