import { db } from '../../utils/db'
import { audit, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'job:delete')
  const id = getRouterParam(event, 'id')!
  const project = await db.project.findFirst({ where: { id, workspaceId: workspace.id } })
  if (!project) throw createError({ statusCode: 404, statusMessage: 'Project not found' })
  await db.project.delete({ where: { id } })
  await audit(event, workspace.id, 'project.delete', project.name)
  return { ok: true }
})
