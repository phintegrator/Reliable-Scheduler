import { db } from '../../utils/db'
import { getUser } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const user = await getUser(event)
  if (!user) return []
  const memberships = await db.membership.findMany({
    where: { userId: user.id },
    include: { workspace: { include: { _count: { select: { jobs: true, memberships: true } } } } },
    orderBy: { createdAt: 'asc' },
  })
  return memberships.map(m => ({
    ...m.workspace,
    role: m.role,
    jobCount: m.workspace._count.jobs,
    memberCount: m.workspace._count.memberships,
  }))
})
