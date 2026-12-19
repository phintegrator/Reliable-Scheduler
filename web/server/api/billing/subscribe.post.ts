import { PLANS } from '../../../shared/constants'
import { requireBody, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async event => {
  const { workspace, role } = await requireWorkspace(event, 'billing:read')
  if (role !== 'OWNER' && role !== 'ADMIN') throw createError({ statusCode: 403, statusMessage: 'Only owners and admins can change plans' })
  const body = requireBody(await readBody(event))
  if (!Object.hasOwn(PLANS, String(body.plan))) throw createError({ statusCode: 400, statusMessage: 'Invalid plan' })
  if (body.plan === workspace.plan) return { ok: true, plan: workspace.plan }
  throw createError({ statusCode: 503, statusMessage: 'Payment provider is not configured' })
})
