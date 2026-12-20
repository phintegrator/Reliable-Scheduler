import { validateSchedule } from '../../shared/schedule-validation'

export const minuteIntervals = [1, 2, 3, 4, 5, 6, 10, 12, 15, 20, 30]
export const hourIntervals = [1, 2, 3, 4, 6, 8, 12]
export const weekdays = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']

export type ScheduleFrequency = 'minutes' | 'hours' | 'daily' | 'weekly' | 'monthly'
export type GuidedSchedule = { frequency: ScheduleFrequency; interval: number; time: string; days: number[]; monthDay: number }

export function defaultGuidedSchedule(): GuidedSchedule {
  return { frequency: 'hours', interval: 1, time: '09:00', days: [1, 2, 3, 4, 5], monthDay: 1 }
}

export function toCron(schedule: GuidedSchedule): string {
  const { frequency, interval, time, days, monthDay } = schedule
  if (frequency === 'minutes') return minuteIntervals.includes(interval) ? `${interval === 1 ? '*' : `*/${interval}`} * * * *` : ''
  if (frequency === 'hours') return hourIntervals.includes(interval) ? `0 ${interval === 1 ? '*' : `*/${interval}`} * * *` : ''
  if (!/^([01]\d|2[0-3]):[0-5]\d$/.test(time)) return ''
  const [hour, minute] = time.split(':').map(Number)
  if (frequency === 'daily') return `${minute} ${hour} * * *`
  if (frequency === 'weekly') return days.length && days.every(day => Number.isInteger(day) && day >= 0 && day <= 6) ? `${minute} ${hour} * * ${[...new Set(days)].sort((a, b) => a - b).join(',')}` : ''
  return Number.isInteger(monthDay) && monthDay >= 1 && monthDay <= 31 ? `${minute} ${hour} ${monthDay} * *` : ''
}

export function fromCron(expression: string): GuidedSchedule | null {
  const parts = expression.trim().split(/\s+/)
  if (parts.length !== 5) return null
  const [minute, hour, day, month, weekday] = parts
  if (month !== '*') return null
  const result = defaultGuidedSchedule()
  const interval = (field: string, allowed: number[]) => field === '*' ? 1 : /^\*\/\d+$/.test(field) && allowed.includes(Number(field.slice(2))) ? Number(field.slice(2)) : null
  if (day === '*' && weekday === '*') {
    const minutes = interval(minute, minuteIntervals)
    if (hour === '*' && minutes !== null) return { ...result, frequency: 'minutes', interval: minutes }
    const hours = interval(hour, hourIntervals)
    if (minute === '0' && hours !== null) return { ...result, frequency: 'hours', interval: hours }
  }
  if (!/^\d{1,2}$/.test(minute) || Number(minute) > 59 || !/^\d{1,2}$/.test(hour) || Number(hour) > 23) return null
  result.time = `${hour.padStart(2, '0')}:${minute.padStart(2, '0')}`
  if (day === '*' && weekday === '*') return { ...result, frequency: 'daily' }
  if (day === '*' && /^[0-6](,[0-6])*$/.test(weekday)) return { ...result, frequency: 'weekly', days: [...new Set(weekday.split(',').map(Number))].sort((a, b) => a - b) }
  if (day === '*' && weekday === '1-5') return { ...result, frequency: 'weekly', days: [1, 2, 3, 4, 5] }
  if (weekday === '*' && /^\d{1,2}$/.test(day) && Number(day) >= 1 && Number(day) <= 31) return { ...result, frequency: 'monthly', monthDay: Number(day) }
  return null
}

export function detectLocalTimezone(): string {
  try { return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC' }
  catch { return 'UTC' }
}

export function formatScheduleOccurrence(date: Date, timezone: string): string {
  return new Intl.DateTimeFormat('en-US', { timeZone: timezone, weekday: 'short', month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit', timeZoneName: 'short' }).format(date)
}

export function schedulePreview(expression: string, timezone: string, now = new Date()): { dates: string[]; occurrences: Date[]; error: string } {
  const result = validateSchedule(expression, timezone, now, 3)
  if (result.error) return { dates: [], occurrences: [], error: result.error }
  return { dates: result.dates.map(date => formatScheduleOccurrence(date, timezone)), occurrences: result.dates, error: '' }
}
