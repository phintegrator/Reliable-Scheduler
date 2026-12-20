import { existsSync, closeSync, openSync } from 'node:fs'
import { resolve } from 'node:path'
import { spawnSync } from 'node:child_process'

if (existsSync('.env')) process.loadEnvFile('.env')
process.env.DATABASE_URL ||= 'file:./cadence.db'

// The Windows Prisma schema engine can fail to create a missing SQLite file.
const url = process.env.DATABASE_URL
if (url.startsWith('file:./') || url.startsWith('file:.\\')) {
  const path = resolve('prisma', url.slice(5))
  if (!existsSync(path)) closeSync(openSync(path, 'a'))
}

const result = spawnSync(process.execPath, [
  'node_modules/prisma/build/index.js', 'db', 'push', ...process.argv.slice(2),
], { stdio: 'inherit' })
if (result.error) throw result.error
process.exitCode = result.status ?? 1
