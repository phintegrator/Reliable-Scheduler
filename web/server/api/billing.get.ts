import { PLANS, type PlanId } from '../../shared/constants'
import { db } from '../utils/db'
import { requireWorkspace } from '../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace, role } = await requireWorkspace(event, 'billing:read')
  const month = new Date().toISOString().slice(0, 7)
  const [usage, subscription, invoices, runs, failures] = await Promise.all([
    db.usageRecord.findUnique({ where: { workspaceId_month: { workspaceId: workspace.id, month } } }),
    db.subscription.findUnique({ where: { workspaceId: workspace.id } }),
    db.invoice.findMany({ where: { workspaceId: workspace.id }, orderBy: { issuedAt: 'desc' }, take: 12 }),
    db.run.count({ where: { workspaceId: workspace.id, createdAt: { gte: new Date(new Date().getFullYear(), new Date().getMonth(), 1) } } }),
    db.run.count({ where: { workspaceId: workspace.id, status: { in: ['FAILED', 'TIMEOUT'] }, createdAt: { gte: new Date(new Date().getFullYear(), new Date().getMonth(), 1) } } }),
  ])
  const plan = PLANS[workspace.plan as PlanId] || PLANS.FREE
  const seats = await db.membership.count({ where: { workspaceId: workspace.id } })
  const overage = Math.max(0, runs - plan.runs)
  return {
    plan,
    currentPlanId: workspace.plan,
    role,
    subscription,
    usage: { ...usage, runs, failures, overage, percent: Math.min(100, Math.round((runs / plan.runs) * 100)) },
    seats: { used: seats, limit: plan.seats },
    invoices,
    projections: {
      overageCost: Math.round(overage * 0.002 * 100) / 100,
      seatCost: Math.max(0, seats - plan.seats) * 5,
    },
  }
})
