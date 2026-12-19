<script setup lang="ts">
import { Mail, LockKeyhole, ArrowRight, Eye, EyeOff, CircleAlert } from '@lucide/vue'
definePageMeta({ layout: 'auth', middleware: 'guest' })
useHead({ title: 'Log in' })
const auth = useAuth()
const toast = useToast()
const route = useRoute()
const email = ref('demo@cadence.dev')
const password = ref('password123')
const show = ref(false)
const loading = ref(false)
const error = ref('')

async function submit() {
  error.value = ''
  loading.value = true
  try {
    await auth.login(email.value, password.value)
    toast.success('Welcome back!')
    await navigateTo(String(route.query.redirect || '/dashboard'))
  } catch (e: any) {
    error.value = e?.data?.statusMessage || 'Could not log in'
  } finally { loading.value = false }
}
async function demo() {
  email.value = 'demo@cadence.dev'
  password.value = 'password123'
  await nextTick()
  await submit()
}
</script>

<template>
  <div>
    <div v-if="error" class="alert alert-error mb-5 text-sm"><CircleAlert :size="18" />{{ error }}</div>
    <form class="space-y-4" @submit.prevent="submit">
      <fieldset class="fieldset">
        <legend class="fieldset-legend text-sm font-semibold">Email address</legend>
        <label class="input validator w-full">
          <Mail :size="18" class="text-base-content/40" />
          <input v-model="email" type="email" required placeholder="you@company.com" autocomplete="email" />
        </label>
      </fieldset>
      <fieldset class="fieldset">
        <legend class="fieldset-legend flex w-full items-center justify-between text-sm font-semibold">
          <span>Password</span><NuxtLink to="/register" class="link link-primary text-xs font-medium">Forgot?</NuxtLink>
        </legend>
        <label class="input w-full">
          <LockKeyhole :size="18" class="text-base-content/40" />
          <input v-model="password" :type="show ? 'text' : 'password'" required placeholder="••••••••" autocomplete="current-password" />
          <button type="button" class="btn btn-ghost btn-xs" :aria-label="show ? 'Hide password' : 'Show password'" @click="show = !show"><component :is="show ? EyeOff : Eye" :size="17" /></button>
        </label>
      </fieldset>
      <label class="flex cursor-pointer items-center gap-2 text-sm"><input type="checkbox" class="checkbox checkbox-sm checkbox-primary" checked /> Keep me signed in for 30 days</label>
      <button class="btn btn-primary w-full" :class="{ 'btn-disabled': loading }" type="submit">
        <span v-if="loading" class="loading loading-spinner loading-sm" />
        <template v-else>Log in <ArrowRight :size="17" /></template>
      </button>
    </form>
    <div class="divider text-xs text-base-content/40">or</div>
    <button class="btn btn-outline w-full gap-2" @click="demo">Explore the demo workspace <ArrowRight :size="16" /></button>
    <p class="mt-6 text-center text-sm text-base-content/60">New to Cadence? <NuxtLink to="/register" class="link link-primary font-semibold">Create an account</NuxtLink></p>
  </div>
</template>
