import { createHash } from 'node:crypto'
import { getHeader } from 'h3'
import { db } from '../utils/db'
import { enforceRateLimit } from '../utils/rate-limit'
import { recordRunAlertsBatch } from '../utils/run-alerts'

const STATUSES = ['SUCCESS', 'FAILED', 'TIMEOUT', 'SKIPPED', 'INTERRUPTED', 'RUNNING']
const TRIGGERS = ['SCHEDULED', 'MANUAL', 'RETRY', 'CATCH_UP']
const INT32_MAX = 2_147_483_647

type PreparedRun = {
  index: number
  jobId: string | null
  jobName: string | null
  status: string
  trigger: string
  scheduledAt: Date
  startedAt: Date
  finishedAt: Date | null
  exitCode: number | null
  durationMs: number | null
  attempts: number
  stdout: string | null
  stderr: string | null
  host: string
}

function parseDate(value: unknown, fallback: Date): Date | null {
  if (value === undefined || value === null || value === '') return fallback
  if (typeof value !== 'string' && typeof value !== 'number') return null
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? null : parsed
}

function normalizeItem(item: any, index: number, now: Date): { prepared?: PreparedRun; reason?: string } {
  if (!item || typeof item !== 'object' || Array.isArray(item)) return { reason: 'Invalid run object' }
  const jobId = item.jobId === undefined || item.jobId === null || item.jobId === '' ? null : String(item.jobId).trim() || null
  const jobName = item.jobName === undefined || item.jobName === null ? null : String(item.jobName).trim()
  if (!jobId && !jobName) return { reason: 'jobName or jobId is required' }
  if (!STATUSES.includes(item.status)) return { reason: 'status must be one of ' + STATUSES.join(', ') }
  const status = String(item.status)
  const trigger = item.trigger === undefined || item.trigger === null ? 'SCHEDULED' : String(item.trigger)
  if (!TRIGGERS.includes(trigger)) return { reason: 'trigger must be one of ' + TRIGGERS.join(', ') }

  const scheduledAt = parseDate(item.scheduledAt, now)
  const startedAt = parseDate(item.startedAt, now)
  const finishedAt = status === 'RUNNING' ? null : parseDate(item.finishedAt, now)
  if (!scheduledAt) return { reason: 'scheduledAt is not a valid timestamp' }
  if (!startedAt) return { reason: 'startedAt is not a valid timestamp' }
  if (status !== 'RUNNING' && !finishedAt) return { reason: 'finishedAt is not a valid timestamp' }

  let exitCode: number | null = null
  if (item.exitCode !== undefined && item.exitCode !== null) {
    if (!Number.isInteger(item.exitCode) || Math.abs(item.exitCode) > INT32_MAX) return { reason: 'exitCode must be a 32-bit integer' }
    exitCode = item.exitCode
  }
  let durationMs: number | null = null
  if (item.durationMs !== undefined && item.durationMs !== null) {
    if (!Number.isInteger(item.durationMs) || item.durationMs < 0 || item.durationMs > INT32_MAX) {
      return { reason: 'durationMs must be a nonnegative 32-bit integer' }
    }
    durationMs = item.durationMs
  }
  let attempts = 1
  if (item.attempts !== undefined && item.attempts !== null) {
    if (!Number.isInteger(item.attempts) || item.attempts < 1 || item.attempts > 100_000) return { reason: 'attempts must be a positive integer' }
    attempts = item.attempts
  }
  if (item.stdout !== undefined && item.stdout !== null && typeof item.stdout !== 'string') return { reason: 'stdout must be a string' }
  if (item.stderr !== undefined && item.stderr !== null && typeof item.stderr !== 'string') return { reason: 'stderr must be a string' }
  if (item.host !== undefined && item.host !== null && typeof item.host !== 'string') return { reason: 'host must be a string' }

  return {
    prepared: {
      index, jobId: jobId || null, jobName: jobName ? jobName.slice(0, 200) : null,
      status, trigger, scheduledAt, startedAt, finishedAt, exitCode, durationMs, attempts,
      stdout: item.stdout ? item.stdout.slice(0, 20000) : null,
      stderr: item.stderr ? item.stderr.slice(0, 20000) : null,
      host: item.host ? item.host.slice(0, 120) : 'ingest-api',
    },
  }
}

export default defineEventHandler(async (event) => {
  const raw = getHeader(event, 'x-api-key') || ''
  if (!raw.startsWith('cd_live_')) throw createError({ statusCode: 401, statusMessage: 'Missing or invalid API key' })
  const hashedKey = createHash('sha256').update(raw).digest('hex')
  const apiKey = await db.apiKey.findUnique({ where: { hashedKey }, include: { workspace: true } })
  if (!apiKey || apiKey.revokedAt) throw createError({ statusCode: 401, statusMessage: 'API key is revoked or unknown' })
  if (!apiKey.scopes.split(',').includes('runs:write') && !apiKey.scopes.split(',').includes('*')) {
    throw createError({ statusCode: 403, statusMessage: 'Key lacks runs:write scope' })
  }
  enforceRateLimit(event, 'ingest', 120, 60_000, apiKey.id)

  const body = await readBody(event).catch(() => null) as any
  if (!body || typeof body !== 'object' || Array.isArray(body)) throw createError({ statusCode: 400, statusMessage: 'Request body must be a JSON object' })
  if ('runs' in body && !Array.isArray(body.runs)) throw createError({ statusCode: 400, statusMessage: 'runs must be an array' })
  const payload = Array.isArray(body.runs) ? body.runs : [body]
  if (!payload.length || payload.length > 500) throw createError({ statusCode: 400, statusMessage: 'Provide between 1 and 500 runs' })

  const workspaceId = apiKey.workspace.id
  const now = new Date()
  const rejected: { index: number; reason: string }[] = []
  const candidates: PreparedRun[] = []
  for (let i = 0; i < payload.length; i++) {
    const result = normalizeItem(payload[i], i, now)
    if (result.reason) rejected.push({ index: i, reason: result.reason })
    else candidates.push(result.prepared!)
  }

  const jobIds = [...new Set(candidates.map(run => run.jobId).filter((id): id is string => Boolean(id)))]
  const jobNames = [...new Set(candidates.filter(run => !run.jobId && run.jobName).map(run => run.jobName!))]
  const [jobsById, jobsByName] = await Promise.all([
    jobIds.length ? db.job.findMany({ where: { workspaceId, id: { in: jobIds } } }) : Promise.resolve([]),
    jobNames.length ? db.job.findMany({ where: { workspaceId, name: { in: jobNames } }, orderBy: { createdAt: 'asc' } }) : Promise.resolve([]),
  ])
  const jobMap = new Map(jobsById.map(job => [job.id, job]))
  const jobNameMap = new Map<string, typeof jobsById[number]>()
  for (const job of jobsByName) if (!jobNameMap.has(job.name)) jobNameMap.set(job.name, job)

  const prepared: PreparedRun[] = []
  for (const candidate of candidates) {
    if (candidate.jobId && !jobMap.has(candidate.jobId)) {
      rejected.push({ index: candidate.index, reason: 'Job not found in workspace' })
    } else {
      prepared.push(candidate)
    }
  }

  const acceptedIds: string[] = []
  if (prepared.length) {
    await db.$transaction(async (tx) => {
      const created: { run: any; jobName: string }[] = []
      for (const run of prepared) {
        let job = run.jobId ? jobMap.get(run.jobId) : (run.jobName ? jobNameMap.get(run.jobName) : undefined)
        if (!job) {
          if (!run.jobName) {
            rejected.push({ index: run.index, reason: 'Job not found in workspace' })
            continue
          }
          job = await tx.job.create({
            data: { name: run.jobName, command: 'ingested-run', workspaceId, enabled: false },
          })
          jobMap.set(job.id, job)
          jobNameMap.set(job.name, job)
        }
        const createdRun = await tx.run.create({
          data: {
            jobId: job.id,
            workspaceId,
            status: run.status,
            trigger: run.trigger,
            scheduledAt: run.scheduledAt,
            startedAt: run.startedAt,
            finishedAt: run.finishedAt,
            exitCode: run.exitCode,
            durationMs: run.durationMs,
            attempts: run.attempts,
            stdout: run.stdout,
            stderr: run.stderr,
            host: run.host,
          },
        })
        acceptedIds.push(createdRun.id)
        created.push({ run: createdRun, jobName: job.name })
      }
      await recordRunAlertsBatch(tx, created)
      await tx.apiKey.update({ where: { id: apiKey.id }, data: { lastUsedAt: new Date() } })
      if (acceptedIds.length) {
        const month = now.toISOString().slice(0, 7)
        await tx.usageRecord.upsert({
          where: { workspaceId_month: { workspaceId, month } },
          create: { workspaceId, month, runs: acceptedIds.length },
          update: { runs: { increment: acceptedIds.length } },
        })
      }
    }, { timeout: 30_000, maxWait: 5_000 })
  } else {
    await db.apiKey.update({ where: { id: apiKey.id }, data: { lastUsedAt: new Date() } })
  }

  rejected.sort((a, b) => a.index - b.index)
  return { accepted: acceptedIds.length, rejected, ids: acceptedIds, workspaceId }
})
