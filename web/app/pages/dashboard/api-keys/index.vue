<script setup lang="ts">
import { Plus, KeyRound, Copy, Check, Trash2, RefreshCw, ShieldCheck, Terminal, Clock3, AlertTriangle } from '@lucide/vue'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'API keys' })
useHead({ title: 'API keys' })
const api = useApi()
const toast = useToast()
const auth = useAuth()
const { data, pending, error, refresh } = await useAsyncData<any[]>('keys', () => api.get('/api/keys'), { watch: [auth.activeId] })
const modal = ref(false)
const name = ref('')
const scopes = ref('agent:execute')
const secret = ref('')
const serverUrl = useRequestURL().origin
const serviceInstall = `powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -Url '${serverUrl}'`
const copied = ref(false)
const creating = ref(false)
const createError = ref('')
const selectedKeyId = ref('')
const selectedKey = computed(() => data.value?.find(key => key.id === selectedKeyId.value))
const revokeTarget = ref<any>(null)
const revoking = ref(false)
const revokeError = ref('')
const confirmation = ref('')
watch(auth.activeId, () => { secret.value = ''; selectedKeyId.value = ''; confirmation.value = ''; modal.value = false; revokeTarget.value = null })
let timer: ReturnType<typeof setInterval>
onMounted(() => { timer = setInterval(() => { if (!pending.value) void refresh() }, 10000) })
onUnmounted(() => clearInterval(timer))
function connectionStatus(key: any) {
  if (key.revokedAt) return 'Revoked'
  if (key.scopes !== 'agent:execute') return 'Active'
  if (!key.lastUsedAt) return 'Awaiting connection'
  return Date.now() - new Date(key.lastUsedAt).getTime() < 60000 ? 'Connected' : 'Offline or delayed'
}
function inventoryConfirmed(key: any) {
  return !!key?.inventorySyncedAt && Date.now() - new Date(key.inventorySyncedAt).getTime() < 60000 && !key.revokedAt
}
watch(() => inventoryConfirmed(selectedKey.value), confirmed => {
  if (confirmed) toast.success(`Connection confirmed for ${selectedKey.value.name}. Local inventory received.`)
})

async function create() {
  if (creating.value) return
  createError.value = ''
  creating.value = true
  try {
    const result = await api.post<any>('/api/keys', { name: name.value, scopes: scopes.value })
    secret.value = result.secret
    selectedKeyId.value = result.id
    confirmation.value = `Key “${result.name}” created in ${auth.activeWorkspace.value?.name || 'this workspace'}.`
    name.value = ''
    modal.value = false
    await refresh()
    toast.success('Key created — copy it now')
  } catch (e: any) { createError.value = e?.data?.statusMessage || 'Could not create the key. Please try again.' }
  finally { creating.value = false }
}
async function revoke() {
  if (!revokeTarget.value || revoking.value) return
  revoking.value = true
  revokeError.value = ''
  try {
    const target = revokeTarget.value
    await api.del(`/api/keys/${target.id}`)
    if (selectedKeyId.value === target.id) secret.value = ''
    confirmation.value = `Key “${target.name}” revoked. Further requests using this key will be rejected.`
    revokeTarget.value = null
    toast.success('Key revoked')
    await refresh()
  } catch (e: any) { revokeError.value = e?.data?.statusMessage || 'Could not revoke the key.' }
  finally { revoking.value = false }
}
async function copy(text: string) {
  try {
    await navigator.clipboard.writeText(text)
    copied.value = true
    toast.success('Copied to clipboard')
    setTimeout(() => { copied.value = false }, 1800)
  } catch { toast.error('Clipboard unavailable. Select and copy the value manually.') }
}
</script>

<template>
  <div>
    <PageHeader eyebrow="Integrations" title="API keys" subtitle="Scoped credentials for agents, CI runners and scripts.">
      <template #actions>
        <button class="btn btn-ghost btn-sm" @click="refresh()"><RefreshCw :size="15" :class="{ 'animate-spin': pending }" /></button>
        <button v-if="auth.can('key:create')" class="btn btn-primary btn-sm gap-2" @click="modal = true; createError = ''"><Plus :size="16" /> Create key</button>
      </template>
    </PageHeader>

    <div class="alert alert-info mb-5 text-sm"><ShieldCheck :size="18" /> Keys are hashed with SHA-256 before storage. The full secret is shown only once at creation.</div>
    <div v-if="confirmation" class="alert alert-success mb-5 text-sm" role="status"><Check :size="18" /><span>{{ confirmation }}</span><button class="btn btn-ghost btn-xs" @click="confirmation = ''">Dismiss</button></div>
    <div v-if="error" class="alert alert-error mb-5 text-sm" role="alert"><AlertTriangle :size="18" /> Could not refresh connection status. <button class="btn btn-sm" @click="refresh()">Retry</button></div>

    <div v-if="secret" class="card mb-5 border-success bg-success/5">
      <div class="card-body">
        <div class="flex items-center gap-2"><Check :size="20" class="text-success" /><h3 class="card-title text-base">Your new key</h3></div>
        <p class="text-sm text-base-content/60">Copy this value now — you won't see it again.</p>
        <div class="join mt-2 w-full"><input :value="secret" readonly class="input input-sm join-item w-full font-mono text-xs" aria-label="New execution key" /><button class="btn btn-sm join-item btn-primary" @click="copy(secret)"><component :is="copied ? Check : Copy" :size="15" /> {{ copied ? 'Copied' : 'Copy key' }}</button></div>
        <div v-if="selectedKey?.scopes === 'agent:execute'" class="mt-2 rounded-lg border border-base-200 bg-base-100 p-4" role="status" aria-live="polite">
          <div v-if="selectedKey.revokedAt" class="font-semibold text-error">Key revoked</div>
          <template v-else-if="inventoryConfirmed(selectedKey)"><div class="flex items-center gap-2 font-bold text-success"><Check :size="18" /> Connection confirmed</div><p class="mt-1 text-sm">{{ selectedKey.inventoryHost }} synchronized {{ selectedKey.inventoryJobCount }} local jobs. Last confirmed {{ formatDate(selectedKey.inventorySyncedAt) }}.</p><NuxtLink to="/dashboard/jobs" class="btn btn-outline btn-sm mt-3">View synchronized jobs</NuxtLink></template>
          <template v-else><div class="flex items-center gap-2 font-semibold"><span class="loading loading-spinner loading-xs" /> {{ selectedKey.lastUsedAt ? 'Agent contacted Cadence; waiting for inventory confirmation' : 'Awaiting Windows client connection' }}</div><p class="mt-1 text-sm text-base-content/60">Paste the key in Cadence setup and confirm the workspace. This panel refreshes automatically.</p></template>
        </div>
        <button class="btn btn-ghost btn-sm self-start" @click="secret = ''">Hide secret</button>
      </div>
    </div>

    <div class="card border border-base-200 bg-base-100">
      <div class="card-body p-0">
        <div v-if="pending && !data" class="space-y-2 p-5"><div v-for="n in 4" :key="n" class="skeleton h-14 rounded-xl" /></div>
        <div v-else class="overflow-x-auto">
          <table class="table">
            <thead><tr><th>Name</th><th>Prefix</th><th>Scopes</th><th>Last used</th><th>Created</th><th>Status</th><th /></tr></thead>
            <tbody>
              <tr v-for="k in data || []" :key="k.id">
                <td><div class="flex items-center gap-2"><KeyRound :size="16" class="text-primary" /><span class="font-semibold">{{ k.name }}</span></div><div class="text-[11px] text-base-content/40">by {{ k.createdBy?.name }}</div></td>
                <td><code class="text-xs">{{ k.prefix }}••••</code></td>
                <td><span v-for="s in k.scopes.split(',')" :key="s" class="badge badge-outline badge-sm mr-1">{{ s }}</span></td>
                <td class="text-xs text-base-content/60"><span class="flex items-center gap-1"><Clock3 :size="13" /> {{ timeAgo(k.lastUsedAt) }}</span></td>
                <td class="text-xs text-base-content/60">{{ formatDate(k.createdAt, false) }}</td>
                <td><span class="badge badge-sm" :class="['Connected', 'Active'].includes(connectionStatus(k)) ? 'badge-success' : k.revokedAt ? 'badge-ghost' : 'badge-warning'">{{ connectionStatus(k) }}</span><div v-if="k.inventorySyncedAt" class="mt-1 text-xs text-base-content/60">{{ inventoryConfirmed(k) ? 'Inventory confirmed' : 'Last inventory' }} · {{ k.inventoryHost }} · {{ k.inventoryJobCount }} jobs<br />{{ formatDate(k.inventorySyncedAt) }}</div></td>
                <td><button v-if="!k.revokedAt && auth.can('key:delete')" class="btn btn-ghost btn-sm btn-circle text-error tooltip tooltip-left" data-tip="Revoke" @click="revokeTarget = k; revokeError = ''"><Trash2 :size="15" /></button></td>
              </tr>
              <tr v-if="!data?.length"><td colspan="7" class="py-12 text-center text-sm text-base-content/50">No keys yet. Create an execution key to connect an agent.</td></tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>

    <div class="mt-5 grid gap-5 lg:grid-cols-2">
      <div class="card border border-base-200 bg-base-100">
        <div class="card-body">
          <div class="flex items-center gap-2"><Terminal :size="18" class="text-primary" /><h3 class="card-title text-base">Install Windows execution agent</h3></div>
          <ol class="list-decimal space-y-2 pl-5 text-sm text-base-content/70"><li>Create an Agent execution key in this workspace and copy it.</li><li>Open Reliable Scheduler Client and select <strong>Cadence setup</strong>.</li><li>Enter this server URL and paste the key. Verify the workspace and confirm the connection.</li><li>Return here to check the connection status and open Jobs to view synchronized inventory.</li></ol>
          <div class="rounded-lg bg-base-200 p-3 font-mono text-xs">{{ serverUrl }}</div>
          <p class="text-sm text-base-content/60">For a new service installation, run the following in an administrator PowerShell window:</p>
          <pre class="overflow-x-auto rounded-lg bg-base-200 p-3 text-xs"><code>{{ serviceInstall }}</code></pre>
          <button class="btn btn-outline btn-sm self-start" @click="copy(serviceInstall)"><Copy :size="14" /> Copy install command</button>
          <p class="text-xs text-base-content/60">Paste the key when prompted. The service starts after reboot and is configured to restart after failures. The Last used column updates when the agent claims work.</p>
          <NuxtLink to="/docs#agent-setup" class="link link-primary text-sm">Client configuration guide</NuxtLink>
        </div>
      </div>
      <div class="card border border-base-200 bg-base-100">
        <div class="card-body">
          <div class="flex items-center gap-2"><AlertTriangle :size="18" class="text-warning" /><h3 class="card-title text-base">Key hygiene</h3></div>
          <ul class="mt-2 space-y-2 text-sm text-base-content/60">
            <li>• Use a different key per agent or environment.</li>
            <li>• Revoke immediately when a host is decommissioned.</li>
            <li>• Never commit keys to source control.</li>
          </ul>
          <NuxtLink to="/docs" class="btn btn-outline btn-sm mt-3">Read API docs</NuxtLink>
        </div>
      </div>
    </div>

    <dialog class="modal" :class="{ 'modal-open': modal }">
      <div class="modal-box max-w-md">
        <h3 class="text-xl font-extrabold">Create an API key</h3>
        <p class="mt-1 text-sm text-base-content/50">Give it a name that identifies the agent.</p>
        <form class="mt-4 space-y-3" @submit.prevent="create">
          <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Name</span><input v-model="name" class="input" placeholder="windows-agent-prod" required /></label>
          <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Scopes</span><select v-model="scopes" class="select"><option value="agent:execute">Agent execution</option><option value="runs:write">runs:write</option><option value="runs:write,jobs:read">runs:write + jobs:read</option></select></label>
          <div v-if="createError" class="alert alert-error text-sm" role="alert">{{ createError }}</div>
          <div class="modal-action"><button type="button" class="btn btn-ghost" :disabled="creating" @click="modal = false">Cancel</button><button class="btn btn-primary" :disabled="creating" type="submit"><span v-if="creating" class="loading loading-spinner loading-sm" />{{ creating ? 'Creating key…' : 'Create key' }}</button></div>
        </form>
      </div>
    </dialog>
    <dialog class="modal" :class="{ 'modal-open': revokeTarget }"><div class="modal-box max-w-md"><h3 class="text-xl font-bold">Revoke execution key?</h3><p class="mt-3 text-sm">Revoke “{{ revokeTarget?.name }}”? Connected clients using this credential will lose access.</p><div v-if="revokeError" class="alert alert-error mt-3" role="alert">{{ revokeError }}</div><div class="modal-action"><button class="btn" :disabled="revoking" @click="revokeTarget = null">Cancel</button><button class="btn btn-error" :disabled="revoking" @click="revoke()"><span v-if="revoking" class="loading loading-spinner loading-sm" />{{ revoking ? 'Revoking…' : 'Revoke key' }}</button></div></div></dialog>
  </div>
</template>
