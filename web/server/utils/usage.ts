import { db } from './db'

export function utcMonthWindow(now = new Date()) {
  const start = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 1))
  const end = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + 1, 1))
  return { start, end, month: start.toISOString().slice(0, 7) }
}

/**
 * Single source of truth for monthly run usage: all Run rows created in the UTC
 * calendar month. Every surface (dashboard, billing, quotas) must use this helper.
 */
export async function getMonthlyUsage(workspaceId: string, now = new Date()) {
  const { start, end, month } = utcMonthWindow(now)
  const where = { workspaceId, createdAt: { gte: start, lt: end } }
  const [agg, failures] = await Promise.all([
    db.run.aggregate({
      where,
      _count: { _all: true },
      _sum: { durationMs: true },
    }),
    db.run.count({ where: { ...where, status: { in: ['FAILED', 'TIMEOUT', 'INTERRUPTED'] } } }),
  ])
  return {
    month,
    start,
    end,
    runs: agg._count._all,
    failures,
    computeMs: agg._sum.durationMs ?? 0,
  }
}
