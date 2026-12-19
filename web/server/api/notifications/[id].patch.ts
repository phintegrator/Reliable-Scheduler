import { db } from '../../utils/db'
import { getUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await getUser(event)
  if (!user) throw createError({ statusCode: 401, statusMessage: 'Authentication required' })
  const id = getRouterParam(event, 'id')!
  const body = await readBody(event).catch(() => ({})) as { read?: boolean }
  const notification = await db.notification.findFirst({ where: { id, userId: user.id } })
  if (!notification) throw createError({ statusCode: 404, statusMessage: 'Notification not found' })
  return db.notification.update({ where: { id }, data: { read: body?.read ?? true } })
})
