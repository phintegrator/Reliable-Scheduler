import { db } from '../../../utils/db'
import { audit, requireWorkspace } from '../../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'run:create')
  const id = getRouterParam(event, 'id')!
  const job = await db.job.findFirst({ where: { id, workspaceId: workspace.id } })
  if (!job) throw createError({ statusCode: 404, statusMessage: 'Job not found' })

  if (job.command === 'ingested-run') throw createError({ statusCode: 400, statusMessage: 'This job is managed by an external scheduler' })
  const run = await db.run.create({
    data: {
      jobId: job.id,
      workspaceId: workspace.id,
      scheduledAt: new Date(),
      status: 'QUEUED',
      attempts: 0,
      trigger: 'MANUAL',
    },
  })
  await audit(event, workspace.id, 'run.trigger', job.name, { runId: run.id })

  return { ...run, jobName: job.name }
})
