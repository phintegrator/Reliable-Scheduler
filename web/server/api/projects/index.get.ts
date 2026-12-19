import { PLANS, type PlanId } from '../../../shared/constants'
import { db } from '../../utils/db'
import { requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event)
  return db.project.findMany({
    where: { workspaceId: workspace.id },
    include: { _count: { select: { jobs: true } } },
    orderBy: { createdAt: 'asc' },
  })
})
