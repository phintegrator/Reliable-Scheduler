import { db } from '../../utils/db'
import { requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'key:read')
  return db.apiKey.findMany({
    where: { workspaceId: workspace.id },
    omit: { hashedKey: true },
    include: { createdBy: { select: { name: true, email: true } } },
    orderBy: { createdAt: 'desc' },
  })
})
