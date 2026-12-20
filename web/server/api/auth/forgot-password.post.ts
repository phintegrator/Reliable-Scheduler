import { db } from '../../utils/db'
import { requireBody } from '../../utils/auth'
import { enforceRateLimit } from '../../utils/rate-limit'
import { issueAuthToken, TOKEN_TYPES } from '../../utils/tokens'
import { appOrigin, sendMail } from '../../utils/mail'

export default defineEventHandler(async (event) => {
  enforceRateLimit(event, 'auth:forgot-password', 10, 60 * 60 * 1000)
  const body = requireBody(await readBody(event)) as { email?: string }
  const email = String(body.email || '').trim().toLowerCase()
  const generic = { ok: true, message: 'If that account exists, a password reset link has been sent.' }
  if (!/^\S+@\S+\.\S+$/.test(email)) return generic
  const user = await db.user.findUnique({ where: { email } })
  if (!user) return generic
  const token = await issueAuthToken(user.id, TOKEN_TYPES.RESET_PASSWORD, 60 * 60 * 1000)
  const resetUrl = `${appOrigin(event)}/reset-password?token=${encodeURIComponent(token)}`
  await sendMail({
    to: user.email,
    subject: 'Reset your Cadence password',
    text: `We received a request to reset your Cadence password.\n\nChoose a new password here:\n\n${resetUrl}\n\nThis link expires in 1 hour. Ignore this email if you did not request it.`,
  }).catch(error => console.error('Could not send password reset email:', error))
  return generic
})
