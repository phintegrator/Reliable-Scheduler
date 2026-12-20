import { existsSync } from 'node:fs'
import { resolve } from 'node:path'
import { PrismaClient } from '@prisma/client'

const globalForPrisma = globalThis as unknown as { prisma?: PrismaClient }

function resolveDatabaseUrl(configured: string): string {
  if (!configured.startsWith('file:./') && !configured.startsWith('file:.\\')) return configured
  const relative = configured.slice(5)
  const prismaCandidates = [
    resolve(process.cwd(), 'prisma'),
    resolve(process.cwd(), '..', 'prisma'),
    resolve(process.cwd(), '..', '..', 'prisma'),
  ]
  const prismaDir = prismaCandidates.find(dir => existsSync(dir)) ?? prismaCandidates[0]!
  return `file:${resolve(prismaDir, relative).replace(/\\/g, '/')}`
}

function createClient() {
  const config = useRuntimeConfig()
  return new PrismaClient({
    datasources: { db: { url: resolveDatabaseUrl(config.databaseUrl) } },
  })
}

export const db = globalForPrisma.prisma ?? createClient()

if (process.env.NODE_ENV !== 'production') globalForPrisma.prisma = db

export default db
