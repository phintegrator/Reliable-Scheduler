import { PrismaClient } from '@prisma/client'
import { randomBytes, scryptSync, createHash } from 'node:crypto'

process.env.DATABASE_URL = 'file:./demo.db'
const db = new PrismaClient()

function hashPassword(password: string) {
  const salt = randomBytes(16).toString('hex')
  return `scrypt:${salt}:${scryptSync(password, salt, 64).toString('hex')}`
}

let seed = 42
function rand() { seed = (seed * 1103515245 + 12345) & 0x7fffffff; return seed / 0x7fffffff }
function pick<T>(arr: T[]): T { return arr[Math.floor(rand() * arr.length)]! }
function between(min: number, max: number) { return min + Math.floor(rand() * (max - min)) }

async function main() {
  console.log('Seeding Cadence database…')

  await db.notification.deleteMany()
  await db.auditLog.deleteMany()
  await db.webhookDelivery.deleteMany()
  await db.run.deleteMany()
  await db.alertRule.deleteMany()
  await db.apiKey.deleteMany()
  await db.job.deleteMany()
  await db.project.deleteMany()
  await db.invitation.deleteMany()
  await db.membership.deleteMany()
  await db.invoice.deleteMany()
  await db.subscription.deleteMany()
  await db.usageRecord.deleteMany()
  await db.workspace.deleteMany()
  await db.session.deleteMany()
  await db.user.deleteMany()

  const demo = await db.user.create({
    data: {
      email: 'demo@cadence.dev', name: 'Demo Operator', passwordHash: hashPassword('password123'),
      emailVerifiedAt: new Date(), avatarColor: '#570df8', bio: 'Keeping the lights on, one schedule at a time.',
    },
  })
  const ada = await db.user.create({
    data: {
      email: 'ada@cadence.dev', name: 'Ada Lovelace', passwordHash: hashPassword('password123'),
      emailVerifiedAt: new Date(), avatarColor: '#f000b8', bio: 'Automation engineer.', emailNotifications: false,
    },
  })
  const grace = await db.user.create({
    data: { email: 'grace@cadence.dev', name: 'Grace Hopper', passwordHash: hashPassword('password123'), emailVerifiedAt: new Date(), avatarColor: '#37cdbe' },
  })

  const ws = await db.workspace.create({
    data: {
      name: 'Acme Automation', slug: 'acme-automation', description: 'Production schedules for the Acme fleet',
      plan: 'TEAM', ownerId: demo.id,
    },
  })
  const side = await db.workspace.create({
    data: { name: 'Side Projects', slug: 'side-projects', description: 'Experiments and personal automation', plan: 'FREE', ownerId: demo.id },
  })

  await db.membership.createMany({ data: [
    { userId: demo.id, workspaceId: ws.id, role: 'OWNER' },
    { userId: ada.id, workspaceId: ws.id, role: 'ADMIN' },
    { userId: grace.id, workspaceId: ws.id, role: 'VIEWER' },
    { userId: demo.id, workspaceId: side.id, role: 'OWNER' },
  ] })

  const periodEnd = new Date(); periodEnd.setDate(periodEnd.getDate() + 18)
  await db.subscription.createMany({ data: [
    { workspaceId: ws.id, plan: 'TEAM', status: 'ACTIVE', seatCount: 3, currentPeriodEnd: periodEnd },
    { workspaceId: side.id, plan: 'FREE', status: 'ACTIVE', seatCount: 1, currentPeriodEnd: periodEnd },
  ] })

  const infra = await db.project.create({ data: { name: 'Infrastructure', description: 'Host and system maintenance', color: '#570df8', workspaceId: ws.id } })
  const dataProject = await db.project.create({ data: { name: 'Data pipelines', description: 'ETL and exports', color: '#37cdbe', workspaceId: ws.id } })
  const reports = await db.project.create({ data: { name: 'Reporting', description: 'Notifications and digests', color: '#ff9900', workspaceId: ws.id } })
  const personal = await db.project.create({ data: { name: 'Home lab', color: '#22c55e', workspaceId: side.id } })

  const jobSeeds = [
    { name: 'nightly-backup', schedule: '0 2 * * *', command: 'powershell.exe -File C:\\scripts\\backup.ps1', projectId: infra.id, tags: ['backup', 'critical'], timeoutSec: 900, retries: 3 },
    { name: 'log-rotation', schedule: '15 * * * *', command: 'pwsh.exe -File C:\\ops\\rotate-logs.ps1', projectId: infra.id, tags: ['maintenance'] },
    { name: 'health-check', schedule: '*/5 * * * *', command: 'curl.exe -fsS https://status.acme.dev/health', projectId: infra.id, tags: ['monitoring'], timeoutSec: 30 },
    { name: 'invoice-sync', schedule: '0 6 * * *', command: 'node.exe C:\\apps\\sync\\index.js', projectId: dataProject.id, tags: ['finance', 'api'], catchUpPolicy: 'RUN_ONCE' },
    { name: 'customer-etl', schedule: '30 3 * * *', command: 'python.exe C:\\etl\\customers.py', projectId: dataProject.id, tags: ['etl', 'critical'], timeoutSec: 1800, retries: 4 },
    { name: 'metrics-aggregate', schedule: '0 */2 * * *', command: 'python.exe C:\\etl\\metrics.py', projectId: dataProject.id, tags: ['analytics'] },
    { name: 'daily-report', schedule: '0 7 * * 1-5', command: 'node.exe C:\\reports\\daily.js', projectId: reports.id, tags: ['report'] },
    { name: 'slack-digest', schedule: '0 17 * * 1-5', command: 'node.exe C:\\notify\\digest.js', projectId: reports.id, tags: ['notify'] },
    { name: 'cert-renewal', schedule: '0 4 1 * *', command: 'certbot renew', projectId: infra.id, tags: ['security'], catchUpPolicy: 'SKIP' },
    { name: 'weekly-archive', schedule: '0 1 * * 0', command: '7z.exe a C:\\archive\\week.7z C:\\data', projectId: dataProject.id, tags: ['archive'], enabled: false },
  ]
  const jobs = []
  for (const j of jobSeeds) {
    jobs.push(await db.job.create({ data: {
      ...j,
      description: `${j.name} — automated by Acme operations`,
      timezone: 'UTC', workingDir: 'C:\\scripts', retryDelaySec: 60,
      tags: JSON.stringify(j.tags), workspaceId: ws.id,
    } }))
  }
  const sideJob = await db.job.create({ data: {
    name: 'home-snapshot', schedule: '0 3 * * *', command: 'robocopy D:\\photos E:\\backup /MIR',
    workspaceId: side.id, projectId: personal.id, tags: JSON.stringify(['home', 'backup']),
  } })

  const statuses = [
    'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS',
    'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS', 'SUCCESS',
    'FAILED', 'FAILED', 'TIMEOUT', 'SKIPPED', 'INTERRUPTED',
  ]
  const triggers = ['SCHEDULED', 'SCHEDULED', 'SCHEDULED', 'SCHEDULED', 'MANUAL', 'RETRY', 'CATCH_UP']
  const now = new Date()
  const runData: any[] = []
  for (let day = 13; day >= 0; day--) {
    const base = new Date(now); base.setDate(base.getDate() - day); base.setHours(0, 4, 0, 0)
    const count = between(16, 26)
    for (let n = 0; n < count; n++) {
      const job = pick(jobs)
      const status = pick(statuses)
      const sched = new Date(base.getTime() + n * between(18, 55) * 60000)
      if (sched > now) continue
      const started = new Date(sched.getTime() + between(1, 45) * 1000)
      const durationMs = between(450, status === 'TIMEOUT' ? 900000 : 42000)
      const finished = new Date(started.getTime() + durationMs)
      runData.push({
        jobId: job.id, workspaceId: ws.id, status, trigger: pick(triggers),
        scheduledAt: sched, startedAt: status === 'SKIPPED' ? null : started,
        finishedAt: status === 'SKIPPED' || status === 'RUNNING' ? null : finished,
        exitCode: status === 'SUCCESS' ? 0 : status === 'SKIPPED' ? null : 1,
        durationMs: status === 'SKIPPED' ? null : durationMs,
        attempts: status === 'FAILED' ? between(1, 4) : 1,
        stdout: status === 'SUCCESS' ? `Starting ${job.name}\nConnected to host\nStep 1/3 complete\nStep 2/3 complete\nCompleted in ${durationMs}ms\n` : `Starting ${job.name}\nStep 1/3 complete\n`,
        stderr: status === 'FAILED' ? 'Error: upstream service returned HTTP 503\nRetrying with exponential backoff…\nGiving up after maximum attempts.' : status === 'TIMEOUT' ? `Process exceeded ${job.timeoutSec}s timeout. Process tree terminated.` : null,
        host: pick(['win-agent-01', 'win-agent-02', 'win-agent-03', 'ci-runner-07']),
        createdAt: sched,
      })
    }
  }
  await db.run.createMany({ data: runData })
  const failures = runData.filter(r => r.status === 'FAILED' || r.status === 'TIMEOUT')
  for (let i = 0; i < 12; i++) {
    const r = failures[i % failures.length]!
    await db.run.create({ data: {
      jobId: r.jobId, workspaceId: ws.id, status: pick(['FAILED', 'SUCCESS', 'TIMEOUT']), trigger: 'MANUAL',
      scheduledAt: new Date(now.getTime() - i * 3600000), startedAt: new Date(now.getTime() - i * 3600000),
      finishedAt: new Date(now.getTime() - i * 3600000 + 3000), durationMs: between(500, 12000),
      exitCode: i % 3 === 0 ? 0 : 1, attempts: 1, createdAt: new Date(now.getTime() - i * 3600000),
    } })
  }
  for (let i = 0; i < 20; i++) {
    await db.run.create({ data: {
      jobId: sideJob.id, workspaceId: side.id, status: i % 7 === 0 ? 'FAILED' : 'SUCCESS', trigger: 'SCHEDULED',
      scheduledAt: new Date(now.getTime() - i * 86400000), startedAt: new Date(now.getTime() - i * 86400000),
      finishedAt: new Date(now.getTime() - i * 86400000 + 5000), durationMs: between(1000, 9000),
      exitCode: i % 7 === 0 ? 1 : 0, attempts: 1,
    } })
  }

  const month = now.toISOString().slice(0, 7)
  await db.usageRecord.createMany({ data: [
    { workspaceId: ws.id, month, runs: runData.length + 12, computeMs: runData.reduce((s, r) => s + (r.durationMs || 0), 0) },
    { workspaceId: side.id, month, runs: 20, computeMs: 95000 },
  ] })

  await db.alertRule.createMany({ data: [
    { name: 'Critical job failures', type: 'RUN_FAILED', channel: 'SLACK', target: 'https://hooks.slack.com/services/T000/B000/xxx', jobId: jobs[0]!.id, workspaceId: ws.id, threshold: 1 },
    { name: 'Timeout escalation', type: 'JOB_TIMEOUT', channel: 'WEBHOOK', target: 'https://alerts.acme.dev/cadence', workspaceId: ws.id, threshold: 1 },
    { name: 'All failures → email', type: 'RUN_FAILED', channel: 'EMAIL', target: 'ops@acme.dev', workspaceId: ws.id, threshold: 2 },
    { name: 'Silent job watchdog', type: 'JOB_SILENT', channel: 'WEBHOOK', target: 'https://alerts.acme.dev/silent', jobId: jobs[8]!.id, workspaceId: ws.id, enabled: false },
    { name: 'Quota warning', type: 'QUOTA_WARNING', channel: 'EMAIL', target: 'admin@acme.dev', workspaceId: ws.id, threshold: 80 },
    { name: 'Home backup failures', type: 'RUN_FAILED', channel: 'EMAIL', target: 'demo@cadence.dev', workspaceId: side.id },
  ] })

  const rules = await db.alertRule.findMany({ where: { workspaceId: ws.id } })
  for (let i = 0; i < failures.slice(0, 8).length; i++) {
    const f = failures[i]!
    const run = await db.run.findFirst({ where: { workspaceId: ws.id, status: f.status, scheduledAt: f.scheduledAt } })
    if (!run) continue
    await db.webhookDelivery.create({
      data: {
        alertRuleId: rules[i % 3]!.id, runId: run.id, status: 'SENT', responseCode: 200,
        payload: JSON.stringify({ event: f.status, at: run.createdAt, runId: run.id }),
      },
    })
  }

  await db.apiKey.createMany({ data: [
    { name: 'windows-agent-prod', prefix: 'cd_live_8f7a2b91c4d3', hashedKey: createHash('sha256').update('cd_live_demo_windows_agent').digest('hex'), scopes: 'runs:write', workspaceId: ws.id, createdById: demo.id, lastUsedAt: new Date(now.getTime() - 4 * 60000) },
    { name: 'ci-runner', prefix: 'cd_live_2c91fa7b8d20', hashedKey: createHash('sha256').update('cd_live_demo_ci_runner').digest('hex'), scopes: 'runs:write,jobs:read', workspaceId: ws.id, createdById: ada.id, lastUsedAt: new Date(now.getTime() - 3 * 3600000) },
    { name: 'old-laptop', prefix: 'cd_live_4a1b9c2d', hashedKey: createHash('sha256').update('cd_live_demo_old_laptop').digest('hex'), scopes: 'runs:write', workspaceId: ws.id, createdById: demo.id, revokedAt: new Date(now.getTime() - 9 * 86400000) },
  ] })

  await db.invoice.createMany({ data: [
    { workspaceId: ws.id, number: 'CAD-8FJ20KX', amountCents: 7900, status: 'PAID', plan: 'TEAM', issuedAt: new Date(now.getTime() - 12 * 86400000), paidAt: new Date(now.getTime() - 12 * 86400000) },
    { workspaceId: ws.id, number: 'CAD-4QM71LP', amountCents: 7900, status: 'PAID', plan: 'TEAM', issuedAt: new Date(now.getTime() - 42 * 86400000), paidAt: new Date(now.getTime() - 41 * 86400000) },
    { workspaceId: ws.id, number: 'CAD-2ZX93VB', amountCents: 1900, status: 'PAID', plan: 'PRO', issuedAt: new Date(now.getTime() - 72 * 86400000), paidAt: new Date(now.getTime() - 71 * 86400000) },
    { workspaceId: ws.id, number: 'CAD-7HT55NA', amountCents: 0, status: 'PAID', plan: 'FREE', issuedAt: new Date(now.getTime() - 102 * 86400000), paidAt: new Date(now.getTime() - 102 * 86400000) },
  ] })

  await db.notification.createMany({ data: [
    { userId: demo.id, title: 'Job failed: nightly-backup', body: 'FAILED · exit code 1 · 4.2s — upstream service returned 503', type: 'ERROR', link: '/dashboard/runs', createdAt: new Date(now.getTime() - 4 * 60000) },
    { userId: demo.id, title: 'Job timed out: customer-etl', body: 'TIMEOUT · 1800s limit exceeded. Process tree terminated.', type: 'WARNING', link: '/dashboard/runs', createdAt: new Date(now.getTime() - 38 * 60000), read: true },
    { userId: demo.id, title: 'Alert delivered', body: 'Slack notification for “Critical job failures” delivered in 1.2s.', type: 'INFO', createdAt: new Date(now.getTime() - 40 * 60000) },
    { userId: demo.id, title: 'Ada accepted your invite', body: 'Ada Lovelace joined Acme Automation as Admin.', type: 'INFO', read: true, createdAt: new Date(now.getTime() - 2 * 86400000) },
    { userId: demo.id, title: 'Quota check', body: 'You have used 64% of this month’s runs.', type: 'INFO', read: true, createdAt: new Date(now.getTime() - 3 * 86400000) },
    { userId: ada.id, title: 'Job failed: invoice-sync', body: 'FAILED · exit code 1 — check stderr for details.', type: 'ERROR', link: '/dashboard/runs', createdAt: new Date(now.getTime() - 5 * 3600000) },
  ] })

  const actions = ['job.create', 'job.update', 'run.trigger', 'alert.create', 'apikey.create', 'member.invite', 'billing.subscribe', 'job.delete', 'workspace.update']
  await db.auditLog.createMany({ data: Array.from({ length: 28 }, (_, i) => ({
    workspaceId: ws.id,
    userId: pick([demo.id, ada.id, grace.id]),
    action: pick(actions),
    target: pick(jobs).name,
    metadata: JSON.stringify({ source: 'seed' }),
    createdAt: new Date(now.getTime() - i * between(2, 12) * 3600000),
  })) })

  console.log(`Seeded ${jobs.length + 1} jobs, ${runData.length + 32} runs, 3 users, 2 workspaces.`)
}

main().catch(e => { console.error(e); process.exit(1) }).finally(() => db.$disconnect())
