import { db } from '../../utils/db'
import { audit, getUser, requireBody, requireWorkspaceRoute } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspaceRoute(event, 'workspace:update')
  const user = await getUser(event)!
  const body = requireBody(await readBody(event)) as { name?: string; description?: string }
  const name = String(body.name || '').trim()
  if (name.length < 2) throw createError({ statusCode: 400, statusMessage: 'Workspace name is required' })
  const updated = await db.workspace.update({
    where: { id: workspace.id },
    data: { name, description: body.description ? String(body.description) : null },
  })
  await db.user.update({ where: { id: user.id }, data: { name: user.name } }).catch(() => {})
  await audit(event, workspace.id, 'workspace.update', name)
  return updated
})
