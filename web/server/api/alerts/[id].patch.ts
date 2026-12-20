import { validateAlertConfig } from '../../utils/alert-config'
import { db } from '../../utils/db'
import { audit, requireBody, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'alert:update')
  const id = getRouterParam(event, 'id')!
  const existing = await db.alertRule.findFirst({ where: { id, workspaceId: workspace.id } })
  if (!existing) throw createError({ statusCode: 404, statusMessage: 'Alert rule not found' })
  const body = requireBody(await readBody(event)) as Record<string, any>
  if (body.jobId && !await db.job.findFirst({ where: { id: String(body.jobId), workspaceId: workspace.id } })) {
    throw createError({ statusCode: 400, statusMessage: 'Job not found in this workspace' })
  }
  const data: Record<string, any> = {}
  for (const key of ['name', 'type', 'channel', 'target', 'enabled', 'threshold', 'jobId']) {
    if (key in body) data[key] = key === 'enabled' ? Boolean(body[key]) : key === 'threshold' ? Number(body[key]) : body[key] ? String(body[key]) : null
  }
  if (data.enabled !== false || ['type', 'channel', 'target', 'threshold'].some(key => key in data)) validateAlertConfig({ ...existing, ...data })
  const alert = await db.alertRule.update({ where: { id }, data })
  const invalidatesPending = data.enabled === false ||
    ['type', 'channel', 'target'].some(key => key in data && data[key] !== (existing as any)[key])
  if (invalidatesPending) {
    await db.webhookDelivery.updateMany({
      where: { alertRuleId: id, status: 'PENDING' },
      data: { status: 'FAILED', leaseUntil: null },
    })
  }
  await audit(event, workspace.id, 'alert.update', alert.name)
  return alert
})
