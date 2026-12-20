import { db } from '../../../../utils/db'
import { audit, requireWorkspaceRoute } from '../../../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspaceRoute(event, 'member:update')
  const inviteId = getRouterParam(event, 'inviteId')!
  const invite = await db.invitation.findFirst({ where: { id: inviteId, workspaceId: workspace.id } })
  if (!invite) throw createError({ statusCode: 404, statusMessage: 'Invitation not found' })
  await db.invitation.delete({ where: { id: invite.id } })
  await audit(event, workspace.id, 'member.invite.revoke', invite.email)
  return { ok: true }
})
