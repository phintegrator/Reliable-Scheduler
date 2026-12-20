import { createError, getRequestIP, type H3Event } from 'h3'

type Bucket = { count: number; resetAt: number }
const buckets = new Map<string, Bucket>()

export function enforceRateLimit(event: H3Event, bucket: string, limit: number, windowMs: number, identifier?: string) {
  const who = identifier || getRequestIP(event, { xForwardedFor: true }) || 'local'
  const key = `${bucket}:${who}`
  const now = Date.now()
  const current = buckets.get(key)
  if (!current || current.resetAt <= now) {
    buckets.set(key, { count: 1, resetAt: now + windowMs })
    if (buckets.size > 10_000) {
      for (const [k, v] of buckets) if (v.resetAt <= now) buckets.delete(k)
    }
    return
  }
  current.count++
  if (current.count > limit) {
    const retryAfter = Math.max(1, Math.ceil((current.resetAt - now) / 1000))
    event.node.res.setHeader('Retry-After', String(retryAfter))
    throw createError({ statusCode: 429, statusMessage: 'Too many requests. Please try again shortly.' })
  }
}
