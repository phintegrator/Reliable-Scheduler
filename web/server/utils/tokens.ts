import { randomBytes } from 'node:crypto'
import { db } from './db'
import { hashToken } from './auth'

export const TOKEN_TYPES = {
  VERIFY_EMAIL: 'VERIFY_EMAIL',
  RESET_PASSWORD: 'RESET_PASSWORD',
} as const

export async function issueAuthToken(userId: string, type: string, ttlMs: number) {
  const raw = randomBytes(32).toString('base64url')
  await db.authToken.create({
    data: { tokenHash: hashToken(raw), userId, type, expiresAt: new Date(Date.now() + ttlMs) },
  })
  return raw
}

export async function consumeAuthToken(raw: string, type: string) {
  if (!raw) return null
  const row = await db.authToken.findUnique({ where: { tokenHash: hashToken(raw) } })
  if (!row || row.type !== type || row.usedAt || row.expiresAt < new Date()) return null
  const claimed = await db.authToken.updateMany({
    where: { id: row.id, usedAt: null },
    data: { usedAt: new Date() },
  })
  if (claimed.count !== 1) return null
  return row.userId
}
