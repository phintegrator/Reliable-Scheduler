import { db } from '../utils/db'
import { getUser, requireBody } from '../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await getUser(event)
  if (!user) throw createError({ statusCode: 401, statusMessage: 'Authentication required' })
  const body = requireBody(await readBody(event)) as Record<string, any>
  const data: Record<string, any> = {}
  if ('name' in body) {
    const name = String(body.name || '').trim()
    if (name.length < 2) throw createError({ statusCode: 400, statusMessage: 'Name is required' })
    data.name = name
  }
  if ('bio' in body) data.bio = body.bio ? String(body.bio).slice(0, 300) : null
  if ('avatarColor' in body) {
    const color = String(body.avatarColor || '')
    if (!/^#[0-9a-f]{6}$/i.test(color)) throw createError({ statusCode: 400, statusMessage: 'Avatar color must be a hex color' })
    data.avatarColor = color
  }
  for (const key of ['emailNotifications', 'digestNotifications', 'weeklyNotifications', 'quotaNotifications']) {
    if (key in body) data[key] = Boolean(body[key])
  }
  return db.user.update({
    where: { id: user.id },
    data,
    select: {
      id: true, name: true, email: true, avatarColor: true, bio: true,
      emailVerifiedAt: true, emailNotifications: true, digestNotifications: true,
      weeklyNotifications: true, quotaNotifications: true,
    },
  })
})
