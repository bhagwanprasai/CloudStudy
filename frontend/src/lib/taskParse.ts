import type { TaskPriority } from '../api/types'

export interface ParsedQuickTask {
  title: string
  date?: string /* yyyy-mm-dd */
  time?: string /* HH:MM */
  priority?: TaskPriority
  tags: string[]
}

const WEEKDAY_LABELS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']

const WEEKDAYS: Record<string, number> = {
  sun: 0, sunday: 0,
  mon: 1, monday: 1,
  tue: 2, tues: 2, tuesday: 2,
  wed: 3, wednesday: 3,
  thu: 4, thur: 4, thurs: 4, thursday: 4,
  fri: 5, friday: 5,
  sat: 6, saturday: 6,
}

const PRIORITY_BY_WORD: Record<string, TaskPriority> = {
  low: 'Low',
  medium: 'Medium',
  high: 'High',
  urgent: 'Urgent',
}

const pad2 = (n: number) => String(n).padStart(2, '0')

const formatDate = (d: Date) =>
  `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`

const addDays = (from: Date, days: number) =>
  new Date(from.getFullYear(), from.getMonth(), from.getDate() + days)

const validDate = (year: number, month: number, day: number): Date | null => {
  const d = new Date(year, month - 1, day)
  return d.getFullYear() === year && d.getMonth() === month - 1 && d.getDate() === day ? d : null
}

export function parseQuickTitle(input: string, now = new Date()): ParsedQuickTask {
  let rest = input
  const tags: string[] = []

  // #tag anywhere (word chars), removed from the title.
  rest = rest.replace(/#([\w]+)/g, (_match: string, tag: string) => {
    if (!tags.some(t => t.toLowerCase() === tag.toLowerCase())) tags.push(tag)
    return ' '
  })

  let priority: TaskPriority | undefined
  rest = rest.replace(/!(urgent|high|medium|low)\b/gi, (_match: string, word: string) => {
    if (!priority) priority = PRIORITY_BY_WORD[word.toLowerCase()]
    return ' '
  })

  let date: string | undefined
  const setDate = (d: Date) => { if (!date) date = formatDate(d) }

  // yyyy-mm-dd
  rest = rest.replace(/\b(\d{4})-(\d{1,2})-(\d{1,2})\b/g,
    (match: string, year: string, month: string, day: string) => {
      const d = validDate(Number(year), Number(month), Number(day))
      if (!d) return match
      setDate(d)
      return ' '
    })

  // dd/mm (optional /yyyy or /yy)
  rest = rest.replace(/\b(\d{1,2})\/(\d{1,2})(?:\/(\d{4}|\d{2}))?\b/g,
    (match: string, day: string, month: string, year: string | undefined) => {
      const y = year ? (year.length === 2 ? 2000 + Number(year) : Number(year)) : now.getFullYear()
      const d = validDate(y, Number(month), Number(day))
      if (!d) return match
      setDate(d)
      return ' '
    })

  // in N days
  rest = rest.replace(/\bin\s+(\d+)\s+days?\b/gi, (_match: string, n: string) => {
    setDate(addDays(now, Number(n)))
    return ' '
  })

  // today / tomorrow
  rest = rest.replace(/\b(today|tomorrow)\b/gi, (_match: string, word: string) => {
    setDate(addDays(now, word.toLowerCase() === 'tomorrow' ? 1 : 0))
    return ' '
  })

  // Weekday names: next occurrence, including today if it matches.
  rest = rest.replace(
    /\b(monday|tuesday|wednesday|thursday|friday|saturday|sunday|tues|thurs|thur|mon|tue|wed|thu|fri|sat|sun)\b/gi,
    (_match: string, word: string) => {
      const target = WEEKDAYS[word.toLowerCase()]
      if (target === undefined) return _match
      setDate(addDays(now, (target - now.getDay() + 7) % 7))
      return ' '
    })

  let time: string | undefined
  const setTime = (value: string) => { if (!time) time = value }

  // H am/pm and Ham/pm (e.g. 9 am, 9:30pm) — before the 24h pattern so the
  // am/pm suffix is not left behind.
  rest = rest.replace(/\b(1[0-2]|0?[1-9])(?::([0-5]\d))?\s*([ap]m)\b/gi,
    (_match: string, hour: string, minute: string | undefined, suffix: string) => {
      let h = Number(hour)
      const m = minute ? Number(minute) : 0
      if (suffix.toLowerCase() === 'pm' && h !== 12) h += 12
      if (suffix.toLowerCase() === 'am' && h === 12) h = 0
      setTime(`${pad2(h)}:${pad2(m)}`)
      return ' '
    })

  // HH:MM (24h)
  rest = rest.replace(/\b([01]?\d|2[0-3]):([0-5]\d)\b/g,
    (_match: string, hour: string, minute: string) => {
      setTime(`${pad2(Number(hour))}:${pad2(Number(minute))}`)
      return ' '
    })

  // Cleanup: collapse whitespace, drop spaces left before punctuation, and
  // trim trailing punctuation/spaces (and leading separators).
  let title = rest.replace(/\s+/g, ' ').trim()
  title = title.replace(/\s+([,.;:!?])/g, '$1')
  title = title.replace(/^[\s,;:]+/, '').replace(/[\s,.;:!?]+$/, '')
  title = title.trim()

  const result: ParsedQuickTask = { title, tags }
  if (date) result.date = date
  if (time) result.time = time
  if (priority) result.priority = priority
  return result
}

export function describeParsed(p: ParsedQuickTask, now = new Date()): string[] {
  const chips: string[] = []

  if (p.date) {
    let label = p.date
    if (p.date === formatDate(addDays(now, 0))) {
      label = 'Today'
    } else if (p.date === formatDate(addDays(now, 1))) {
      label = 'Tomorrow'
    } else {
      const parts = p.date.split('-').map(Number)
      if (parts.length === 3 && parts.every(n => !Number.isNaN(n))) {
        const d = new Date(parts[0], parts[1] - 1, parts[2])
        if (d.getFullYear() === parts[0] && d.getMonth() === parts[1] - 1 && d.getDate() === parts[2]) {
          label = WEEKDAY_LABELS[d.getDay()]
        }
      }
    }
    chips.push(p.time ? `📅 ${label} · ${p.time}` : `📅 ${label}`)
  } else if (p.time) {
    chips.push(`🕐 ${p.time}`)
  }

  if (p.priority) chips.push(`!${p.priority}`)
  for (const tag of p.tags) chips.push(`#${tag}`)
  return chips
}
