<script setup lang="ts">
import {
  ArrowLeft, Play, Pause, Trash2, Clock3, Terminal, CircleCheckBig, CircleX,
  Timer, Settings2, ScrollText, Activity, Gauge, RefreshCw, ExternalLink,
} from '@lucide/vue'
import { schedulePreview } from '~/utils/schedule'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Job details' })
useHead({ title: 'Job details' })
const route = useRoute()
const api = useApi()
const auth = useAuth()
const toast = useToast()
const id = String(route.params.id)
const tab = ref<'overview' | 'runs' | 'settings'>('overview')
const { data, pending, refresh } = await useAsyncData<any>(`job-${id}`, () => api.get(`/api/jobs/${id}`), { deep: true })
const confirm = ref(false)
const saving = ref(false)
const saveError = ref('')
const scheduleError = computed(() => data.value ? schedulePreview(data.value.schedule, data.value.timezone).error : '')

async function toggle() {
  await api.patch(`/api/jobs/${id}`, { enabled: !data.value.enabled })
  toast.success(data.value.enabled ? 'Job paused' : 'Job enabled')
  await refresh()
}
async function trigger() {
  await api.post(`/api/jobs/${id}/trigger`)
  toast.success('Manual run queued')
  await refresh()
}
async function saveSettings() {
  if (saving.value) return
  const j = data.value
  saveError.value = schedulePreview(j.schedule, j.timezone).error
  if (saveError.value) return
  saving.value = true
  try {
    await api.patch(`/api/jobs/${id}`, {
    name: j.name, description: j.description, schedule: j.schedule, timezone: j.timezone,
    command: j.command, workingDir: j.workingDir, timeoutSec: j.timeoutSec, retries: j.retries, retryDelaySec: j.retryDelaySec,
    catchUpPolicy: j.catchUpPolicy, tags: Array.isArray(j.tags) ? j.tags : JSON.parse(j.tags || '[]'),
    })
    toast.success('Settings saved')
    await refresh()
  } catch (error: any) { saveError.value = error?.data?.data?.message || error?.data?.statusMessage || 'Could not save job configuration.' }
  finally { saving.value = false }
}
async function remove() {
  await api.del(`/api/jobs/${id}`)
  toast.success('Job deleted')
  await navigateTo('/dashboard/jobs')
}
</script>

<template>
  <div>
    <div class="mb-4"><NuxtLink to="/dashboard/jobs" class="btn btn-ghost btn-sm gap-1"><ArrowLeft :size="15" /> All jobs</NuxtLink></div>
    <div v-if="pending && !data" class="skeleton h-96 rounded-2xl" />
    <template v-else-if="data">
      <PageHeader :eyebrow="data.project?.name || 'Unassigned project'" :title="data.name" :subtitle="data.description || data.command">
        <template v-if="data.command !== 'ingested-run'" #actions>
          <button v-if="auth.can('job:update')" class="btn btn-outline btn-sm gap-2" @click="toggle"><component :is="data.enabled ? Pause : Play" :size="15" /> {{ data.enabled ? 'Pause' : 'Enable' }}</button>
          <button v-if="auth.can('run:create')" class="btn btn-primary btn-sm gap-2" @click="trigger"><Play :size="15" /> Run now</button>
          <button v-if="auth.can('job:delete')" class="btn btn-ghost btn-sm btn-circle text-error" @click="confirm = true"><Trash2 :size="16" /></button>
        </template>
      </PageHeader>

      <div class="mb-5 flex flex-wrap gap-2">
        <span class="badge badge-outline gap-1"><Clock3 :size="13" /> {{ data.command === 'ingested-run' ? (data.id.startsWith('local_') ? data.schedule : 'External schedule') : cronDescription(data.schedule) }}</span>
        <span v-if="data.command !== 'ingested-run'" class="badge badge-ghost font-mono">{{ data.schedule }}</span>
        <span v-if="data.command !== 'ingested-run'" class="badge badge-ghost">{{ data.timezone }}</span>
        <span v-for="t in data.tags" :key="t" class="badge badge-primary badge-outline">#{{ t }}</span>
        <span class="badge" :class="data.enabled ? 'badge-success' : 'badge-ghost'">{{ data.enabled ? 'Enabled' : 'Paused' }}</span>
      </div>

      <div class="tabs tabs-bordered mb-5">
        <button class="tab gap-2" :class="{ 'tab-active': tab === 'overview' }" @click="tab = 'overview'"><Activity :size="16" /> Overview</button>
        <button class="tab gap-2" :class="{ 'tab-active': tab === 'runs' }" @click="tab = 'runs'"><ScrollText :size="16" /> Runs <span class="badge badge-sm">{{ data.stats.total }}</span></button>
        <button v-if="data.command !== 'ingested-run' && auth.can('job:update')" class="tab gap-2" :class="{ 'tab-active': tab === 'settings' }" @click="tab = 'settings'"><Settings2 :size="16" /> Settings</button>
      </div>

      <template v-if="tab === 'overview'">
        <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-title text-xs">Total runs</div><div class="stat-value text-3xl">{{ data.stats.total }}</div><div class="stat-desc">all time</div></div>
          <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-title text-xs">Success rate</div><div class="stat-value text-3xl text-success">{{ data.stats.successRate }}%</div><div class="stat-desc">{{ data.stats.success }} succeeded</div></div>
          <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-title text-xs">Failures</div><div class="stat-value text-3xl text-error">{{ data.stats.failed }}</div><div class="stat-desc">failed or timed out</div></div>
          <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-title text-xs">Avg duration</div><div class="stat-value text-3xl">{{ formatDuration(data.stats.avgDurationMs) }}</div><div class="stat-desc">per run</div></div>
        </div>

        <div class="mt-5 grid gap-5 lg:grid-cols-3">
          <div v-if="data.command === 'ingested-run'" class="card border border-base-200 bg-base-100 lg:col-span-2"><div class="card-body"><h2 class="card-title text-lg">Client managed job</h2><p class="text-sm">{{ data.description }}</p><p class="text-sm text-base-content/60">Open the Windows client to edit its schedule or run it manually.</p></div></div>
          <div v-else class="card border border-base-200 bg-base-100 lg:col-span-2">
            <div class="card-body">
              <h2 class="card-title text-lg">Configuration</h2>
              <div class="grid gap-3 sm:grid-cols-2">
                <div class="rounded-xl bg-base-200/50 p-3"><div class="text-[10px] font-bold uppercase tracking-wider text-base-content/40">Command</div><div class="mt-1 break-all font-mono text-xs">{{ data.command }}</div></div>
                <div class="rounded-xl bg-base-200/50 p-3"><div class="text-[10px] font-bold uppercase tracking-wider text-base-content/40">Working directory</div><div class="mt-1 break-all font-mono text-xs">{{ data.workingDir || '—' }}</div></div>
                <div class="rounded-xl bg-base-200/50 p-3 flex items-center gap-3"><Gauge :size="18" class="text-primary" /><div><div class="text-[10px] font-bold uppercase tracking-wider text-base-content/40">Timeout</div><div class="text-sm font-semibold">{{ data.timeoutSec }}s</div></div></div>
                <div class="rounded-xl bg-base-200/50 p-3 flex items-center gap-3"><RefreshCw :size="18" class="text-secondary" /><div><div class="text-[10px] font-bold uppercase tracking-wider text-base-content/40">Retries</div><div class="text-sm font-semibold">{{ data.retries }} × {{ data.retryDelaySec }}s</div></div></div>
                <div class="rounded-xl bg-base-200/50 p-3 flex items-center gap-3"><Timer :size="18" class="text-info" /><div><div class="text-[10px] font-bold uppercase tracking-wider text-base-content/40">Catch-up policy</div><div class="text-sm font-semibold">{{ titleCase(data.catchUpPolicy) }}</div></div></div>
                <div class="rounded-xl bg-base-200/50 p-3 flex items-center gap-3"><Terminal :size="18" class="text-accent" /><div><div class="text-[10px] font-bold uppercase tracking-wider text-base-content/40">Alert rules</div><div class="text-sm font-semibold">{{ data.alerts.length }}</div></div></div>
              </div>
            </div>
          </div>
          <div class="card border border-base-200 bg-base-100">
            <div class="card-body">
              <h2 class="card-title text-lg">Health</h2>
              <div class="radial-progress my-2 text-success" :style="{ '--value': data.stats.successRate }"><span class="text-lg font-extrabold">{{ data.stats.successRate }}%</span></div>
              <div class="space-y-2 text-sm">
                <div class="flex justify-between"><span class="text-base-content/50">Succeeded</span><span class="flex items-center gap-1 font-bold text-success"><CircleCheckBig :size="15" />{{ data.stats.success }}</span></div>
                <div class="flex justify-between"><span class="text-base-content/50">Failed</span><span class="flex items-center gap-1 font-bold text-error"><CircleX :size="15" />{{ data.stats.failed }}</span></div>
              </div>
            </div>
          </div>
        </div>

        <div class="card mt-5 border border-base-200 bg-base-100">
          <div class="card-body p-0">
            <div class="px-5 pt-5"><h2 class="card-title text-lg">Last 25 runs</h2></div>
            <div class="overflow-x-auto">
              <table class="table table-sm"><thead><tr><th>Status</th><th>Trigger</th><th>Started</th><th>Duration</th><th>Attempts</th><th /></tr></thead>
                <tbody><tr v-for="r in data.runs" :key="r.id" class="hover"><td><StatusBadge :status="r.status" /></td><td class="text-xs">{{ titleCase(r.trigger) }}</td><td class="text-xs">{{ formatDate(r.startedAt || r.scheduledAt) }}</td><td class="text-xs tabular-nums">{{ formatDuration(r.durationMs) }}</td><td class="text-xs">{{ r.attempts }}</td><td><NuxtLink :to="`/dashboard/runs/${r.id}`" class="btn btn-ghost btn-xs"><ExternalLink :size="14" /></NuxtLink></td></tr></tbody>
              </table>
            </div>
          </div>
        </div>
      </template>

      <template v-else-if="tab === 'runs'">
        <div class="card border border-base-200 bg-base-100">
          <div class="card-body p-0">
            <div class="overflow-x-auto">
              <table class="table table-sm"><thead><tr><th>ID</th><th>Status</th><th>Trigger</th><th>Scheduled</th><th>Duration</th><th>Exit</th><th /></tr></thead>
                <tbody><tr v-for="r in data.runs" :key="r.id" class="hover"><td class="font-mono text-[11px]">{{ r.id.slice(0, 10) }}</td><td><StatusBadge :status="r.status" /></td><td class="text-xs">{{ titleCase(r.trigger) }}</td><td class="text-xs">{{ formatDate(r.scheduledAt) }}</td><td class="text-xs">{{ formatDuration(r.durationMs) }}</td><td class="font-mono text-xs">{{ r.exitCode ?? '—' }}</td><td><NuxtLink :to="`/dashboard/runs/${r.id}`" class="btn btn-ghost btn-xs btn-circle"><ExternalLink :size="14" /></NuxtLink></td></tr></tbody>
              </table>
            </div>
          </div>
        </div>
      </template>

      <template v-else>
        <div class="card max-w-3xl border border-base-200 bg-base-100">
          <div class="card-body">
            <h2 class="card-title text-lg">Job settings</h2>
            <div class="mt-3 grid gap-3 sm:grid-cols-2">
              <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Name</span><input v-model="data.name" class="input input-sm" /></label>
              <ScheduleEditor :key="id" v-model="data.schedule" v-model:timezone="data.timezone" class="sm:col-span-2" />
              <label class="form-control sm:col-span-2"><span class="label-text text-xs font-bold uppercase tracking-wider">Description</span><input v-model="data.description" class="input input-sm" /></label>
              <label class="form-control sm:col-span-2"><span class="label-text text-xs font-bold uppercase tracking-wider">Command</span><input v-model="data.command" class="input input-sm font-mono" /></label>
              <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Timeout (s)</span><input v-model.number="data.timeoutSec" type="number" class="input input-sm" /></label>
              <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Retries</span><input v-model.number="data.retries" type="number" class="input input-sm" /></label>
              <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Retry delay (s)</span><input v-model.number="data.retryDelaySec" type="number" min="0" class="input input-sm" /></label><label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Catch-up</span><select v-model="data.catchUpPolicy" class="select select-sm"><option>RUN_ONCE</option><option>SKIP</option><option>ALWAYS</option></select></label>
            </div>
            <div v-if="saveError" class="alert alert-error" role="alert">{{ saveError }}</div>
            <div class="card-actions mt-4 items-center"><p v-if="scheduleError" class="mr-auto text-xs text-error" role="status">Correct the schedule before saving.</p><button class="btn btn-primary btn-sm" :disabled="saving || !!scheduleError" @click="saveSettings"><span v-if="saving" class="loading loading-spinner loading-sm" />{{ saving ? 'Saving…' : 'Save changes' }}</button></div>
          </div>
        </div>
      </template>
    </template>

    <dialog class="modal" :class="{ 'modal-open': confirm }">
      <div class="modal-box max-w-sm"><h3 class="text-lg font-extrabold">Delete job?</h3><p class="py-3 text-sm text-base-content/60">All run history for this job will be deleted permanently.</p><div class="modal-action"><button class="btn btn-ghost" @click="confirm = false">Cancel</button><button class="btn btn-error" @click="remove">Delete</button></div></div>
    </dialog>
  </div>
</template>
