import tailwindcss from '@tailwindcss/vite'
import { resolve } from 'node:path'

const configuredUrl = process.env.DATABASE_URL || ''
const isRelativeFile = configuredUrl.startsWith('file:./') || configuredUrl.startsWith('file:.\\')
const databaseUrl = configuredUrl && !isRelativeFile
  ? configuredUrl
  : `file:${resolve(process.cwd(), 'prisma', isRelativeFile ? configuredUrl.slice(5) : 'dev.db').replace(/\\/g, '/')}`

export default defineNuxtConfig({
  compatibilityDate: '2025-01-01',
  devtools: { enabled: false },

  css: ['~/assets/css/main.css'],
  vite: {
    plugins: [tailwindcss()],
  },

  runtimeConfig: {
    databaseUrl,
    sessionSecret: process.env.SESSION_SECRET || 'cadence-dev-secret-change-me',
    public: {
      appName: 'Cadence',
      appTagline: 'Mission control for scheduled automation',
    },
  },

  app: {
    head: {
      titleTemplate: '%s · Cadence',
      meta: [
        { charset: 'utf-8' },
        { name: 'viewport', content: 'width=device-width, initial-scale=1, viewport-fit=cover' },
        { name: 'description', content: 'Cadence is the control plane for scheduled automation — observability, alerting, and billing for teams that run things on a schedule.' },
        { name: 'theme-color', content: '#570df8' },
      ],
      link: [{ rel: 'icon', type: 'image/svg+xml', href: '/favicon.svg' }],
    },
  },

  nitro: {
    compressPublicAssets: true,
  },

  typescript: {
    strict: false,
  },
})
