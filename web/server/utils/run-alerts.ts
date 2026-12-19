import type { Prisma, Run } from '@prisma/client'

export async function recordRunAlerts(tx: Prisma.TransactionClient, run: Run, jobName: string) {
  if (run.status !== 'FAILED' && run.status !== 'TIMEOUT') return
  const members = await tx.membership.findMany({ where: { workspaceId: run.workspaceId }, select: { userId: true } })
  await tx.notification.createMany({
    data: members.map(member => ({
      userId: member.userId,
      title: 'Job failed: ' + jobName,
      body: run.status + ' | exit code ' + (run.exitCode ?? 'unavailable'),
      type: 'ERROR',
      link: '/dashboard/runs/' + run.id,
    })),
  })
  const rules = await tx.alertRule.findMany({
    where: {
      workspaceId: run.workspaceId, enabled: true,
      type: run.status === 'TIMEOUT' ? 'JOB_TIMEOUT' : 'RUN_FAILED',
      OR: [{ jobId: null }, { jobId: run.jobId }],
    },
  })
  for (const rule of rules) {
    if (rule.threshold > 1) {
      const recent = await tx.run.findMany({
        where: { jobId: run.jobId, status: { in: ['SUCCESS', 'FAILED', 'TIMEOUT', 'INTERRUPTED'] } },
        orderBy: [{ finishedAt: 'desc' }, { createdAt: 'desc' }],
        take: Math.min(rule.threshold, 1000),
        select: { status: true },
      })
      if (recent.length < rule.threshold || recent.some(item => item.status !== run.status)) continue
    }
    await tx.webhookDelivery.create({
      data: {
        alertRuleId: rule.id,
        runId: run.id,
        status: rule.channel === 'EMAIL' ? 'UNAVAILABLE' : 'PENDING',
        payload: JSON.stringify({ event: run.status, job: jobName, rule: rule.name, runId: run.id, at: run.finishedAt ?? run.createdAt }),
      },
    })
  }
}
