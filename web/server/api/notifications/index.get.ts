import { db } from '../../utils/db'
import { getUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await getUser(event)
  if (!user) return []
  return db.notification.findMany({ where: { userId: user.id }, orderBy: { createdAt: 'desc' }, take: 40 })
})
