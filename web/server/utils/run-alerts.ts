import type { Prisma, Run } from '@prisma/client'

export type AlertRunEntry = { run: Run; jobName: string }

const FAILED_OUTCOMES = ['FAILED', 'TIMEOUT', 'INTERRUPTED']
const TERMINAL_OUTCOMES = ['SUCCESS', 'FAILED', 'TIMEOUT', 'SKIPPED', 'INTERRUPTED']

function matchingFailureStatuses(ruleType: string) {
  return ruleType === 'JOB_TIMEOUT' ? ['TIMEOUT'] : FAILED_OUTCOMES
}

/**
 * Records in-app notifications and matching alert deliveries for one or more
 * completed runs. Memberships and rules are loaded once per workspace, so a
 * batch of ingested failures does not trigger per-run membership queries.
 */
export async function recordRunAlertsBatch(tx: Prisma.TransactionClient, entries: AlertRunEntry[]) {
  const failedEntries = entries.filter(entry => FAILED_OUTCOMES.includes(entry.run.status))
  if (!failedEntries.length) return

  const workspaceIds = [...new Set(failedEntries.map(entry => entry.run.workspaceId))]
  for (const workspaceId of workspaceIds) {
    const scoped = failedEntries.filter(entry => entry.run.workspaceId === workspaceId)
    const members = await tx.membership.findMany({ where: { workspaceId }, select: { userId: true } })
    if (members.length) {
      await tx.notification.createMany({
        data: scoped.flatMap(({ run, jobName }) => members.map(member => ({
          userId: member.userId,
          title: (run.status === 'INTERRUPTED' ? 'Job interrupted: ' : 'Job failed: ') + jobName,
          body: run.status + ' | exit code ' + (run.exitCode ?? 'unavailable') + (run.status === 'INTERRUPTED' ? ' | ' + (run.stderr || 'execution was interrupted') : ''),
          type: 'ERROR',
          link: '/dashboard/runs/' + run.id,
        }))),
      })
    }

    const rules = await tx.alertRule.findMany({
      where: { workspaceId, enabled: true, type: { in: ['RUN_FAILED', 'JOB_TIMEOUT'] } },
    })
    if (!rules.length) continue

    const deliveries: Prisma.WebhookDeliveryCreateManyInput[] = []
    for (const { run, jobName } of scoped) {
      for (const rule of rules) {
        if (rule.jobId !== null && rule.jobId !== run.jobId) continue
        const failureStatuses = matchingFailureStatuses(rule.type)
        if (!failureStatuses.includes(run.status)) continue
        if (rule.threshold > 1) {
          const recent = await tx.run.findMany({
            where: { jobId: run.jobId, status: { in: TERMINAL_OUTCOMES } },
            orderBy: [{ finishedAt: 'desc' }, { createdAt: 'desc' }],
            take: Math.min(rule.threshold, 1000),
            select: { status: true },
          })
          if (recent.length < rule.threshold || recent.some(item => !failureStatuses.includes(item.status))) continue
        }
        deliveries.push({
          alertRuleId: rule.id,
          runId: run.id,
          status: rule.channel === 'EMAIL' ? 'UNAVAILABLE' : 'PENDING',
          payload: JSON.stringify({ event: run.status, job: jobName, rule: rule.name, runId: run.id, at: run.finishedAt ?? run.createdAt }),
        })
      }
    }
    if (deliveries.length) await tx.webhookDelivery.createMany({ data: deliveries })
  }
}

export async function recordRunAlerts(tx: Prisma.TransactionClient, run: Run, jobName: string) {
  await recordRunAlertsBatch(tx, [{ run, jobName }])
}
