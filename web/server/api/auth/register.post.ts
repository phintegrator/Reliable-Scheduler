import { slugify } from '../../../shared/constants'
import { db } from '../../utils/db'
import { createSession, hashPassword, requireBody } from '../../utils/auth'

export default defineEventHandler(async (event) => {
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

  const user = await db.user.create({
    data: { name, email, passwordHash: hashPassword(password) },
  })

  const workspace = await db.workspace.create({
    data: { name: workspaceName, slug, ownerId: user.id },
  })
  await db.membership.create({ data: { userId: user.id, workspaceId: workspace.id, role: 'OWNER' } })
  await db.subscription.create({
    data: {
      workspaceId: workspace.id,
      currentPeriodEnd: new Date(Date.now() + 30 * 86400000),
    },
  })
  await db.usageRecord.create({
    data: { workspaceId: workspace.id, month: new Date().toISOString().slice(0, 7) },
  })

  await createSession(event, user.id)
  return { id: user.id, name: user.name, email: user.email, workspaceId: workspace.id }
})
