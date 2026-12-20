import { ROLES } from '../../../../shared/constants'
import { db } from '../../../utils/db'
import { audit, requireBody, requireWorkspaceRoute } from '../../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspaceRoute(event, 'member:update')
  const body = requireBody(await readBody(event)) as { userId?: string; role?: string }
  if (!ROLES.includes(body.role as any) || body.role === 'OWNER') throw createError({ statusCode: 400, statusMessage: 'Invalid role' })
  const membership = await db.membership.findFirst({ where: { workspaceId: workspace.id, userId: body.userId } })
  if (!membership) throw createError({ statusCode: 404, statusMessage: 'Member not found' })
  if (membership.role === 'OWNER') throw createError({ statusCode: 400, statusMessage: 'The workspace owner role cannot be changed' })
  const updated = await db.membership.update({ where: { id: membership.id }, data: { role: body.role } })
  await audit(event, workspace.id, 'member.role', body.userId || '', { role: body.role })
  return updated
})
