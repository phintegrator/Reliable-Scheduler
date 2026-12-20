import { db } from '../../utils/db'
import { requireAgent } from '../../utils/agent'
import { enforceRateLimit } from '../../utils/rate-limit'

export default defineEventHandler(async event => {
  enforceRateLimit(event, 'agent:delivery-claim', 300, 60_000)
  const key = await requireAgent(event)
  const now = new Date()
  const scope = { alertRule: { workspaceId: key.workspaceId } }
  return db.$transaction(async tx => {
    await tx.webhookDelivery.updateMany({
      where: { ...scope, status: 'SENDING', leaseUntil: { lt: now } },
      data: { status: 'FAILED', leaseUntil: null },
    })
    await tx.webhookDelivery.updateMany({
      where: { status: 'PENDING', alertRule: { workspaceId: key.workspaceId, enabled: false } },
      data: { status: 'FAILED', leaseUntil: null },
    })
    const delivery = await tx.webhookDelivery.findFirst({
      where: {
        status: 'PENDING',
        alertRule: { workspaceId: key.workspaceId, enabled: true, channel: { in: ['WEBHOOK', 'SLACK'] } },
      },
      include: { alertRule: { select: { target: true, channel: true } } },
      orderBy: { createdAt: 'asc' },
    })
    if (!delivery) return { delivery: null }
    const claimed = await tx.webhookDelivery.updateMany({
      where: { id: delivery.id, status: 'PENDING' },
      data: { status: 'SENDING', agentKeyId: key.id, leaseUntil: new Date(now.getTime() + 120000) },
    })
    return { delivery: claimed.count ? delivery : null }
  }, { timeout: 15_000, maxWait: 5_000 })
})
