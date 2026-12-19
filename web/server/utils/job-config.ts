import { Cron } from 'croner'
import { CATCH_UP_POLICIES } from '../../shared/constants'

export function validateJobConfig(job: Record<string, any>) {
  try {
    if (String(job.schedule).trim().split(/\s+/).length !== 5) throw new Error()
    new Cron(job.schedule, { timezone: job.timezone })
    new Intl.DateTimeFormat('en', { timeZone: job.timezone })
  } catch {
    throw createError({ statusCode: 400, statusMessage: 'Invalid five-field cron schedule or timezone' })
  }
  for (const [field, min, max] of [['timeoutSec', 1, 86400], ['retries', 0, 10], ['retryDelaySec', 0, 86400]] as const) {
    if (!Number.isInteger(job[field]) || job[field] < min || job[field] > max) {
      throw createError({ statusCode: 400, statusMessage: field + ' must be an integer between ' + min + ' and ' + max })
    }
  }
  if (!CATCH_UP_POLICIES.includes(job.catchUpPolicy)) throw createError({ statusCode: 400, statusMessage: 'Invalid catch-up policy' })
}
