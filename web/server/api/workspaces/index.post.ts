import { slugify } from '../../../shared/constants'
import { db } from '../../utils/db'
import { audit, createSession, requireBody, requireUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await requireUser(event)
  const body = requireBody(await readBody(event)) as { name?: string; description?: string }
  const name = String(body.name || '').trim()
  if (name.length < 2) throw createError({ statusCode: 400, statusMessage: 'Workspace name is required' })

  let slug = slugify(name)
  const taken = await db.workspace.findUnique({ where: { slug } })
  if (taken) slug = `${slug}-${Date.now().toString(36).slice(-4)}`

  const workspace = await db.workspace.create({
    data: { name, description: body.description ? String(body.description) : null, slug, ownerId: user.id },
  })
  await db.membership.create({ data: { userId: user.id, workspaceId: workspace.id, role: 'OWNER' } })
  await db.subscription.create({ data: { workspaceId: workspace.id, currentPeriodEnd: new Date(Date.now() + 30 * 86400000) } })
  await db.usageRecord.create({ data: { workspaceId: workspace.id, month: new Date().toISOString().slice(0, 7) } })
  await audit(event, workspace.id, 'workspace.create', workspace.name)
  await createSession(event, user.id)
  return workspace
})
