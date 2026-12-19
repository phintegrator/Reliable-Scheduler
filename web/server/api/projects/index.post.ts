import { PLANS, type PlanId } from '../../../shared/constants'
import { db } from '../../utils/db'
import { audit, requireBody, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'job:create')
  const body = requireBody(await readBody(event)) as { name?: string; description?: string; color?: string }
  const name = String(body.name || '').trim()
  if (name.length < 2) throw createError({ statusCode: 400, statusMessage: 'Project name is required' })
  const count = await db.project.count({ where: { workspaceId: workspace.id } })
  const limit = PLANS[workspace.plan as PlanId]?.projects ?? 2
  if (count >= limit) throw createError({ statusCode: 402, statusMessage: `Your plan allows ${limit} projects` })

  const project = await db.project.create({
    data: { name, description: body.description ? String(body.description) : null, color: body.color || '#570df8', workspaceId: workspace.id },
  })
  await audit(event, workspace.id, 'project.create', project.name)
  return project
})
