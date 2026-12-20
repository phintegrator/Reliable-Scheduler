import { db } from '../../utils/db'
import { createSession, requireBody, verifyPassword } from '../../utils/auth'
import { enforceRateLimit } from '../../utils/rate-limit'

export default defineEventHandler(async (event) => {
  enforceRateLimit(event, 'auth:login', 25, 15 * 60 * 1000)
  const body = requireBody(await readBody(event)) as { email?: string; password?: string; remember?: boolean }
  const email = String(body.email || '').trim().toLowerCase()
  const user = await db.user.findUnique({ where: { email } })
  if (!user || !(await verifyPassword(String(body.password || ''), user.passwordHash))) {
    throw createError({ statusCode: 401, statusMessage: 'Incorrect email or password' })
  }
  const membership = await db.membership.findFirst({ where: { userId: user.id }, orderBy: { createdAt: 'asc' } })
  await createSession(event, user.id, body.remember !== false)
  return {
    id: user.id,
    name: user.name,
    email: user.email,
    workspaceId: membership?.workspaceId,
    emailVerified: Boolean(user.emailVerifiedAt),
  }
})
