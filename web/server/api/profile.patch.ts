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
  if ('avatarColor' in body) data.avatarColor = String(body.avatarColor)
  if ('emailNotifications' in body) data.emailNotifications = Boolean(body.emailNotifications)
  return db.user.update({ where: { id: user.id }, data })
})
