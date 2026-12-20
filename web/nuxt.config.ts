import tailwindcss from '@tailwindcss/vite'

export default defineNuxtConfig({
  compatibilityDate: '2025-01-01',
  devtools: { enabled: false },

  css: ['~/assets/css/main.css'],
  vite: {
    plugins: [tailwindcss()],
  },

  runtimeConfig: {
    databaseUrl: process.env.DATABASE_URL || 'file:./cadence.db',
    sessionSecret: process.env.SESSION_SECRET || 'cadence-dev-secret-change-me',
    smtpUrl: process.env.SMTP_URL || '',
    mailFrom: process.env.MAIL_FROM || 'Cadence <no-reply@cadence.local>',
    public: {
      appName: 'Cadence',
      appTagline: 'Mission control for scheduled automation',
      appUrl: process.env.NUXT_PUBLIC_APP_URL || '',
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
