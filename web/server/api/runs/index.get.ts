import { RUN_STATUSES } from '../../../shared/constants'
import { db } from '../../utils/db'
import { paginate, requireWorkspace } from '../../utils/auth'

function parseDateQuery(value: unknown, label: string): Date | null {
  if (!value) return null
  const parsed = new Date(String(value))
  if (Number.isNaN(parsed.getTime())) throw createError({ statusCode: 400, statusMessage: `${label} must be a valid date` })
  return parsed
}

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'run:read')
  const q = getQuery(event)
  const { page, limit, skip } = paginate(q, 25)
  const status = String(q.status || '')
  if (status && !RUN_STATUSES.includes(status as any)) throw createError({ statusCode: 400, statusMessage: 'Invalid status filter' })
  const jobId = String(q.jobId || '')
  const search = String(q.search || '')
  const from = parseDateQuery(q.from, 'from')
  const to = parseDateQuery(q.to, 'to')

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
