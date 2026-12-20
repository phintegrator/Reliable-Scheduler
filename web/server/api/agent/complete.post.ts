import { recordRunAlerts } from '../../utils/run-alerts'
import { db } from '../../utils/db'
import { requireAgent } from '../../utils/agent'
import { enforceRateLimit } from '../../utils/rate-limit'

const INT32_MAX = 2_147_483_647

export default defineEventHandler(async event => {
  enforceRateLimit(event, 'agent:complete', 300, 60_000)
  const key = await requireAgent(event)
  const body = await readBody(event)
  if (!body || typeof body.id !== 'string' || !['SUCCESS', 'FAILED', 'TIMEOUT', 'INTERRUPTED'].includes(body.status)
      || !Number.isInteger(body.attempts) || body.attempts < (body.status === 'INTERRUPTED' ? 0 : 1) || body.attempts > 100_000
      || !Number.isInteger(body.durationMs) || body.durationMs < 0 || body.durationMs > INT32_MAX) {
    throw createError({ statusCode: 400, statusMessage: 'Invalid run result' })
  }
  const run = await db.run.findFirst({ where: { id: body.id, workspaceId: key.workspaceId, agentKeyId: key.id } })
  if (!run) throw createError({ statusCode: 404, statusMessage: 'Run not found' })
  if (run.status !== 'RUNNING') return { status: run.status }
  const now = new Date()
  return db.$transaction(async tx => {
    const result = await tx.run.updateMany({
      where: { id: run.id, status: 'RUNNING' },
      data: {
        status: body.status, finishedAt: now, leaseUntil: null,
        attempts: body.attempts, durationMs: body.durationMs,
        exitCode: Number.isInteger(body.exitCode) && body.exitCode >= -INT32_MAX && body.exitCode <= INT32_MAX ? body.exitCode : null,
        stdout: String(body.stdout || '').slice(0, 20000),
        stderr: String(body.stderr || '').slice(0, 20000),
        host: String(body.host || '').slice(0, 120),
      },
    })
    if (!result.count) {
      const existing = await tx.run.findFirst({ where: { id: run.id, workspaceId: key.workspaceId, agentKeyId: key.id } })
      if (!existing) throw createError({ statusCode: 404, statusMessage: 'Run not found' })
      return { status: existing.status }
    }
    const month = now.toISOString().slice(0, 7)
    await tx.usageRecord.upsert({
      where: { workspaceId_month: { workspaceId: key.workspaceId, month } },
      create: { workspaceId: key.workspaceId, month, runs: 1, computeMs: body.durationMs },
      update: { runs: { increment: 1 }, computeMs: { increment: body.durationMs } },
    })
    const completed = await tx.run.findUniqueOrThrow({ where: { id: run.id }, include: { job: { select: { name: true } } } })
    await recordRunAlerts(tx, completed, completed.job.name)
    return { status: completed.status }
  })
})
