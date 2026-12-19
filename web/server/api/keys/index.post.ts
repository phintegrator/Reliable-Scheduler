import { randomBytes, createHash } from 'node:crypto'
import { db } from '../../utils/db'
import { audit, getUser, requireBody, requireWorkspace } from '../../utils/auth'

export default defineEventHandler(async (event) => {
  const { workspace } = await requireWorkspace(event, 'key:create')
  const user = await getUser(event)!
  const body = requireBody(await readBody(event)) as { name?: string; scopes?: string }
  const name = String(body.name || '').trim()
  if (name.length < 2) throw createError({ statusCode: 400, statusMessage: 'Key name is required' })

  if (!['runs:write', 'runs:write,jobs:read', 'agent:execute'].includes(body.scopes || 'runs:write')) throw createError({ statusCode: 400, statusMessage: 'Invalid key scope' })
  const secret = `cd_live_${randomBytes(24).toString('base64url')}`
  const hashedKey = createHash('sha256').update(secret).digest('hex')
  const key = await db.apiKey.create({
    data: {
      name,
      prefix: secret.slice(0, 14),
      hashedKey,
      scopes: body.scopes || 'runs:write',
      workspaceId: workspace.id,
      createdById: user.id,
    },
  })
  await audit(event, workspace.id, 'apikey.create', key.name)
  const { hashedKey: _, ...publicKey } = key
  return { ...publicKey, secret }
})
