import { db } from '../../utils/db'
import { requireAgent } from '../../utils/agent'
import { enforceRateLimit } from '../../utils/rate-limit'

export default defineEventHandler(async event => {
  enforceRateLimit(event, 'agent:delivery-complete', 300, 60_000)
  const key = await requireAgent(event)
  const body = await readBody(event)
  if (!body || typeof body.id !== 'string' ||
      (body.responseCode != null && (!Number.isInteger(body.responseCode) || body.responseCode < 100 || body.responseCode > 599))) {
    throw createError({ statusCode: 400, statusMessage: 'Invalid delivery result' })
  }
  const delivery = await db.webhookDelivery.findFirst({
    where: { id: body.id, agentKeyId: key.id, alertRule: { workspaceId: key.workspaceId } },
  })
  if (!delivery) throw createError({ statusCode: 404, statusMessage: 'Delivery not found' })
  const status = body.responseCode >= 200 && body.responseCode < 300 ? 'SENT' : 'FAILED'
  await db.webhookDelivery.updateMany({
    where: { id: delivery.id, status: 'SENDING' },
    data: { status, responseCode: body.responseCode ?? null, leaseUntil: null },
  })
  return { ok: true }
})
