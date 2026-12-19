import { randomBytes } from 'node:crypto'
import { getRequestURL } from 'h3'
import { ROLES } from '../../../../shared/constants'
import { db } from '../../../utils/db'
import { audit, getUser, requireBody, requireWorkspace } from '../../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace, role } = await requireWorkspace(event, 'member:update')
  if (role !== 'OWNER' && role !== 'ADMIN') throw createError({ statusCode: 403, statusMessage: 'Only owners and admins can invite' })
  const user = await getUser(event)!
  const body = requireBody(await readBody(event)) as { email?: string; role?: string }
  const email = String(body.email || '').trim().toLowerCase()
  if (!/^\S+@\S+\.\S+$/.test(email)) throw createError({ statusCode: 400, statusMessage: 'Enter a valid email' })
  if (!ROLES.includes(body.role as any) || body.role === 'OWNER') throw createError({ statusCode: 400, statusMessage: 'Invalid role' })
  if (await db.membership.findFirst({ where: { workspaceId: workspace.id, user: { email } } })) {
    throw createError({ statusCode: 409, statusMessage: 'This person is already a member' })
  }
  const token = randomBytes(24).toString('base64url')
  const invite = await db.invitation.create({
    data: {
      email, role: body.role || 'MEMBER', token, workspaceId: workspace.id, invitedById: user.id,
      expiresAt: new Date(Date.now() + 7 * 86400000),
    },
  })
  const origin = getRequestURL(event).origin
  await audit(event, workspace.id, 'member.invite', email)
  return { ...invite, url: `${origin}/join/${token}` }
})
