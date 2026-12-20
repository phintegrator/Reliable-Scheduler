<script setup lang="ts">
import { Mail, ArrowRight, CircleAlert, CircleCheckBig } from '@lucide/vue'
definePageMeta({ layout: 'auth', middleware: 'guest' })
useHead({ title: 'Reset password' })
const email = ref('')
const loading = ref(false)
const sent = ref(false)
const error = ref('')

async function submit() {
  error.value = ''
  loading.value = true
  try {
    await $fetch('/api/auth/forgot-password', { method: 'POST', body: { email: email.value } })
    sent.value = true
  } catch (e: any) {
    error.value = e?.data?.statusMessage || 'Could not send reset instructions'
  } finally { loading.value = false }
}
</script>

<template>
  <div>
    <div v-if="error" class="alert alert-error mb-5 text-sm"><CircleAlert :size="18" />{{ error }}</div>
    <div v-if="sent" class="alert alert-success text-sm"><CircleCheckBig :size="18" /><span>If an account exists for that address, we sent password reset instructions. Check your inbox or the server outbox log in local mode.</span></div>
    <form v-else class="space-y-4" @submit.prevent="submit">
      <p class="text-sm text-base-content/60">Enter your account email and we'll send you a link to choose a new password.</p>
      <fieldset class="fieldset">
        <legend class="fieldset-legend text-sm font-semibold">Email address</legend>
        <label class="input validator w-full">
          <Mail :size="18" class="text-base-content/40" />
          <input v-model="email" type="email" required placeholder="you@company.com" autocomplete="email" />
        </label>
      </fieldset>
      <button class="btn btn-primary w-full" type="submit" :disabled="loading">
        <span v-if="loading" class="loading loading-spinner loading-sm" />
        <template v-else>Send reset link <ArrowRight :size="16" /></template>
      </button>
    </form>
    <p class="mt-6 text-center text-sm text-base-content/60">Remembered it? <NuxtLink to="/login" class="link link-primary font-semibold">Back to login</NuxtLink></p>
  </div>
</template>
