import { requireUser } from '../../utils/auth'
import { enforceRateLimit } from '../../utils/rate-limit'
import { issueAuthToken, TOKEN_TYPES } from '../../utils/tokens'
import { appOrigin, sendMail } from '../../utils/mail'

export default defineEventHandler(async (event) => {
  const user = await requireUser(event)
  enforceRateLimit(event, 'auth:resend-verification', 5, 60 * 60 * 1000, user.id)
  if (user.emailVerifiedAt) return { ok: true, alreadyVerified: true }
  const token = await issueAuthToken(user.id, TOKEN_TYPES.VERIFY_EMAIL, 24 * 60 * 60 * 1000)
  const verifyUrl = `${appOrigin(event)}/verify-email?token=${encodeURIComponent(token)}`
  const result = await sendMail({
    to: user.email,
    subject: 'Verify your Cadence email',
    text: `Verify your email address to accept workspace invitations and recover your account:\n\n${verifyUrl}\n\nThis link expires in 24 hours.`,
  })
  return { ok: true, delivery: result.mode }
})
