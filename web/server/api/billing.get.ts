import { PLANS, type PlanId } from '../../shared/constants'
import { db } from '../utils/db'
import { requireWorkspace } from '../utils/auth'
import { getMonthlyUsage } from '../utils/usage'

export default defineEventHandler(async (event) => {
  const { workspace, role } = await requireWorkspace(event, 'billing:read')
  const now = new Date()
  const [usage, subscription, invoices, memberCount] = await Promise.all([
    getMonthlyUsage(workspace.id, now),
    db.subscription.findUnique({ where: { workspaceId: workspace.id } }),
    db.invoice.findMany({ where: { workspaceId: workspace.id }, orderBy: { issuedAt: 'desc' }, take: 12 }),
    db.membership.count({ where: { workspaceId: workspace.id } }),
  ])

  const plan = PLANS[workspace.plan as PlanId] || PLANS.FREE
  const runs = usage.runs
  const failures = usage.failures
  const overage = Math.max(0, runs - plan.runs)
  const seatsUsed = memberCount
  return {
    plan,
    currentPlanId: workspace.plan,
    role,
    subscription,
    usage: {
      month: usage.month,
      runs,
      failures,
      computeMs: usage.computeMs,
      overage,
      percent: Math.min(100, Math.round((runs / plan.runs) * 100)),
    },
    seats: { used: seatsUsed, limit: plan.seats },
    invoices,
    projections: {
      overageCost: Math.round(overage * 0.002 * 100) / 100,
      seatCost: Math.max(0, seatsUsed - plan.seats) * 5,
    },
  }
})
