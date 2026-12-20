import { randomBytes, createHash } from 'node:crypto'
import { slugify } from '../../../shared/constants'
import { db } from '../../utils/db'
import { createSession, hashPassword, requireBody } from '../../utils/auth'
import { enforceRateLimit } from '../../utils/rate-limit'
import { appOrigin, sendMail } from '../../utils/mail'
import { TOKEN_TYPES } from '../../utils/tokens'

export default defineEventHandler(async (event) => {
  enforceRateLimit(event, 'auth:register', 10, 60 * 60 * 1000)
  const body = requireBody(await readBody(event)) as {
    name?: string; email?: string; password?: string; workspaceName?: string
  }
  const name = String(body.name || '').trim()
  const email = String(body.email || '').trim().toLowerCase()
  const password = String(body.password || '')

  if (name.length < 2) throw createError({ statusCode: 400, statusMessage: 'Name must be at least 2 characters' })
  if (!/^\S+@\S+\.\S+$/.test(email)) throw createError({ statusCode: 400, statusMessage: 'Enter a valid email address' })
  if (password.length < 8) throw createError({ statusCode: 400, statusMessage: 'Password must be at least 8 characters' })
  if (await db.user.findUnique({ where: { email } })) throw createError({ statusCode: 409, statusMessage: 'An account with that email already exists' })

  const workspaceName = String(body.workspaceName || `${name}'s workspace`).trim()
  const baseSlug = slugify(workspaceName)
  let slug = baseSlug
  let i = 2
  while (await db.workspace.findUnique({ where: { slug } })) slug = `${baseSlug}-${i++}`

  const passwordHash = await hashPassword(password)
  const verifyRaw = randomBytes(32).toString('base64url')
  const verifyHash = createHash('sha256').update(verifyRaw).digest('hex')
  const month = new Date().toISOString().slice(0, 7)

  const { user, workspace } = await db.$transaction(async (tx) => {
    const createdUser = await tx.user.create({
      data: { name, email, passwordHash },
    })
    const createdWorkspace = await tx.workspace.create({
      data: { name: workspaceName, slug, ownerId: createdUser.id },
    })
    await tx.membership.create({ data: { userId: createdUser.id, workspaceId: createdWorkspace.id, role: 'OWNER' } })
    await tx.subscription.create({
      data: {
        workspaceId: createdWorkspace.id,
        currentPeriodEnd: new Date(Date.now() + 30 * 86400000),
      },
    })
    await tx.usageRecord.create({ data: { workspaceId: createdWorkspace.id, month } })
    await tx.authToken.create({
      data: {
        tokenHash: verifyHash,
        userId: createdUser.id,
        type: TOKEN_TYPES.VERIFY_EMAIL,
        expiresAt: new Date(Date.now() + 24 * 60 * 60 * 1000),
      },
    })
    return { user: createdUser, workspace: createdWorkspace }
  })

  await createSession(event, user.id, true)

  const verifyUrl = `${appOrigin(event)}/verify-email?token=${encodeURIComponent(verifyRaw)}`
  await sendMail({
    to: user.email,
    subject: 'Verify your Cadence email',
    text: `Welcome to Cadence, ${user.name}!\n\nVerify your email address to accept workspace invitations and recover your account:\n\n${verifyUrl}\n\nThis link expires in 24 hours.`,
  }).catch(error => console.error('Could not send verification email:', error))

  return {
    id: user.id,
    name: user.name,
    email: user.email,
    workspaceId: workspace.id,
    verificationRequired: true,
  }
})
