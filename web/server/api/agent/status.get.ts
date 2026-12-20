import { requireAgent } from '../../utils/agent'
import { db } from '../../utils/db'

export default defineEventHandler(async event => {
  const key = await requireAgent(event)
  const workspace = await db.workspace.findUniqueOrThrow({ where: { id: key.workspaceId }, select: { name: true } })
  return { workspaceId: key.workspaceId, workspaceName: workspace.name, keyId: key.id, name: key.name, scope: 'agent:execute' }
})
