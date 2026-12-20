import { db } from '../../../utils/db'
import { requireWorkspaceRoute } from '../../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspaceRoute(event, 'member:read')
  return db.invitation.findMany({
    where: { workspaceId: workspace.id },
    select: { id: true, email: true, role: true, acceptedAt: true, expiresAt: true, createdAt: true },
    orderBy: { createdAt: 'desc' },
  })
})
