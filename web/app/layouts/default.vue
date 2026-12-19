<script setup lang="ts">
import { ArrowRight, Menu, Sun, Moon } from '@lucide/vue'
const theme = useTheme()
const auth = useAuth()
const route = useRoute()
const open = ref(false)
const links = [
  { label: 'Product', to: '/#features' },
  { label: 'Pricing', to: '/pricing' },
  { label: 'Docs', to: '/docs' },
  { label: 'Status', to: '/status' },
]
watch(() => route.fullPath, () => { open.value = false })
</script>

<template>
  <div class="flex min-h-screen flex-col bg-base-100">
    <div class="navbar sticky top-0 z-40 border-b border-base-200 bg-base-100/85 backdrop-blur-lg">
      <div class="mx-auto flex w-full max-w-7xl items-center px-3 sm:px-4">
        <div class="navbar-start">
          <NuxtLink to="/" class="flex items-center gap-2"><AppLogo :size="32" /></NuxtLink>
        </div>
        <div class="navbar-center hidden lg:flex">
          <ul class="menu menu-horizontal gap-1 px-1 font-medium">
            <li v-for="l in links" :key="l.label"><NuxtLink :to="l.to" class="rounded-btn">{{ l.label }}</NuxtLink></li>
          </ul>
        </div>
        <div class="navbar-end gap-1 sm:gap-2">
          <label class="swap swap-rotate btn btn-ghost btn-sm btn-circle" :class="{ 'swap-active': theme.current.value === 'dark' }" title="Toggle dark mode" @click="theme.set(theme.current.value === 'dark' ? 'light' : 'dark')">
            <Sun :size="19" class="swap-on" />
            <Moon :size="19" class="swap-off" />
          </label>
          <ThemePicker />
          <NuxtLink v-if="!auth.user.value" to="/login" class="btn btn-ghost btn-sm hidden sm:inline-flex">Log in</NuxtLink>
          <NuxtLink :to="auth.user.value ? '/dashboard' : '/register'" class="btn btn-primary btn-sm gap-1">
            <span class="sm:hidden">{{ auth.user.value ? 'Go' : 'Start' }}</span>
            <span class="hidden sm:inline">{{ auth.user.value ? 'Dashboard' : 'Start free' }}</span>
            <ArrowRight :size="15" class="hidden sm:block" />
          </NuxtLink>
          <button class="btn btn-ghost btn-sm btn-circle lg:hidden" aria-label="Menu" @click="open = !open"><Menu :size="20" /></button>
        </div>
      </div>
    </div>

    <div v-if="open" class="border-b border-base-200 bg-base-100 lg:hidden">
      <ul class="menu w-full max-w-7xl mx-auto p-3">
        <li v-for="l in links" :key="l.label"><NuxtLink :to="l.to">{{ l.label }}</NuxtLink></li>
      </ul>
    </div>

    <main class="flex-1"><slot /></main>

    <footer class="footer footer-center border-t border-base-200 bg-base-200/40 p-10 text-base-content/70">
      <div>
        <NuxtLink to="/" class="mx-auto"><AppLogo :size="40" /></NuxtLink>
        <p class="font-medium">Mission control for scheduled automation.</p>
        <p class="text-xs">Built with Nuxt 4 · DaisyUI · Prisma · SQLite</p>
      </div>
      <div>
        <div class="grid grid-flow-col gap-4">
          <NuxtLink to="/pricing" class="link link-hover text-sm">Pricing</NuxtLink>
          <NuxtLink to="/docs" class="link link-hover text-sm">API Docs</NuxtLink>
          <NuxtLink to="/status" class="link link-hover text-sm">Status</NuxtLink>
          <a href="https://github.com" target="_blank" rel="noopener" class="link link-hover text-sm">GitHub</a>
        </div>
      </div>
      <div class="text-xs opacity-60">© {{ new Date().getFullYear() }} Cadence Labs. All rights reserved.</div>
    </footer>
  </div>
</template>
