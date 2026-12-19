import { db } from '../../utils/db'
import { requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'run:read')
  const id = getRouterParam(event, 'id')!
  const run = await db.run.findFirst({
    where: { id, workspaceId: workspace.id },
    include: {
      job: { select: { id: true, name: true, command: true, schedule: true } },
      deliveries: { include: { alertRule: { select: { id: true, name: true, channel: true } } }, orderBy: { createdAt: 'desc' } },
    },
  })
  if (!run) throw createError({ statusCode: 404, statusMessage: 'Run not found' })
  return run
})
