<script setup lang="ts">
import { Plus, KeyRound, Copy, Check, Trash2, RefreshCw, ShieldCheck, Terminal, Clock3, AlertTriangle } from '@lucide/vue'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'API keys' })
useHead({ title: 'API keys' })
const api = useApi()
const toast = useToast()
const { data, pending, refresh } = await useAsyncData<any[]>('keys', () => api.get('/api/keys'), { watch: [useAuth().activeId] })
const modal = ref(false)
const name = ref('')
const scopes = ref('agent:execute')
const secret = ref('')
const serviceInstall = `powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -Url '${useRequestURL().origin}'`
const copied = ref(false)
const reveal = ref('')

async function create() {
  try {
    const result = await api.post<any>('/api/keys', { name: name.value, scopes: scopes.value })
    secret.value = result.secret
    name.value = ''
    await refresh()
    toast.success('Key created — copy it now')
  } catch {}
}
async function revoke(id: string) {
  await api.del(`/api/keys/${id}`)
  toast.success('Key revoked')
  await refresh()
}
async function copy(text: string) {
  await navigator.clipboard?.writeText(text)
  copied.value = true
  toast.success('Copied to clipboard')
  setTimeout(() => { copied.value = false }, 1800)
}
</script>

<template>
  <div>
    <PageHeader eyebrow="Integrations" title="API keys" subtitle="Scoped credentials for agents, CI runners and scripts.">
      <template #actions>
        <button class="btn btn-ghost btn-sm" @click="refresh()"><RefreshCw :size="15" :class="{ 'animate-spin': pending }" /></button>
        <button class="btn btn-primary btn-sm gap-2" @click="modal = true; secret = ''"><Plus :size="16" /> Create key</button>
      </template>
    </PageHeader>

    <div class="alert alert-info mb-5 text-sm"><ShieldCheck :size="18" /> Keys are hashed with SHA-256 before storage. The full secret is shown only once at creation.</div>

    <div v-if="secret" class="card mb-5 border-success bg-success/5">
      <div class="card-body">
        <div class="flex items-center gap-2"><Check :size="20" class="text-success" /><h3 class="card-title text-base">Your new key</h3></div>
        <p class="text-sm text-base-content/60">Copy this value now — you won't see it again.</p>
        <div class="join mt-2 w-full"><input :value="secret" readonly class="input input-sm join-item w-full font-mono text-xs" /><button class="btn btn-sm join-item btn-primary" @click="copy(secret)"><component :is="copied ? Check : Copy" :size="15" /></button></div>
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
                <td><span class="badge badge-sm" :class="k.revokedAt ? 'badge-ghost' : 'badge-success'">{{ k.revokedAt ? 'Revoked' : 'Active' }}</span></td>
                <td><button v-if="!k.revokedAt" class="btn btn-ghost btn-sm btn-circle text-error tooltip tooltip-left" data-tip="Revoke" @click="revoke(k.id)"><Trash2 :size="15" /></button></td>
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
          <p class="text-sm text-base-content/60">Create an Agent execution key. On the client machine, open PowerShell as administrator in the repository and run:</p>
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
          <div class="modal-action"><button type="button" class="btn btn-ghost" @click="modal = false">Cancel</button><button class="btn btn-primary" type="submit">Create key</button></div>
        </form>
      </div>
    </dialog>
  </div>
</template>
