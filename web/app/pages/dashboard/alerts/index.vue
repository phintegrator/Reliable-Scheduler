<script setup lang="ts">
import { Plus, BellRing, Webhook, Mail, Hash, Pencil, Trash2, RefreshCw, CircleCheckBig, Zap } from '@lucide/vue'
const ALERT_TYPES = ['RUN_FAILED', 'JOB_TIMEOUT']
const CHANNELS = ['WEBHOOK', 'SLACK']
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Alerts' })
useHead({ title: 'Alerts' })
const api = useApi()
const auth = useAuth()
const toast = useToast()
const { data, pending, refresh } = await useAsyncData<any[]>('alerts', () => api.get('/api/alerts'), { watch: [useAuth().activeId] })
const { data: jobs } = await useAsyncData<any>('jobs-simple', () => api.get('/api/jobs', { limit: 100 }), { watch: [useAuth().activeId] })
const modal = ref(false)
const editing = ref<string | null>(null)
const form = reactive({ name: '', type: 'RUN_FAILED', channel: 'WEBHOOK', target: '', enabled: true, threshold: 1, jobId: '' })
const icons: any = { WEBHOOK: Webhook, EMAIL: Mail, SLACK: Hash }
function openCreate() { editing.value = null; Object.assign(form, { name: '', type: 'RUN_FAILED', channel: 'WEBHOOK', target: '', enabled: true, threshold: 1, jobId: '' }); modal.value = true }
function openEdit(a: any) { editing.value = a.id; Object.assign(form, { name: a.name, type: a.type, channel: a.channel, target: a.target, enabled: a.enabled, threshold: a.threshold, jobId: a.jobId || '' }); modal.value = true }
async function save() {
  try {
    const payload = { ...form, jobId: form.jobId || null }
    if (editing.value) await api.patch(`/api/alerts/${editing.value}`, payload)
    else await api.post('/api/alerts', payload)
    toast.success(editing.value ? 'Alert updated' : 'Alert rule created')
    modal.value = false
    await refresh()
  } catch {}
}
async function toggle(a: any) {
  await api.patch(`/api/alerts/${a.id}`, { enabled: !a.enabled })
  a.enabled = !a.enabled
  toast.success(a.enabled ? 'Rule enabled' : 'Rule paused')
}
async function remove(id: string) {
  await api.del(`/api/alerts/${id}`)
  toast.success('Alert rule deleted')
  await refresh()
}
</script>

<template>
  <div>
    <PageHeader eyebrow="Incident response" title="Alert rules" subtitle="Route the failures that matter, straight to the right channel.">
      <template #actions>
        <button class="btn btn-ghost btn-sm" @click="refresh()"><RefreshCw :size="15" :class="{ 'animate-spin': pending }" /></button>
        <button v-if="auth.can('alert:create')" class="btn btn-primary btn-sm gap-2" @click="openCreate"><Plus :size="16" /> New rule</button>
      </template>
    </PageHeader>

    <div v-if="pending && !data" class="grid gap-4 md:grid-cols-2"><div v-for="n in 4" :key="n" class="skeleton h-44 rounded-2xl" /></div>
    <div v-else class="grid gap-4 md:grid-cols-2">
      <div v-for="a in data || []" :key="a.id" class="card card-hover border border-base-200 bg-base-100">
        <div class="card-body">
          <div class="flex items-start justify-between gap-3">
            <div class="flex items-center gap-3">
              <span class="grid size-11 place-items-center rounded-xl" :class="a.enabled ? 'bg-primary/10 text-primary' : 'bg-base-200 text-base-content/40'"><component :is="icons[a.channel] || BellRing" :size="21" /></span>
              <div><h3 class="card-title text-base">{{ a.name }}</h3><p class="text-xs text-base-content/45">{{ titleCase(a.type) }} · {{ titleCase(a.channel) }}</p></div>
            </div>
            <input v-if="auth.can('alert:update')" type="checkbox" class="toggle toggle-primary toggle-sm" :checked="a.enabled" :disabled="!auth.can('alert:update')" @change="toggle(a)" />
          </div>
          <div class="mt-2 space-y-1.5 text-xs">
            <div class="flex justify-between gap-3"><span class="text-base-content/45">Target</span><span class="max-w-48 truncate font-mono">{{ a.target }}</span></div>
            <div class="flex justify-between"><span class="text-base-content/45">Applies to</span><span class="font-semibold">{{ a.job?.name || 'All jobs' }}</span></div>
            <div class="flex justify-between"><span class="text-base-content/45">Threshold</span><span>{{ a.threshold }} failure{{ a.threshold > 1 ? 's' : '' }}</span></div>
            <div class="flex justify-between"><span class="text-base-content/45">Deliveries</span><span class="badge badge-ghost badge-sm">{{ a._count.deliveries }}</span></div>
          </div>
          <div class="card-actions mt-3 justify-end gap-1">
            <button v-if="auth.can('alert:update')" class="btn btn-ghost btn-sm btn-circle" @click="openEdit(a)"><Pencil :size="15" /></button>
            <button v-if="auth.can('alert:delete')" class="btn btn-ghost btn-sm btn-circle text-error" @click="remove(a.id)"><Trash2 :size="15" /></button>
          </div>
          <div v-if="!auth.can('alert:update')" class="mt-2 text-[11px] text-base-content/45">{{ auth.can('alert:create') ? 'Editing requires an admin' : 'Read-only access' }}</div>
        </div>
      </div>
      <NuxtLink to="/docs#webhooks" class="card card-hover border border-dashed border-primary/40 bg-primary/5">
        <div class="card-body items-center justify-center py-10 text-center"><Zap :size="28" class="text-primary" /><h3 class="card-title text-base">Need webhook details?</h3><p class="max-w-xs text-sm text-base-content/55">Read the delivery format in the API docs.</p></div>
      </NuxtLink>
    </div>

    <dialog class="modal" :class="{ 'modal-open': modal }">
      <div class="modal-box max-w-lg">
        <h3 class="text-xl font-extrabold">{{ editing ? 'Edit alert rule' : 'New alert rule' }}</h3>
        <p class="mt-1 text-sm text-base-content/50">Choose what triggers it and where to deliver.</p>
        <form class="mt-5 grid gap-3 sm:grid-cols-2" @submit.prevent="save">
          <label class="form-control sm:col-span-2"><span class="label-text text-xs font-bold uppercase tracking-wider">Rule name</span><input v-model="form.name" class="input input-sm" placeholder="Notify on backup failure" required /></label>
          <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Event type</span><select v-model="form.type" class="select select-sm"><option v-for="t in ALERT_TYPES" :key="t" :value="t">{{ titleCase(t) }}</option></select></label>
          <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Channel</span><select v-model="form.channel" class="select select-sm"><option v-for="c in CHANNELS" :key="c" :value="c">{{ titleCase(c) }}</option></select></label>
          <label class="form-control sm:col-span-2"><span class="label-text text-xs font-bold uppercase tracking-wider">Webhook URL</span><input v-model="form.target" class="input input-sm" placeholder="https://hooks.slack.com/services/…" required /></label>
          <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Job</span><select v-model="form.jobId" class="select select-sm"><option value="">All jobs</option><option v-for="j in jobs?.jobs || []" :key="j.id" :value="j.id">{{ j.name }}</option></select></label>
          <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Consecutive failures</span><input v-model.number="form.threshold" type="number" min="1" max="1000" class="input input-sm" /></label>
          <label class="flex items-center gap-2 sm:col-span-2"><input v-model="form.enabled" type="checkbox" class="toggle toggle-primary toggle-sm" /><span class="text-sm">Rule enabled</span></label>
          <div class="modal-action sm:col-span-2"><button type="button" class="btn btn-ghost" @click="modal = false">Cancel</button><button class="btn btn-primary" type="submit"><CircleCheckBig :size="16" /> Save rule</button></div>
        </form>
      </div>
    </dialog>
  </div>
</template>
