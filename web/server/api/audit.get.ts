import { db } from '../utils/db'
import { paginate, requireWorkspace } from '../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event)
  const { page, limit, skip } = paginate(getQuery(event), 30)
  const [logs, total] = await Promise.all([
    db.auditLog.findMany({
      where: { workspaceId: workspace.id },
      include: { user: { select: { name: true, avatarColor: true, email: true } } },
      orderBy: { createdAt: 'desc' }, skip, take: limit,
    }),
    db.auditLog.count({ where: { workspaceId: workspace.id } }),
  ])
  return { logs, total, page, pages: Math.ceil(total / limit) }
})
