import { Cron } from 'croner'

export type ScheduleValidation = { error: string; dates: Date[] }

/** Use the same Croner options as the execution-agent claim endpoint. */
export function validateSchedule(expression: unknown, timezone: unknown, now = new Date(), count = 1): ScheduleValidation {
  if (typeof expression !== 'string' || expression.trim().split(/\s+/).length !== 5) {
    return { error: 'Enter exactly five cron fields: minute, hour, day of month, month and weekday.', dates: [] }
  }
  if (typeof timezone !== 'string' || !timezone.trim()) return { error: 'Choose a valid timezone.', dates: [] }
  try {
    new Intl.DateTimeFormat('en', { timeZone: timezone })
  } catch {
    return { error: `Invalid timezone: ${timezone}. Choose a recognized timezone.`, dates: [] }
  }
  try {
    const dates = new Cron(expression, { timezone }).nextRuns(count, now)
    if (!dates.length) return { error: 'This schedule has no upcoming occurrences. Check the calendar dates and day conditions.', dates: [] }
    return { error: '', dates }
  } catch (error) {
    const detail = error instanceof Error ? error.message.replace(/^CronPattern:\s*/, '') : 'Invalid cron expression.'
    return { error: `Invalid schedule: ${detail}`, dates: [] }
  }
}
