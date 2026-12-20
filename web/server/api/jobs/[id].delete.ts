import { db } from '../../utils/db'
import { audit, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'job:delete')
  const id = getRouterParam(event, 'id')!
  const job = await db.job.findFirst({ where: { id, workspaceId: workspace.id } })
  if (!job) throw createError({ statusCode: 404, statusMessage: 'Job not found' })
  if (job.id.startsWith('local_' + workspace.id + '_')) throw createError({ statusCode: 400, statusMessage: 'This job is managed by the Rust client' })
  await db.job.delete({ where: { id } })
  await audit(event, workspace.id, 'job.delete', job.name)
  return { ok: true }
})
