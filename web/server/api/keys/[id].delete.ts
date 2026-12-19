import { db } from '../../utils/db'
import { audit, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'key:delete')
  const id = getRouterParam(event, 'id')!
  const key = await db.apiKey.findFirst({ where: { id, workspaceId: workspace.id } })
  if (!key) throw createError({ statusCode: 404, statusMessage: 'API key not found' })
  await db.apiKey.update({ where: { id }, data: { revokedAt: new Date() } })
  await audit(event, workspace.id, 'apikey.revoke', key.name)
  return { ok: true }
})
