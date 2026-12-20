<script setup lang="ts">
import { CircleAlert, CircleCheckBig, ArrowRight, MailCheck } from '@lucide/vue'
definePageMeta({ layout: 'auth' })
useHead({ title: 'Verify email' })
const route = useRoute()
const auth = useAuth()
const toast = useToast()
const token = String(route.query.token || '')
const state = ref<'loading' | 'done' | 'error'>('loading')
const message = ref('')

async function verify() {
  if (!token) { state.value = 'error'; message.value = 'This verification link is missing its token.'; return }
  try {
    await $fetch('/api/auth/verify-email', { method: 'POST', body: { token } })
    await auth.refresh()
    state.value = 'done'
    toast.success('Email verified')
  } catch (e: any) {
    state.value = 'error'
    message.value = e?.data?.statusMessage || 'This verification link is invalid or has expired.'
  }
}
onMounted(verify)
</script>

<template>
  <div class="text-center">
    <template v-if="state === 'loading'">
      <span class="loading loading-spinner loading-lg text-primary" />
      <h2 class="mt-4 text-xl font-bold">Verifying your email…</h2>
    </template>
    <template v-else-if="state === 'done'">
      <span class="mx-auto grid size-14 place-items-center rounded-2xl bg-success/15 text-success"><MailCheck :size="28" /></span>
      <h2 class="mt-4 text-2xl font-extrabold">Email verified</h2>
      <p class="mt-2 text-sm text-base-content/60">Your address is confirmed. You can now accept workspace invitations and recover your account.</p>
      <NuxtLink :to="auth.user.value ? '/dashboard' : '/login'" class="btn btn-primary mt-6 w-full">{{ auth.user.value ? 'Go to dashboard' : 'Log in' }} <ArrowRight :size="16" /></NuxtLink>
    </template>
    <template v-else>
      <span class="mx-auto grid size-14 place-items-center rounded-2xl bg-error/10 text-error"><CircleAlert :size="28" /></span>
      <h2 class="mt-4 text-2xl font-extrabold">Verification issue</h2>
      <p class="mt-2 text-sm text-base-content/60">{{ message }}</p>
      <NuxtLink to="/dashboard" class="btn btn-outline mt-6 w-full">Go to dashboard to resend</NuxtLink>
    </template>
  </div>
</template>
