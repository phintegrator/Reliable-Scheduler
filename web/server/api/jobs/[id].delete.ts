import { db } from '../../utils/db'
import { audit, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'job:delete')
  const id = getRouterParam(event, 'id')!
  const job = await db.job.findFirst({ where: { id, workspaceId: workspace.id } })
  if (!job) throw createError({ statusCode: 404, statusMessage: 'Job not found' })
  await db.job.delete({ where: { id } })
  await audit(event, workspace.id, 'job.delete', job.name)
  return { ok: true }
})
