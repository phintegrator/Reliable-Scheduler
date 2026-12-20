import { db } from '../../utils/db'
import { requireBody } from '../../utils/auth'
import { enforceRateLimit } from '../../utils/rate-limit'
import { consumeAuthToken, TOKEN_TYPES } from '../../utils/tokens'

export default defineEventHandler(async (event) => {
  enforceRateLimit(event, 'auth:verify-email', 30, 15 * 60 * 1000)
  const body = requireBody(await readBody(event)) as { token?: string }
  const userId = await consumeAuthToken(String(body.token || ''), TOKEN_TYPES.VERIFY_EMAIL)
  if (!userId) throw createError({ statusCode: 400, statusMessage: 'This verification link is invalid or has expired' })
  const user = await db.user.update({ where: { id: userId }, data: { emailVerifiedAt: new Date() } })
  return { ok: true, email: user.email }
})
