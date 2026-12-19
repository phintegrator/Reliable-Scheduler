import { db } from '../../../utils/db'
import { requireWorkspace } from '../../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'member:read')
  return db.invitation.findMany({ where: { workspaceId: workspace.id }, orderBy: { createdAt: 'desc' } })
})
