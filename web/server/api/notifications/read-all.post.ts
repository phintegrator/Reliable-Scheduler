import { db } from '../../utils/db'
import { getUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await getUser(event)
  if (!user) throw createError({ statusCode: 401, statusMessage: 'Authentication required' })
  await db.notification.updateMany({ where: { userId: user.id, read: false }, data: { read: true } })
  return { ok: true }
})
