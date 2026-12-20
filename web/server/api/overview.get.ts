import { PLANS, type PlanId } from '../../shared/constants'
import { db } from '../utils/db'
import { getUser, requireWorkspace } from '../utils/auth'
import { getMonthlyUsage } from '../utils/usage'

const FAILED = ['FAILED', 'TIMEOUT', 'INTERRUPTED']

export default defineEventHandler(async (event) => {
  const { workspace, role } = await requireWorkspace(event)
  const user = await getUser(event)
  const now = new Date()
  const usage = await getMonthlyUsage(workspace.id, now)

  // Last 14 UTC calendar days; grouped in SQL so dashboard cost is bounded.
  const todayStart = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate()))
  const dayStarts = Array.from({ length: 14 }, (_, i) => new Date(todayStart.getTime() - (13 - i) * 86400000))
  const dailyRequests = dayStarts.map(start => db.run.groupBy({
    by: ['status'],
    where: {
      workspaceId: workspace.id,
      scheduledAt: { gte: start, lt: new Date(start.getTime() + 86400000) },
    },
    _count: { _all: true, durationMs: true },
    _sum: { durationMs: true },
  }))

  const [jobCount, activeJobCount, projectCount, memberCount, statusGroups, recentRuns, alerts, audit, topFailing, notifications, dailyGroups] = await Promise.all([
    db.job.count({ where: { workspaceId: workspace.id } }),
    db.job.count({ where: { workspaceId: workspace.id, enabled: true } }),
    db.project.count({ where: { workspaceId: workspace.id } }),
    db.membership.count({ where: { workspaceId: workspace.id } }),
    db.run.groupBy({
      by: ['status'],
      where: { workspaceId: workspace.id, createdAt: { gte: usage.start, lt: usage.end } },
      _count: { _all: true },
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
      where: { workspaceId: workspace.id, status: { in: FAILED }, createdAt: { gte: usage.start, lt: usage.end } },
      _count: { _all: true },
    }),
    user ? db.notification.count({ where: { userId: user.id, read: false } }) : Promise.resolve(0),
    Promise.all(dailyRequests),
  ])

  const statusCounts: Record<string, number> = {}
  for (const group of statusGroups) statusCounts[group.status] = group._count._all
  const success = statusCounts.SUCCESS || 0
  const failed = FAILED.reduce((sum, status) => sum + (statusCounts[status] || 0), 0)
  const monthRuns = usage.runs
  const successRate = monthRuns ? Math.round((success / monthRuns) * 1000) / 10 : null

  let durationSum = 0
  let durationCount = 0
  const series = dayStarts.map((start, index) => {
    const groups = dailyGroups[index] || []
    let total = 0
    let successCount = 0
    let failedCount = 0
    let durationMs = 0
    for (const group of groups) {
      const count = group._count._all
      total += count
      if (group.status === 'SUCCESS') successCount += count
      if (FAILED.includes(group.status)) failedCount += count
      durationMs += group._sum.durationMs ?? 0
      durationSum += group._sum.durationMs ?? 0
      durationCount += group._count.durationMs ?? 0
    }
    return {
      date: start.toISOString().slice(0, 10),
      label: start.toLocaleDateString('en-US', { month: 'short', day: 'numeric', timeZone: 'UTC' }),
      total,
      success: successCount,
      failed: failedCount,
      durationMs,
    }
  })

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
  const agentKeys = await db.apiKey.findMany({ where: { workspaceId: workspace.id, scopes: 'agent:execute', revokedAt: null }, select: { id: true, name: true, lastUsedAt: true, inventorySyncedAt: true, inventoryHost: true, inventoryJobCount: true } })
  const agents = agentKeys.map(key => ({ ...key, connected: !!key.lastUsedAt && now.getTime() - key.lastUsedAt.getTime() < 60000 }))
  return {
    agents,
    workspace: { id: workspace.id, name: workspace.name, plan: workspace.plan, role },
    kpis: {
      jobs: jobCount,
      activeJobs: activeJobCount,
      projects: projectCount,
      members: memberCount,
      plan: workspace.plan,
      runsThisMonth: monthRuns,
      successRate,
      failedRuns: failed,
      avgDurationMs: durationCount ? Math.round(durationSum / durationCount) : 0,
      alerts: alerts.length,
      quota: usage.runs,
      quotaLimit: plan.runs,
      quotaPercent: Math.min(100, Math.round((usage.runs / plan.runs) * 100)),
    },
    series,
    statusCounts,
    recentRuns,
    alerts,
    audit,
    failureBreakdown,
    healthScore: successRate === null ? null : Math.max(0, Math.min(100, Math.round(successRate * 0.7 + (jobCount ? (activeJobCount / jobCount) * 100 : 100) * 0.3))),
    notifications,
  }
})
