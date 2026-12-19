import { db } from '../../utils/db'
import { paginate, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'run:read')
  const q = getQuery(event)
  const { page, limit, skip } = paginate(q, 25)
  const status = String(q.status || '')
  const jobId = String(q.jobId || '')
  const search = String(q.search || '')
  const from = q.from ? new Date(String(q.from)) : null
  const to = q.to ? new Date(String(q.to)) : null

  const where = {
    workspaceId: workspace.id,
    ...(status ? { status } : {}),
    ...(jobId ? { jobId } : {}),
    ...(from || to ? { createdAt: { ...(from ? { gte: from } : {}), ...(to ? { lte: to } : {}) } } : {}),
    ...(search ? { job: { name: { contains: search } } } : {}),
  }

  const [runs, total, counts] = await Promise.all([
    db.run.findMany({
      where,
      include: { job: { select: { id: true, name: true } } },
      orderBy: { createdAt: 'desc' },
      skip,
      take: limit,
    }),
    db.run.count({ where }),
    db.run.groupBy({ by: ['status'], where: { workspaceId: workspace.id }, _count: { _all: true } }),
  ])

  const statusCounts: Record<string, number> = {}
  for (const c of counts) statusCounts[c.status] = c._count._all

  return { runs, total, page, limit, pages: Math.ceil(total / limit), statusCounts }
})
