import { validateAlertConfig } from '../../utils/alert-config'
import { ALERT_TYPES, CHANNELS, PLANS, type PlanId } from '../../../shared/constants'
import { db } from '../../utils/db'
import { audit, requireBody, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'alert:create')
  const body = requireBody(await readBody(event)) as Record<string, any>
  const name = String(body.name || '').trim()
  if (name.length < 2) throw createError({ statusCode: 400, statusMessage: 'Rule name is required' })
  if (!ALERT_TYPES.includes(body.type)) throw createError({ statusCode: 400, statusMessage: 'Invalid alert type' })
  if (!CHANNELS.includes(body.channel)) throw createError({ statusCode: 400, statusMessage: 'Invalid channel' })
  if (!String(body.target || '').trim()) throw createError({ statusCode: 400, statusMessage: 'A delivery target is required' })

  if (body.jobId && !await db.job.findFirst({ where: { id: String(body.jobId), workspaceId: workspace.id } })) {
    throw createError({ statusCode: 400, statusMessage: 'Job not found in this workspace' })
  }

  validateAlertConfig({ ...body, target: String(body.target).trim(), threshold: Number(body.threshold ?? 1) })
  const count = await db.alertRule.count({ where: { workspaceId: workspace.id } })
  const limit = PLANS[workspace.plan as PlanId]?.alertRules ?? 3
  if (count >= limit) throw createError({ statusCode: 402, statusMessage: `Your plan allows ${limit} alert rules` })

  const alert = await db.alertRule.create({
    data: {
      name,
      type: String(body.type),
      channel: String(body.channel),
      target: String(body.target).trim(),
      enabled: body.enabled !== false,
      threshold: Number(body.threshold ?? 1),
      jobId: body.jobId ? String(body.jobId) : null,
      workspaceId: workspace.id,
    },
  })
  await audit(event, workspace.id, 'alert.create', alert.name)
  return alert
})
