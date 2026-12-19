import { db } from '../../utils/db'
import { paginate, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'job:read')
  const q = getQuery(event)
  const { page, limit, skip } = paginate(q, 50)
  const search = String(q.search || '').trim()
  const projectId = String(q.projectId || '')
  const enabled = q.enabled === 'true' ? true : q.enabled === 'false' ? false : undefined

  const where = {
    workspaceId: workspace.id,
    ...(projectId ? { projectId } : {}),
    ...(enabled !== undefined ? { enabled } : {}),
    ...(search ? { OR: [{ name: { contains: search } }, { description: { contains: search } }, { command: { contains: search } }] } : {}),
  }

  const [jobs, total] = await Promise.all([
    db.job.findMany({
      where,
      include: {
        project: { select: { id: true, name: true, color: true } },
        runs: { orderBy: { createdAt: 'desc' }, take: 1, select: { id: true, status: true, createdAt: true, durationMs: true } },
        _count: { select: { runs: true, alerts: true } },
      },
      orderBy: { createdAt: 'desc' },
      skip,
      take: limit,
    }),
    db.job.count({ where }),
  ])

  return { jobs, total, page, limit, pages: Math.ceil(total / limit) }
})
