import { db } from '../utils/db'

export default defineEventHandler(async () => {
  const started = performance.now()
  let online = true
  try { await db.$queryRaw`SELECT 1` } catch { online = false }
  return {
    status: online ? 'operational' : 'degraded',
    version: '1.0.0',
    updatedAt: new Date().toISOString(),
    services: [
      { name: 'API', status: 'operational', latencyMs: Math.round(performance.now() - started) },
      { name: 'Database', status: online ? 'operational' : 'degraded', latencyMs: Math.round(performance.now() - started) },
    ],
  }
})
