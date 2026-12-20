import { recordRunAlerts } from '../../utils/run-alerts'
import { db } from '../../utils/db'
import { requireAgent } from '../../utils/agent'
import { enforceRateLimit } from '../../utils/rate-limit'

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const date = (value: unknown) => typeof value === 'number' && Number.isSafeInteger(value) && Math.abs(value) <= 8640000000000 ? new Date(value * 1000) : null

export default defineEventHandler(async event => {
  enforceRateLimit(event, 'agent:local-report', 600, 60_000)
  const key = await requireAgent(event)
  const body = await readBody(event)
  const run = body?.run
  const scheduledAt = date(run?.scheduledAt)
  const startedAt = date(run?.startedAt)
  const finishedAt = date(run?.finishedAt)
  if (!run || !uuid.test(body.clientId || '') || !uuid.test(run.id || '') || !uuid.test(run.jobId || '') || !scheduledAt || !finishedAt || !['SUCCESS', 'FAILED', 'TIMEOUT', 'INTERRUPTED', 'SKIPPED'].includes(run.status) || !Number.isInteger(run.attempts) || run.attempts < 0 || run.attempts > 2147483647 || typeof run.jobName !== 'string' || !run.jobName.trim()) {
    throw createError({ statusCode: 400, statusMessage: 'Invalid local run report' })
  }
  const prefix = `local_${key.workspaceId}_${body.clientId}_`
  const id = prefix + run.id
  const jobId = prefix + run.jobId
  const host = String(body.host || '').slice(0, 120)
  const durationMs = startedAt ? Math.min(2147483647, Math.max(0, finishedAt.getTime() - startedAt.getTime())) : 0
  return db.$transaction(async tx => {
    if (await tx.run.findUnique({ where: { id } })) return { accepted: true, runId: run.id }
    const name = run.jobName.slice(0, 200)
    await tx.job.upsert({ where: { id: jobId }, create: { id: jobId, name, workspaceId: key.workspaceId, command: 'ingested-run', enabled: false, schedule: 'Schedule unavailable', description: `Managed by Rust client ${host}` }, update: {} })
    const completed = await tx.run.create({ data: { id, jobId, workspaceId: key.workspaceId, agentKeyId: key.id, scheduledAt, startedAt, finishedAt, status: run.status, trigger: String(run.trigger || 'SCHEDULED').slice(0, 20), attempts: run.attempts, durationMs, exitCode: Number.isInteger(run.exitCode) && Math.abs(run.exitCode) <= 2147483647 ? run.exitCode : null, stdout: String(run.stdout || '').slice(0, 20000), stderr: String(run.stderr || run.detail || '').slice(0, 20000), host } })
    const month = finishedAt.toISOString().slice(0, 7)
    await tx.usageRecord.upsert({ where: { workspaceId_month: { workspaceId: key.workspaceId, month } }, create: { workspaceId: key.workspaceId, month, runs: 1, computeMs: durationMs }, update: { runs: { increment: 1 }, computeMs: { increment: durationMs } } })
    await recordRunAlerts(tx, completed, name)
    return { accepted: true, runId: run.id }
  })
})
