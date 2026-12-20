import { PLANS, type PlanId } from '../../../shared/constants'
import { db } from '../../utils/db'
import { requireUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await requireUser(event)
  const token = getRouterParam(event, 'token')!
  if (!user.emailVerifiedAt) {
    throw createError({ statusCode: 403, statusMessage: 'Verify your email address before accepting an invitation' })
  }
  const invite = await db.invitation.findUnique({ where: { token }, include: { workspace: true } })
  if (!invite) throw createError({ statusCode: 404, statusMessage: 'Invitation not found' })
  if (invite.acceptedAt) throw createError({ statusCode: 409, statusMessage: 'This invitation was already used' })
  if (invite.expiresAt < new Date()) throw createError({ statusCode: 410, statusMessage: 'This invitation has expired' })
  if (invite.email.toLowerCase() !== user.email.toLowerCase()) {
    throw createError({ statusCode: 403, statusMessage: `This invitation is for ${invite.email}` })
  }

  const membership = await db.$transaction(async (tx) => {
    const existing = await tx.membership.findUnique({
      where: { userId_workspaceId: { userId: user.id, workspaceId: invite.workspaceId } },
    })
    let result = existing
    if (!result) {
      const plan = PLANS[invite.workspace.plan as PlanId] || PLANS.FREE
      const seats = await tx.membership.count({ where: { workspaceId: invite.workspaceId } })
      if (seats >= plan.seats) {
        throw createError({ statusCode: 402, statusMessage: `This workspace has reached its ${plan.seats}-seat plan limit. Ask an admin to upgrade before joining.` })
      }
      result = await tx.membership.create({
        data: { userId: user.id, workspaceId: invite.workspaceId, role: invite.role },
      })
    }
    await tx.invitation.update({ where: { id: invite.id }, data: { acceptedAt: new Date() } })
    return result
  })

  return { ok: true, workspaceId: invite.workspaceId, workspaceName: invite.workspace.name, role: membership.role }
})
