import { validateJobConfig } from '../../utils/job-config'
import { CATCH_UP_POLICIES } from '../../../shared/constants'
import { db } from '../../utils/db'
import { audit, requireBody, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'job:create')
  const body = requireBody(await readBody(event)) as Record<string, any>
  const name = String(body.name || '').trim()
  const command = String(body.command || '').trim()
  if (name.length < 2) throw createError({ statusCode: 400, statusMessage: 'Job name is required' })
  if (!command) throw createError({ statusCode: 400, statusMessage: 'A command is required' })
  if (body.timeoutSec != null && (Number(body.timeoutSec) < 1 || Number(body.timeoutSec) > 86400)) {
    throw createError({ statusCode: 400, statusMessage: 'Timeout must be between 1 and 86400 seconds' })
  }
  if (body.retries != null && (Number(body.retries) < 0 || Number(body.retries) > 10)) {
    throw createError({ statusCode: 400, statusMessage: 'Retries must be between 0 and 10' })
  }
  if (body.projectId) {
    const project = await db.project.findFirst({ where: { id: String(body.projectId), workspaceId: workspace.id } })
    if (!project) throw createError({ statusCode: 400, statusMessage: 'Project not found in this workspace' })
  }
  const catchUpPolicy = CATCH_UP_POLICIES.includes(body.catchUpPolicy) ? body.catchUpPolicy : 'RUN_ONCE'
  const schedule = 'schedule' in body ? body.schedule : '0 * * * *'
  const timezone = 'timezone' in body ? body.timezone : 'UTC'

  validateJobConfig({ schedule, timezone, timeoutSec: Number(body.timeoutSec ?? 300), retries: Number(body.retries ?? 2), retryDelaySec: Number(body.retryDelaySec ?? 60), catchUpPolicy })
  const job = await db.job.create({
    data: {
      name,
      description: body.description ? String(body.description) : null,
      schedule: schedule.trim(),
      timezone,
      command,
      workingDir: body.workingDir ? String(body.workingDir) : null,
      timeoutSec: Number(body.timeoutSec ?? 300),
      retries: Number(body.retries ?? 2),
      retryDelaySec: Number(body.retryDelaySec ?? 60),
      catchUpPolicy,
      tags: JSON.stringify(Array.isArray(body.tags) ? body.tags : []),
      enabled: body.enabled !== false,
      workspaceId: workspace.id,
      projectId: body.projectId ? String(body.projectId) : null,
    },
  })
  await audit(event, workspace.id, 'job.create', job.name)
  return job
})
