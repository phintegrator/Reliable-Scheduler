import { CATCH_UP_POLICIES } from '../../shared/constants'
import { validateSchedule } from '../../shared/schedule-validation'

export function validateJobConfig(job: Record<string, any>) {
  const validation = validateSchedule(job.schedule, job.timezone)
  if (validation.error) throw createError({ statusCode: 400, statusMessage: 'Invalid job schedule', data: { message: validation.error } })
  for (const [field, min, max] of [['timeoutSec', 1, 86400], ['retries', 0, 10], ['retryDelaySec', 0, 86400]] as const) {
    if (!Number.isInteger(job[field]) || job[field] < min || job[field] > max) {
      throw createError({ statusCode: 400, statusMessage: field + ' must be an integer between ' + min + ' and ' + max })
    }
  }
  if (!CATCH_UP_POLICIES.includes(job.catchUpPolicy)) throw createError({ statusCode: 400, statusMessage: 'Invalid catch-up policy' })
}
