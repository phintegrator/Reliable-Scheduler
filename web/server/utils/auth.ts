import { createHash, randomBytes, scryptSync, timingSafeEqual } from 'node:crypto'
import { getCookie, setCookie, deleteCookie, getHeader, getRequestURL, type H3Event } from 'h3'
import { can, type Role } from '../../shared/constants'
import { db } from './db'

export const SESSION_COOKIE = 'cadence_session'
const SESSION_DAYS = 30

function hashToken(token: string) {
  return createHash('sha256').update(token).digest('hex')
}

export function hashPassword(password: string): string {
  const salt = randomBytes(16).toString('hex')
  const derived = scryptSync(password, salt, 64).toString('hex')
  return `scrypt:${salt}:${derived}`
}

export function verifyPassword(password: string, stored: string): boolean {
  try {
    const [scheme, salt, hash] = stored.split(':')
    if (scheme !== 'scrypt' || !salt || !hash) return false
    const derived = scryptSync(password, salt, 64)
    const expected = Buffer.from(hash, 'hex')
    return expected.length === derived.length && timingSafeEqual(expected, derived)
  } catch {
    return false
  }
}

export async function createSession(event: H3Event, userId: string) {
  const token = randomBytes(32).toString('hex')
  await db.session.create({
    data: { token: hashToken(token), userId, expiresAt: new Date(Date.now() + SESSION_DAYS * 86400000) },
  })
  setCookie(event, SESSION_COOKIE, token, {
    httpOnly: true,
    sameSite: 'lax',
    secure: getRequestURL(event).protocol === 'https:',
    path: '/',
    maxAge: SESSION_DAYS * 86400,
  })
  return token
}

export async function destroySession(event: H3Event) {
  const token = getCookie(event, SESSION_COOKIE)
  if (token) await db.session.deleteMany({ where: { token: hashToken(token) } })
  deleteCookie(event, SESSION_COOKIE, { path: '/' })
}

export async function getUser(event: H3Event) {
  const token = getCookie(event, SESSION_COOKIE)
  if (!token) return null
  const session = await db.session.findUnique({
    where: { token: hashToken(token) },
    include: { user: true },
  })
  if (!session || session.expiresAt < new Date()) {
    if (session) await db.session.delete({ where: { id: session.id } }).catch(() => {})
    return null
  }
  return session.user
}

export async function requireUser(event: H3Event) {
  const user = await getUser(event)
  if (!user) throw createError({ statusCode: 401, statusMessage: 'Authentication required' })
  return user
}

export type WorkspaceContext = {
  workspace: Awaited<ReturnType<typeof db.workspace.findUnique>>
  membership: Awaited<ReturnType<typeof db.membership.findFirst>>
  role: Role
}

export async function requireWorkspace(event: H3Event, permission?: string): Promise<WorkspaceContext> {
  const user = await requireUser(event)
  const requested = getHeader(event, 'x-workspace-id') || getCookie(event, 'cadence_workspace')

  const memberships = await db.membership.findMany({
    where: { userId: user.id },
    include: { workspace: true },
    orderBy: { createdAt: 'asc' },
  })
  if (!memberships.length) throw createError({ statusCode: 403, statusMessage: 'No workspace access' })

  const found = requested ? memberships.find(m => m.workspaceId === requested) : memberships[0]
  if (!found) throw createError({ statusCode: 403, statusMessage: 'No access to requested workspace' })
  const role = found.role as Role
  if (permission && !can(role, permission)) {
    throw createError({ statusCode: 403, statusMessage: `Requires ${permission} permission` })
  }
  return { workspace: found.workspace, membership: found, role }
}

export async function audit(event: H3Event, workspaceId: string, action: string, target: string, metadata: Record<string, unknown> = {}) {
  const user = await getUser(event)
  await db.auditLog.create({
    data: { workspaceId, userId: user?.id, action, target, metadata: JSON.stringify(metadata) },
  }).catch(() => {})
}

export function requireBody<T = Record<string, any>>(body: T | undefined | null): T {
  if (!body || typeof body !== 'object') throw createError({ statusCode: 400, statusMessage: 'Invalid request body' })
  return body
}

export function paginate(query: Record<string, any>, defaultLimit = 20) {
  const page = Math.max(1, Number(query.page) || 1)
  const limit = Math.min(100, Math.max(1, Number(query.limit) || defaultLimit))
  return { page, limit, skip: (page - 1) * limit }
}
