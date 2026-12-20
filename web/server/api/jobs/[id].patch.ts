import { validateJobConfig } from '../../utils/job-config'
import { db } from '../../utils/db'
import { audit, requireBody, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'job:update')
  const id = getRouterParam(event, 'id')!
  const existing = await db.job.findFirst({ where: { id, workspaceId: workspace.id } })
  if (!existing) throw createError({ statusCode: 404, statusMessage: 'Job not found' })

  if (existing.id.startsWith('local_' + workspace.id + '_')) throw createError({ statusCode: 400, statusMessage: 'This job is managed by the Rust client' })

  const body = requireBody(await readBody(event)) as Record<string, any>
  if (body.projectId && !await db.project.findFirst({ where: { id: String(body.projectId), workspaceId: workspace.id } })) {
    throw createError({ statusCode: 400, statusMessage: 'Project not found in this workspace' })
  }
  const data: Record<string, any> = {}
  for (const key of ['name', 'description', 'schedule', 'timezone', 'command', 'workingDir', 'timeoutSec', 'retries', 'retryDelaySec', 'catchUpPolicy', 'enabled', 'projectId']) {
    if (!(key in body)) continue
    const value = body[key]
    if (key === 'name' && String(value || '').trim().length < 2) throw createError({ statusCode: 400, statusMessage: 'Job name is required' })
    if (key === 'command' && !String(value || '').trim()) throw createError({ statusCode: 400, statusMessage: 'A command is required' })
    data[key] = key === 'schedule' || key === 'timezone' ? value : key === 'description' || key === 'workingDir' || key === 'projectId'
      ? (value ? String(value) : null)
      : key === 'enabled' ? Boolean(value) : key === 'timeoutSec' || key === 'retries' || key === 'retryDelaySec' ? Number(value) : String(value)
  }
  if ('tags' in body) data.tags = JSON.stringify(Array.isArray(body.tags) ? body.tags : [])

  validateJobConfig({ ...existing, ...data })
  if ('schedule' in data) data.schedule = data.schedule.trim()
  if (['schedule', 'timezone', 'enabled'].some(key => key in data)) data.scheduleCursor = new Date()
  const job = await db.job.update({ where: { id }, data })
  await audit(event, workspace.id, 'job.update', job.name, { changes: Object.keys(data) })
  return job
})
