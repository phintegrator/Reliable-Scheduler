<script setup lang="ts">
import { UserRound, Mail, LockKeyhole, Building2, ArrowRight, CircleAlert, Check } from '@lucide/vue'
definePageMeta({ layout: 'auth', middleware: 'guest' })
useHead({ title: 'Create account' })
const auth = useAuth()
const toast = useToast()
const form = reactive({ name: '', email: '', password: '', workspaceName: '' })
const agree = ref(false)
const show = ref(false)
const loading = ref(false)
const error = ref('')
const strength = computed(() => {
  const p = form.password
  let score = 0
  if (p.length >= 8) score++
  if (/[A-Z]/.test(p)) score++
  if (/[0-9]/.test(p)) score++
  if (/[^A-Za-z0-9]/.test(p)) score++
  return score
})

async function submit() {
  error.value = ''
  if (strength.value < 2) { error.value = 'Use at least 8 characters with a number or symbol'; return }
  if (!agree.value) { error.value = 'Please accept the Terms of Service to continue'; return }
  loading.value = true
  try {
    await auth.register({ ...form })
    toast.success('Workspace created. Check your email to verify your address.')
    await navigateTo('/dashboard')
  } catch (e: any) {
    error.value = e?.data?.statusMessage || 'Could not create account'
  } finally { loading.value = false }
}
</script>

<template>
  <div>
    <div v-if="error" class="alert alert-error mb-5 text-sm"><CircleAlert :size="18" />{{ error }}</div>
    <form class="space-y-3" @submit.prevent="submit">
      <fieldset class="fieldset">
        <legend class="fieldset-legend text-sm font-semibold">Your name</legend>
        <label class="input w-full"><UserRound :size="18" class="text-base-content/40" /><input v-model="form.name" required placeholder="Ada Lovelace" autocomplete="name" /></label>
      </fieldset>
      <fieldset class="fieldset">
        <legend class="fieldset-legend text-sm font-semibold">Work email</legend>
        <label class="input w-full"><Mail :size="18" class="text-base-content/40" /><input v-model="form.email" type="email" required placeholder="ada@company.com" autocomplete="email" /></label>
      </fieldset>
      <fieldset class="fieldset">
        <legend class="fieldset-legend text-sm font-semibold">Password</legend>
        <label class="input w-full"><LockKeyhole :size="18" class="text-base-content/40" /><input v-model="form.password" :type="show ? 'text' : 'password'" required placeholder="At least 8 characters" autocomplete="new-password" /><button type="button" class="btn btn-ghost btn-xs" @click="show = !show">{{ show ? 'Hide' : 'Show' }}</button></label>
        <div class="mt-2 flex gap-1">
          <div v-for="n in 4" :key="n" class="h-1 flex-1 rounded-full" :class="n <= strength ? (strength <= 1 ? 'bg-error' : strength === 2 ? 'bg-warning' : 'bg-success') : 'bg-base-300'" />
        </div>
      </fieldset>
      <fieldset class="fieldset">
        <legend class="fieldset-legend text-sm font-semibold">Workspace name <span class="font-normal text-base-content/40">(optional)</span></legend>
        <label class="input w-full"><Building2 :size="18" class="text-base-content/40" /><input v-model="form.workspaceName" placeholder="Acme Automation" /></label>
      </fieldset>
      <label class="flex cursor-start items-start gap-2 py-1 text-xs text-base-content/60">
        <input v-model="agree" type="checkbox" class="checkbox checkbox-sm checkbox-primary" />
        <span>I agree to the Terms of Service and Privacy Policy.</span>
      </label>
      <button class="btn btn-primary w-full" type="submit" :disabled="loading || !agree">
        <span v-if="loading" class="loading loading-spinner loading-sm" />
        <template v-else><Check :size="17" /> Create my workspace</template>
      </button>
    </form>
    <p class="mt-6 text-center text-sm text-base-content/60">Already have an account? <NuxtLink to="/login" class="link link-primary font-semibold">Log in</NuxtLink></p>
  </div>
</template>
