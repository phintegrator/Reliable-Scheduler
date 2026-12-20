import { db } from '../../../../utils/db'
import { audit, requireUser, requireWorkspaceRoute } from '../../../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspaceRoute(event, 'member:delete')
  const user = await requireUser(event)
  const userId = getRouterParam(event, 'userId')!
  const membership = await db.membership.findFirst({ where: { workspaceId: workspace.id, userId } })
  if (!membership) throw createError({ statusCode: 404, statusMessage: 'Member not found' })
  if (membership.role === 'OWNER') throw createError({ statusCode: 400, statusMessage: 'The owner cannot be removed' })
  if (userId === user.id) throw createError({ statusCode: 400, statusMessage: 'You cannot remove yourself' })
  await db.membership.delete({ where: { id: membership.id } })
  await audit(event, workspace.id, 'member.remove', userId)
  return { ok: true }
})
