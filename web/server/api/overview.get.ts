import { PLANS, type PlanId } from '../../shared/constants'
import { db } from '../utils/db'
import { getUser, requireWorkspace } from '../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace, role } = await requireWorkspace(event)
  const user = await getUser(event)
  const now = new Date()
  const monthStart = new Date(now.getFullYear(), now.getMonth(), 1)
  const since = new Date(now.getTime() - 13 * 86400000)
  since.setHours(0, 0, 0, 0)

  const [jobCount, activeJobCount, projectCount, memberCount, monthRuns, statusGroups, daily, recentRuns, alerts, audit, topFailing, usage, notifications] = await Promise.all([
    db.job.count({ where: { workspaceId: workspace.id } }),
    db.job.count({ where: { workspaceId: workspace.id, enabled: true } }),
    db.project.count({ where: { workspaceId: workspace.id } }),
    db.membership.count({ where: { workspaceId: workspace.id } }),
    db.run.count({ where: { workspaceId: workspace.id, createdAt: { gte: monthStart } } }),
    db.run.groupBy({ by: ['status'], where: { workspaceId: workspace.id, createdAt: { gte: monthStart } }, _count: { _all: true } }),
    db.run.findMany({
      where: { workspaceId: workspace.id, scheduledAt: { gte: since } },
      select: { scheduledAt: true, status: true, durationMs: true },
      orderBy: { scheduledAt: 'asc' },
    }),
    db.run.findMany({
      where: { workspaceId: workspace.id },
      include: { job: { select: { id: true, name: true } } },
      orderBy: { createdAt: 'desc' },
      take: 8,
    }),
    db.alertRule.findMany({ where: { workspaceId: workspace.id }, orderBy: { createdAt: 'desc' }, take: 5 }),
    db.auditLog.findMany({ where: { workspaceId: workspace.id }, orderBy: { createdAt: 'desc' }, take: 6, include: { user: { select: { name: true, avatarColor: true } } } }),
    db.run.groupBy({
      by: ['jobId'],
      where: { workspaceId: workspace.id, status: { in: ['FAILED', 'TIMEOUT'] }, createdAt: { gte: monthStart } },
      _count: { _all: true },
    }),
    db.usageRecord.findUnique({ where: { workspaceId_month: { workspaceId: workspace.id, month: now.toISOString().slice(0, 7) } } }),
    user ? db.notification.count({ where: { userId: user.id, read: false } }) : Promise.resolve(0),
  ])

  const statusCounts: Record<string, number> = {}
  let durationSum = 0
  let durationCount = 0
  for (const g of statusGroups) statusCounts[g.status] = g._count._all
  const success = statusCounts.SUCCESS || 0
  const failed = (statusCounts.FAILED || 0) + (statusCounts.TIMEOUT || 0)
  const successRate = monthRuns ? Math.round((success / monthRuns) * 1000) / 10 : 100

  const series = Array.from({ length: 14 }, (_, i) => {
    const d = new Date(since.getTime() + i * 86400000)
    const key = d.toISOString().slice(0, 10)
    return { date: key, label: d.toLocaleDateString('en-US', { month: 'short', day: 'numeric' }), total: 0, success: 0, failed: 0, durationMs: 0 }
  })
  const bucketMap = new Map(series.map(s => [s.date, s]))
  for (const r of daily) {
    const bucket = bucketMap.get(r.scheduledAt.toISOString().slice(0, 10))
    if (!bucket) continue
    bucket.total++
    if (r.status === 'SUCCESS') bucket.success++
    if (r.status === 'FAILED' || r.status === 'TIMEOUT') bucket.failed++
    bucket.durationMs += r.durationMs || 0
    durationSum += r.durationMs || 0
    durationCount++
  }

  topFailing.sort((a, b) => b._count._all - a._count._all)
  const failingJobIds = topFailing.slice(0, 5).map(t => t.jobId)
  const failingJobs = failingJobIds.length
    ? await db.job.findMany({ where: { id: { in: failingJobIds } }, select: { id: true, name: true, enabled: true } })
    : []
  const failureBreakdown = topFailing.slice(0, 5).map(t => ({
    count: t._count._all,
    job: failingJobs.find(j => j.id === t.jobId) || { id: t.jobId, name: 'Deleted job', enabled: false },
  }))

  const plan = (PLANS[workspace.plan as PlanId] || PLANS.FREE)
  const quota = usage?.runs || 0

  return {
    workspace: { id: workspace.id, name: workspace.name, plan: workspace.plan, role },
    kpis: {
      jobs: jobCount,
      activeJobs: activeJobCount,
      projects: projectCount,
      members: memberCount,
      runsThisMonth: monthRuns,
      successRate,
      failedRuns: failed,
      avgDurationMs: durationCount ? Math.round(durationSum / durationCount) : 0,
      alerts: alerts.length,
      quota,
      quotaLimit: plan.runs,
      quotaPercent: Math.min(100, Math.round((quota / plan.runs) * 100)),
    },
    series,
    statusCounts,
    recentRuns,
    alerts,
    audit,
    failureBreakdown,
    healthScore: Math.max(0, Math.min(100, Math.round(successRate * 0.7 + (jobCount ? (activeJobCount / jobCount) * 100 : 100) * 0.3))),
    notifications,
  }
})
