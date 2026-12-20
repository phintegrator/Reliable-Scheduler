import { randomBytes } from 'node:crypto'
import { ROLES, PLANS, type PlanId } from '../../../../shared/constants'
import { db } from '../../../utils/db'
import { audit, getUser, requireBody, requireWorkspaceRoute } from '../../../utils/auth'
import { appOrigin, sendMail } from '../../../utils/mail'

export default defineEventHandler(async (event) => {
  const { workspace, role } = await requireWorkspaceRoute(event, 'member:update')
  if (role !== 'OWNER' && role !== 'ADMIN') throw createError({ statusCode: 403, statusMessage: 'Only owners and admins can invite' })
  const user = await getUser(event)!
  const body = requireBody(await readBody(event)) as { email?: string; role?: string }
  const email = String(body.email || '').trim().toLowerCase()
  if (!/^\S+@\S+\.\S+$/.test(email)) throw createError({ statusCode: 400, statusMessage: 'Enter a valid email' })
  if (!ROLES.includes(body.role as any) || body.role === 'OWNER') throw createError({ statusCode: 400, statusMessage: 'Invalid role' })
  if (await db.membership.findFirst({ where: { workspaceId: workspace.id, user: { email } } })) {
    throw createError({ statusCode: 409, statusMessage: 'This person is already a member' })
  }

  const plan = PLANS[workspace.plan as PlanId] || PLANS.FREE
  const [members, pending] = await Promise.all([
    db.membership.count({ where: { workspaceId: workspace.id } }),
    db.invitation.count({ where: { workspaceId: workspace.id, acceptedAt: null, expiresAt: { gt: new Date() } } }),
  ])
  if (members + pending >= plan.seats) {
    throw createError({ statusCode: 402, statusMessage: `Your ${plan.name} plan allows ${plan.seats} seats. Upgrade the plan or revoke a pending invitation.` })
  }

  const token = randomBytes(24).toString('base64url')
  const invite = await db.invitation.create({
    data: {
      email, role: body.role || 'MEMBER', token, workspaceId: workspace.id, invitedById: user.id,
      expiresAt: new Date(Date.now() + 7 * 86400000),
    },
  })
  const url = `${appOrigin(event)}/join/${token}`
  await sendMail({
    to: email,
    subject: `${user.name} invited you to ${workspace.name} on Cadence`,
    text: `You've been invited to join the ${workspace.name} workspace on Cadence as ${invite.role}.\n\nAccept the invitation:\n${url}\n\nThis link expires in 7 days.`,
  }).catch(error => console.error('Could not send invitation email:', error))
  await audit(event, workspace.id, 'member.invite', email)
  return { id: invite.id, email: invite.email, role: invite.role, expiresAt: invite.expiresAt, url }
})
