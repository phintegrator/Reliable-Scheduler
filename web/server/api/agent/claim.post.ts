import { Cron } from 'croner'
import { db } from '../../utils/db'
import { requireAgent } from '../../utils/agent'
import { enforceRateLimit } from '../../utils/rate-limit'
import { recordRunAlertsBatch } from '../../utils/run-alerts'

export default defineEventHandler(async (event) => {
  enforceRateLimit(event, 'agent:claim', 300, 60_000)
  const key = await requireAgent(event)
  const now = new Date()
  const workspaceId = key.workspaceId
  return db.$transaction(async tx => {
    await tx.apiKey.update({ where: { id: key.id }, data: { lastUsedAt: now } })

    // A claim by any agent in the workspace reconciles leases that expired while
    // the original agent was offline. Interrupted runs are metered, notified and
    // alert-evaluated like other failed outcomes.
    const expired = await tx.run.findMany({
      where: { workspaceId, status: 'RUNNING', leaseUntil: { lt: now } },
      include: { job: { select: { name: true } } },
    })
    if (expired.length) {
      const interrupted = []
      for (const run of expired) {
        const updated = await tx.run.update({
          where: { id: run.id },
          data: {
            status: 'INTERRUPTED',
            finishedAt: now,
            leaseUntil: null,
            stderr: 'Agent lease expired before completion',
            attempts: Math.max(run.attempts, 1),
          },
        })
        interrupted.push({ run: updated, jobName: run.job.name })
      }
      await recordRunAlertsBatch(tx, interrupted)
    }

    const jobs = await tx.job.findMany({ where: { workspaceId, enabled: true, command: { not: 'ingested-run' } } })
    for (const job of jobs) {
      const cursor = job.scheduleCursor || job.updatedAt
      let cron: Cron
      try { cron = new Cron(job.schedule, { timezone: job.timezone }) } catch { continue }
      const latest = cron.previousRuns(1, new Date(now.getTime() + 1))[0]
      if (!latest || latest <= cursor) continue
      const slots: Date[] = []
      if (job.catchUpPolicy !== 'RUN_ONCE') {
        let next = cron.nextRun(cursor)
        while (next && next <= now && slots.length < 100) {
          slots.push(next)
          next = cron.nextRun(next)
        }
      } else slots.push(latest)
      for (const scheduledAt of slots) {
        const slotKey = `${job.id}:${scheduledAt.toISOString()}`
        const exists = await tx.run.findUnique({ where: { slotKey }, select: { id: true } })
        if (exists) continue
        const missed = now.getTime() - scheduledAt.getTime() >= 60000
        const skipped = missed && job.catchUpPolicy === 'SKIP'
        await tx.run.create({ data: {
          workspaceId, jobId: job.id, slotKey, scheduledAt,
          status: skipped ? 'SKIPPED' : 'QUEUED',
          attempts: 0,
          trigger: missed ? 'CATCH_UP' : 'SCHEDULED',
          finishedAt: skipped ? now : null,
        } })
      }
      await tx.job.update({ where: { id: job.id }, data: { scheduleCursor: slots.at(-1) } })
    }

    const run = await tx.run.findFirst({
      where: {
        workspaceId, status: 'QUEUED',
        job: { command: { not: 'ingested-run' }, runs: { none: { status: 'RUNNING', agentKeyId: { not: null } } } },
        OR: [{ trigger: 'MANUAL' }, { job: { enabled: true } }],
      },
      orderBy: { scheduledAt: 'asc' }, include: { job: true },
    })
    if (!run) return { run: null }
    const leaseMs = ((run.job.retries + 1) * (run.job.timeoutSec + 30) + run.job.retries * run.job.retryDelaySec + 120) * 1000
    const leaseUntil = new Date(now.getTime() + leaseMs)
    const claimed = await tx.run.updateMany({
      where: { id: run.id, status: 'QUEUED' },
      data: {
        status: 'RUNNING',
        startedAt: now,
        agentKeyId: key.id,
        leaseUntil,
        attempts: { increment: 1 },
      },
    })
    return {
      run: claimed.count
        ? { ...run, status: 'RUNNING', startedAt: now, agentKeyId: key.id, leaseUntil, attempts: run.attempts + 1 }
        : null,
    }
  }, { timeout: 20_000, maxWait: 5_000 })
})
