import { recordRunAlerts } from '../utils/run-alerts'
import { createHash } from 'node:crypto'
import { getHeader } from 'h3'
import { db } from '../utils/db'

type IncomingRun = {
  jobName?: string
  jobId?: string
  status?: string
  trigger?: string
  scheduledAt?: string
  startedAt?: string
  finishedAt?: string
  exitCode?: number
  durationMs?: number
  attempts?: number
  stdout?: string
  stderr?: string
  host?: string
}

const VALID = ['SUCCESS', 'FAILED', 'TIMEOUT', 'SKIPPED', 'INTERRUPTED', 'RUNNING']

export default defineEventHandler(async (event) => {
  const raw = getHeader(event, 'x-api-key') || ''
  if (!raw.startsWith('cd_live_')) throw createError({ statusCode: 401, statusMessage: 'Missing or invalid API key' })
  const hashedKey = createHash('sha256').update(raw).digest('hex')
  const apiKey = await db.apiKey.findUnique({ where: { hashedKey }, include: { workspace: true } })
  if (!apiKey || apiKey.revokedAt) throw createError({ statusCode: 401, statusMessage: 'API key is revoked or unknown' })
  if (!apiKey.scopes.split(',').includes('runs:write') && !apiKey.scopes.split(',').includes('*')) {
    throw createError({ statusCode: 403, statusMessage: 'Key lacks runs:write scope' })
  }

  const body = await readBody(event) as { runs?: IncomingRun[] } & IncomingRun
  const payload = Array.isArray(body?.runs) ? body.runs : [body as IncomingRun]
  if (!payload.length || payload.length > 500) throw createError({ statusCode: 400, statusMessage: 'Provide between 1 and 500 runs' })

  const accepted: string[] = []
  const rejected: { index: number; reason: string }[] = []
  const workspaceId = apiKey.workspace.id
  const month = new Date().toISOString().slice(0, 7)

  for (let i = 0; i < payload.length; i++) {
    const item = payload[i]!
    if (!item || typeof item !== 'object') { rejected.push({ index: i, reason: 'Invalid run' }); continue }
    const name = String(item.jobName || 'Unnamed job').trim()
    if (!item.jobId && item.jobName === undefined) { rejected.push({ index: i, reason: 'jobName is required' }); continue }
    if (!VALID.includes(String(item.status))) { rejected.push({ index: i, reason: 'Valid status is required' }); continue }
    const status = String(item.status)

    let job = item.jobId ? await db.job.findFirst({ where: { id: String(item.jobId), workspaceId } }) : null
    if (item.jobId && !job) { rejected.push({ index: i, reason: 'Job not found in workspace' }); continue }
    if (!job) {
      job = await db.job.findFirst({ where: { name, workspaceId } })
        || await db.job.create({ data: { name, command: 'ingested-run', workspaceId, enabled: false } })
    }

    const run = await db.run.create({
      data: {
        jobId: job.id,
        workspaceId,
        status,
        trigger: item.trigger && ['SCHEDULED', 'MANUAL', 'RETRY', 'CATCH_UP'].includes(item.trigger) ? item.trigger : 'SCHEDULED',
        scheduledAt: item.scheduledAt ? new Date(item.scheduledAt) : new Date(),
        startedAt: item.startedAt ? new Date(item.startedAt) : new Date(),
        finishedAt: item.finishedAt ? new Date(item.finishedAt) : (status === 'RUNNING' ? null : new Date()),
        exitCode: item.exitCode ?? null,
        durationMs: item.durationMs ?? null,
        attempts: Math.max(1, Number(item.attempts) || 1),
        stdout: item.stdout ? String(item.stdout).slice(0, 20000) : null,
        stderr: item.stderr ? String(item.stderr).slice(0, 20000) : null,
        host: item.host ? String(item.host).slice(0, 120) : 'ingest-api',
      },
    })
    accepted.push(run.id)

    await recordRunAlerts(db, run, job.name)
  }

  await db.apiKey.update({ where: { id: apiKey.id }, data: { lastUsedAt: new Date() } })
  await db.usageRecord.upsert({
    where: { workspaceId_month: { workspaceId, month } },
    create: { workspaceId, month, runs: accepted.length },
    update: { runs: { increment: accepted.length } },
  })

  return { accepted: accepted.length, rejected, ids: accepted, workspaceId }
})
