import { requireAgent } from '../../utils/agent'

export default defineEventHandler(async event => {
  const key = await requireAgent(event)
  return { workspaceId: key.workspaceId, keyId: key.id, name: key.name, scope: 'agent:execute' }
})
