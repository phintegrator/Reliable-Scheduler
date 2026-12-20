import { spawnSync } from 'node:child_process'

const env = { ...process.env, DATABASE_URL: 'file:./demo.db' }
const reset = process.argv.includes('--reset')
const commands = [
  ['scripts/db-push.mjs', ...(reset ? ['--force-reset'] : [])],
  ['--import', 'tsx', 'prisma/seed.ts'],
]
for (const args of commands) {
  const result = spawnSync(process.execPath, args, { env, stdio: 'inherit' })
  if (result.error) throw result.error
  if (result.status !== 0) process.exit(result.status ?? 1)
}
