import { db } from '../../utils/db'
import { hashPassword, requireBody } from '../../utils/auth'
import { enforceRateLimit } from '../../utils/rate-limit'
import { consumeAuthToken, TOKEN_TYPES } from '../../utils/tokens'

export default defineEventHandler(async (event) => {
  enforceRateLimit(event, 'auth:reset-password', 20, 60 * 60 * 1000)
  const body = requireBody(await readBody(event)) as { token?: string; password?: string }
  const password = String(body.password || '')
  if (password.length < 8) throw createError({ statusCode: 400, statusMessage: 'Password must be at least 8 characters' })
  const userId = await consumeAuthToken(String(body.token || ''), TOKEN_TYPES.RESET_PASSWORD)
  if (!userId) throw createError({ statusCode: 400, statusMessage: 'This reset link is invalid or has expired' })
  const passwordHash = await hashPassword(password)
  await db.$transaction([
    db.user.update({
      where: { id: userId },
      data: { passwordHash, emailVerifiedAt: new Date() },
    }),
    db.session.deleteMany({ where: { userId } }),
  ])
  return { ok: true }
})
