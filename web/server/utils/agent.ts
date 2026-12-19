import { createHash } from 'node:crypto'
import type { H3Event } from 'h3'
import { db } from './db'

export async function requireAgent(event: H3Event) {
  const raw = getHeader(event, 'x-api-key') || ''
  const key = await db.apiKey.findUnique({
    where: { hashedKey: createHash('sha256').update(raw).digest('hex') },
  })
  if (!key || key.revokedAt || !key.scopes.split(',').includes('agent:execute')) {
    throw createError({ statusCode: 403, statusMessage: 'Agent execution key required' })
  }
  return key
}
