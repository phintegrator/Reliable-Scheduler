import { db } from '../../utils/db'
import { requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'alert:read')
  const alerts = await db.alertRule.findMany({
    where: { workspaceId: workspace.id },
    include: { job: { select: { id: true, name: true } }, _count: { select: { deliveries: true } } },
    orderBy: { createdAt: 'desc' },
  })
  return alerts
})
