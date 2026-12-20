<script setup lang="ts">
import { LockKeyhole, ArrowRight, CircleAlert, CircleCheckBig } from '@lucide/vue'
definePageMeta({ layout: 'auth', middleware: 'guest' })
useHead({ title: 'Choose a new password' })
const route = useRoute()
const toast = useToast()
const token = String(route.query.token || '')
const password = ref('')
const confirm = ref('')
const loading = ref(false)
const error = ref('')
const done = ref(false)

async function submit() {
  error.value = ''
  if (password.value.length < 8) { error.value = 'Password must be at least 8 characters'; return }
  if (password.value !== confirm.value) { error.value = 'Passwords do not match'; return }
  loading.value = true
  try {
    await $fetch('/api/auth/reset-password', { method: 'POST', body: { token, password: password.value } })
    done.value = true
    toast.success('Password updated. You can log in now.')
  } catch (e: any) {
    error.value = e?.data?.statusMessage || 'Could not reset password'
  } finally { loading.value = false }
}
</script>

<template>
  <div>
    <div v-if="error" class="alert alert-error mb-5 text-sm"><CircleAlert :size="18" />{{ error }}</div>
    <div v-if="!token" class="alert alert-warning text-sm"><CircleAlert :size="18" /><span>This reset link is missing its token. Request a new link.</span></div>
    <div v-else-if="done" class="space-y-4">
      <div class="alert alert-success text-sm"><CircleCheckBig :size="18" /><span>Your password has been updated and existing sessions were signed out.</span></div>
      <NuxtLink to="/login" class="btn btn-primary w-full">Log in with your new password <ArrowRight :size="16" /></NuxtLink>
    </div>
    <form v-else class="space-y-4" @submit.prevent="submit">
      <fieldset class="fieldset">
        <legend class="fieldset-legend text-sm font-semibold">New password</legend>
        <label class="input w-full">
          <LockKeyhole :size="18" class="text-base-content/40" />
          <input v-model="password" type="password" required minlength="8" placeholder="At least 8 characters" autocomplete="new-password" />
        </label>
      </fieldset>
      <fieldset class="fieldset">
        <legend class="fieldset-legend text-sm font-semibold">Confirm password</legend>
        <label class="input w-full">
          <LockKeyhole :size="18" class="text-base-content/40" />
          <input v-model="confirm" type="password" required minlength="8" placeholder="Repeat your password" autocomplete="new-password" />
        </label>
      </fieldset>
      <button class="btn btn-primary w-full" type="submit" :disabled="loading">
        <span v-if="loading" class="loading loading-spinner loading-sm" />
        <template v-else>Update password <ArrowRight :size="16" /></template>
      </button>
    </form>
    <p class="mt-6 text-center text-sm text-base-content/60"><NuxtLink to="/forgot-password" class="link link-primary font-semibold">Request a new link</NuxtLink></p>
  </div>
</template>
