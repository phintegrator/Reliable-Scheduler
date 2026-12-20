import { db } from '../../utils/db'
import { requireAgent } from '../../utils/agent'
import { enforceRateLimit } from '../../utils/rate-limit'

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const MAX_INVENTORY_JOBS = 500

export default defineEventHandler(async event => {
  enforceRateLimit(event, 'agent:local-jobs', 300, 60_000)
  const key = await requireAgent(event)
  const body = await readBody(event)
  if (!uuid.test(body?.clientId || '') || !Array.isArray(body.jobs) || body.jobs.length > MAX_INVENTORY_JOBS || body.jobs.some((job: any) =>
    !uuid.test(job?.id || '') || typeof job.name !== 'string' || !job.name.trim() ||
    typeof job.enabled !== 'boolean' || typeof job.schedule !== 'string')) {
    throw createError({ statusCode: 400, statusMessage: 'Invalid local job inventory' })
  }
  const prefix = `local_${key.workspaceId}_${body.clientId}_`
  const host = String(body.host || 'Windows client').slice(0, 120)
  const now = new Date()
  const desired = body.jobs.map((job: any) => ({
    id: prefix + job.id,
    data: {
      name: job.name.trim().slice(0, 200),
      enabled: job.enabled,
      schedule: job.schedule.slice(0, 200),
      description: `Managed on ${host}`,
    },
  }))
  const ids = desired.map(job => job.id)

  await db.$transaction(async tx => {
    const existing = await tx.job.findMany({
      where: { workspaceId: key.workspaceId, id: { startsWith: prefix } },
      select: { id: true, name: true, enabled: true, schedule: true, description: true },
    })
    const existingById = new Map(existing.map(job => [job.id, job]))
    const unchanged = existing.length === desired.length && desired.every(job => {
      const current = existingById.get(job.id)
      return current && current.name === job.data.name && current.enabled === job.data.enabled &&
        current.schedule === job.data.schedule && current.description === job.data.description
    })

    if (!unchanged) {
      for (const job of desired) {
        await tx.job.upsert({
          where: { id: job.id },
          create: { id: job.id, workspaceId: key.workspaceId, command: 'ingested-run', ...job.data },
          update: job.data,
        })
      }
      await tx.job.updateMany({
        where: { workspaceId: key.workspaceId, id: { startsWith: prefix, notIn: ids } },
        data: { enabled: false, description: `Removed from ${host}` },
      })
    }

    await tx.apiKey.update({
      where: { id: key.id },
      data: { lastUsedAt: now, inventorySyncedAt: now, inventoryHost: host, inventoryJobCount: ids.length },
    })
  })
  return { accepted: true }
})
