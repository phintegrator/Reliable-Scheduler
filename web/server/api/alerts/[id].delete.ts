import { db } from '../../utils/db'
import { audit, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'alert:delete')
  const id = getRouterParam(event, 'id')!
  const alert = await db.alertRule.findFirst({ where: { id, workspaceId: workspace.id } })
  if (!alert) throw createError({ statusCode: 404, statusMessage: 'Alert rule not found' })
  await db.alertRule.delete({ where: { id } })
  await audit(event, workspace.id, 'alert.delete', alert.name)
  return { ok: true }
})
