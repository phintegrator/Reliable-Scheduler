import { db } from '../../utils/db'
import { requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'job:read')
  const id = getRouterParam(event, 'id')!
  const job = await db.job.findFirst({
    where: { id, workspaceId: workspace.id },
    include: {
      project: { select: { id: true, name: true, color: true } },
      alerts: { orderBy: { createdAt: 'desc' } },
      runs: { orderBy: { createdAt: 'desc' }, take: 25 },
    },
  })
  if (!job) throw createError({ statusCode: 404, statusMessage: 'Job not found' })

  const [total, success, failed, avg] = await Promise.all([
    db.run.count({ where: { jobId: id } }),
    db.run.count({ where: { jobId: id, status: 'SUCCESS' } }),
    db.run.count({ where: { jobId: id, status: { in: ['FAILED', 'TIMEOUT'] } } }),
    db.run.aggregate({ where: { jobId: id, durationMs: { not: null } }, _avg: { durationMs: true } }),
  ])

  return {
    ...job,
    tags: JSON.parse(job.tags || '[]'),
    stats: { total, success, failed, successRate: total ? Math.round((success / total) * 1000) / 10 : 100, avgDurationMs: Math.round(avg._avg.durationMs || 0) },
  }
})
