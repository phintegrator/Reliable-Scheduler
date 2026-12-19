<script setup lang="ts">
import { UserPlus, CircleCheckBig, CircleAlert, LogIn } from '@lucide/vue'
definePageMeta({ middleware: 'auth' })
useHead({ title: 'Join workspace' })
const route = useRoute()
const api = useApi()
const toast = useToast()
const token = String(route.params.token)
const state = ref<'loading' | 'done' | 'error'>('loading')
const message = ref('')
const workspaceName = ref('')

async function accept() {
  try {
    const result = await api.post<any>(`/api/invitations/${token}`)
    workspaceName.value = result.workspaceName
    state.value = 'done'
    toast.success(`Joined ${result.workspaceName}`)
    await useAuth().refresh()
    useAuth().selectWorkspace(result.workspaceId)
  } catch (e: any) {
    message.value = e?.data?.statusMessage || 'This invitation could not be accepted'
    state.value = 'error'
  }
}
onMounted(accept)
</script>

<template>
  <div class="grid min-h-screen place-items-center bg-base-200 p-6">
    <div class="card w-full max-w-md border border-base-300 bg-base-100 shadow-xl">
      <div class="card-body items-center py-12 text-center">
        <span class="grid size-14 place-items-center rounded-2xl bg-primary/10 text-primary"><UserPlus :size="26" /></span>
        <template v-if="state === 'loading'"><span class="loading loading-spinner loading-lg mt-4 text-primary" /><h1 class="mt-3 text-xl font-bold">Joining workspace…</h1></template>
        <template v-else-if="state === 'done'"><CircleCheckBig :size="36" class="mt-4 text-success" /><h1 class="mt-3 text-2xl font-extrabold">You're in!</h1><p class="text-sm text-base-content/60">You joined <strong>{{ workspaceName }}</strong>.</p><NuxtLink to="/dashboard" class="btn btn-primary mt-4">Go to dashboard</NuxtLink></template>
        <template v-else><CircleAlert :size="36" class="mt-4 text-error" /><h1 class="mt-3 text-2xl font-extrabold">Invitation issue</h1><p class="text-sm text-base-content/60">{{ message }}</p><NuxtLink to="/dashboard" class="btn btn-outline mt-4"><LogIn :size="16" /> Back to dashboard</NuxtLink></template>
      </div>
    </div>
  </div>
</template>
