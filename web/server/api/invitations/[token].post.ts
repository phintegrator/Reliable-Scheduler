import { db } from '../../utils/db'
import { createSession, requireUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await requireUser(event)
  const token = getRouterParam(event, 'token')!
  const invite = await db.invitation.findUnique({ where: { token }, include: { workspace: true } })
  if (!invite) throw createError({ statusCode: 404, statusMessage: 'Invitation not found' })
  if (invite.acceptedAt) throw createError({ statusCode: 409, statusMessage: 'This invitation was already used' })
  if (invite.expiresAt < new Date()) throw createError({ statusCode: 410, statusMessage: 'This invitation has expired' })
  if (invite.email.toLowerCase() !== user.email.toLowerCase()) {
    throw createError({ statusCode: 403, statusMessage: `This invitation is for ${invite.email}` })
  }
  await db.$transaction([
    db.membership.upsert({
      where: { userId_workspaceId: { userId: user.id, workspaceId: invite.workspaceId } },
      create: { userId: user.id, workspaceId: invite.workspaceId, role: invite.role },
      update: { role: invite.role },
    }),
    db.invitation.update({ where: { id: invite.id }, data: { acceptedAt: new Date() } }),
  ])
  await createSession(event, user.id)
  return { ok: true, workspaceId: invite.workspaceId, workspaceName: invite.workspace.name }
})
