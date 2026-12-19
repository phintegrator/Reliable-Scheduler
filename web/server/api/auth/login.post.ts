import { db } from '../../utils/db'
import { createSession, requireBody, verifyPassword } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const body = requireBody(await readBody(event)) as { email?: string; password?: string }
  const email = String(body.email || '').trim().toLowerCase()
  const user = await db.user.findUnique({ where: { email } })
  if (!user || !verifyPassword(String(body.password || ''), user.passwordHash)) {
    throw createError({ statusCode: 401, statusMessage: 'Incorrect email or password' })
  }
  const membership = await db.membership.findFirst({ where: { userId: user.id }, orderBy: { createdAt: 'asc' } })
  await createSession(event, user.id)
  return { id: user.id, name: user.name, email: user.email, workspaceId: membership?.workspaceId }
})
