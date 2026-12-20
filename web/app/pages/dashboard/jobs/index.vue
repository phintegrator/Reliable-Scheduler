<script setup lang="ts">
import {
  Plus, Search, Play, Pencil, Trash2, MoreHorizontal, Clock3, Terminal,
  RefreshCw, ListFilter, ChevronLeft, ChevronRight, CircleCheckBig,
} from '@lucide/vue'
import { CATCH_UP_POLICIES } from '~~/shared/constants'
import { detectLocalTimezone, schedulePreview } from '~/utils/schedule'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Jobs' })
useHead({ title: 'Jobs' })
const api = useApi()
const auth = useAuth()
const toast = useToast()
const search = ref('')
const enabled = ref('')
const projectId = ref('')
const page = ref(1)
const createOpen = ref(false)
const editing = ref<any>(null)
const confirmId = ref('')
const saving = ref(false)
const saveError = ref('')

const { data, pending, refresh } = await useAsyncData<any>(
  () => `jobs-${page.value}-${search.value}-${enabled.value}-${projectId.value}-${useAuth().activeId.value}`,
  () => api.get('/api/jobs', { page: page.value, search: search.value, enabled: enabled.value, projectId: projectId.value }),
  { watch: [page, search, enabled, projectId, useAuth().activeId] },
)
const { data: projects } = await useAsyncData<any[]>('projects', () => api.get('/api/projects'), { watch: [useAuth().activeId] })

const form = reactive({
  name: '', description: '', schedule: '0 * * * *', timezone: 'UTC', command: '',
  workingDir: '', timeoutSec: 300, retries: 2, retryDelaySec: 60, catchUpPolicy: 'RUN_ONCE', tags: '', enabled: true, projectId: '',
})
const scheduleError = computed(() => schedulePreview(form.schedule, form.timezone).error)
function resetForm() {
  Object.assign(form, { name: '', description: '', schedule: '0 * * * *', timezone: detectLocalTimezone(), command: '', workingDir: '', timeoutSec: 300, retries: 2, retryDelaySec: 60, catchUpPolicy: 'RUN_ONCE', tags: '', enabled: true, projectId: '' })
  editing.value = null
  saveError.value = ''
}
function openCreate() { resetForm(); createOpen.value = true }
function openEdit(job: any) {
  saveError.value = ''
  editing.value = job.id
  Object.assign(form, {
    name: job.name, description: job.description || '', schedule: job.schedule, timezone: job.timezone,
    command: job.command, workingDir: job.workingDir || '', timeoutSec: job.timeoutSec, retries: job.retries, retryDelaySec: job.retryDelaySec,
    catchUpPolicy: job.catchUpPolicy, tags: JSON.parse(job.tags || '[]').join(', '), enabled: job.enabled, projectId: job.projectId || '',
  })
  createOpen.value = true
}
async function save() {
  if (saving.value) return
  saveError.value = schedulePreview(form.schedule, form.timezone).error
  if (saveError.value) return
  saving.value = true
  try {
    const payload = { ...form, tags: form.tags.split(',').map(t => t.trim()).filter(Boolean), projectId: form.projectId || null }
    if (editing.value) await api.patch(`/api/jobs/${editing.value}`, payload)
    else await api.post('/api/jobs', payload)
    toast.success(editing.value ? 'Job updated' : 'Job created')
    createOpen.value = false
    await refresh()
  } catch (error: any) { saveError.value = error?.data?.data?.message || error?.data?.statusMessage || 'Could not save job configuration.' }
  finally { saving.value = false }
}
async function trigger(id: string) {
  await api.post(`/api/jobs/${id}/trigger`)
  toast.success('Run queued for an execution agent')
  await refresh()
}
async function remove() {
  await api.del(`/api/jobs/${confirmId.value}`)
  confirmId.value = ''
  toast.success('Job deleted')
  await refresh()
}
watch([search, enabled, projectId], () => { page.value = 1 })
let timer: ReturnType<typeof setInterval>
onMounted(() => { timer = setInterval(() => { if (!pending.value && !createOpen.value) void refresh() }, 10000) })
onUnmounted(() => clearInterval(timer))
</script>

<template>
  <div>
    <PageHeader eyebrow="Automation" title="Jobs" subtitle="Every schedule your team owns, in one place.">
      <template #actions>
        <button class="btn btn-ghost btn-sm gap-2" @click="refresh()"><RefreshCw :size="15" :class="{ 'animate-spin': pending }" /></button>
        <button v-if="auth.can('job:create')" class="btn btn-primary btn-sm gap-2" @click="openCreate"><Plus :size="16" /> New job</button>
      </template>
    </PageHeader>

    <div class="card mb-5 border border-base-200 bg-base-100">
      <div class="card-body flex-col gap-3 p-4 sm:flex-row sm:items-center">
        <label class="input input-sm w-full sm:max-w-xs"><Search :size="16" class="text-base-content/40" /><input v-model="search" placeholder="Search jobs, commands…" /></label>
        <select v-model="enabled" class="select select-sm w-full sm:w-auto"><option value="">All states</option><option value="true">Enabled</option><option value="false">Paused</option></select>
        <select v-model="projectId" class="select select-sm w-full sm:w-auto"><option value="">All projects</option><option v-for="p in projects || []" :key="p.id" :value="p.id">{{ p.name }}</option></select>
        <div class="ml-auto flex items-center gap-2 text-xs text-base-content/50"><ListFilter :size="15" /> {{ data?.total || 0 }} jobs</div>
      </div>
    </div>

    <div class="card border border-base-200 bg-base-100">
      <div class="card-body p-0">
        <div v-if="pending && !data" class="space-y-2 p-5"><div v-for="n in 6" :key="n" class="skeleton h-14 rounded-xl" /></div>
        <div v-else class="overflow-x-auto">
          <table class="table table-sm">
            <thead><tr><th>Job</th><th>Schedule</th><th>Last result</th><th>Runs</th><th>Alerts</th><th class="text-right">Actions</th></tr></thead>
            <tbody>
              <tr v-for="job in data?.jobs || []" :key="job.id" class="hover">
                <td>
                  <div class="flex items-center gap-3">
                    <span class="grid size-9 shrink-0 place-items-center rounded-lg" :class="job.enabled ? 'bg-primary/10 text-primary' : 'bg-base-200 text-base-content/40'"><Terminal :size="17" /></span>
                    <div class="min-w-0">
                      <NuxtLink :to="`/dashboard/jobs/${job.id}`" class="block max-w-52 truncate font-mono text-sm font-bold hover:underline">{{ job.name }}</NuxtLink>
                      <div class="max-w-52 truncate text-[11px] text-base-content/45">{{ job.description || job.command }}</div>
                    </div>
                    <span v-if="job.command === 'ingested-run'" class="badge badge-outline badge-sm">Client managed</span>
                    <span v-else-if="!job.enabled" class="badge badge-ghost badge-sm">Paused</span>
                  </div>
                </td>
                <td><div class="flex items-center gap-1.5 text-xs"><Clock3 :size="13" class="text-base-content/35" /><span>{{ job.command === 'ingested-run' ? (job.id.startsWith('local_') ? job.schedule : 'External schedule') : cronDescription(job.schedule) }}</span></div><div v-if="job.command !== 'ingested-run'" class="mt-1 text-xs text-base-content/60">{{ job.timezone }} <code class="ml-1 text-[10px]">{{ job.schedule }}</code></div></td>
                <td><StatusBadge v-if="job.runs?.[0]" :status="job.runs[0].status" /><span v-else class="text-xs text-base-content/35">Never run</span></td>
                <td class="text-xs tabular-nums">{{ job._count.runs }}</td>
                <td><span class="badge badge-ghost badge-sm">{{ job._count.alerts }}</span></td>
                <td>
                  <div v-if="job.command !== 'ingested-run'" class="flex justify-end gap-1">
                    <button v-if="auth.can('run:create')" class="btn btn-ghost btn-xs btn-circle tooltip tooltip-left" data-tip="Run now" @click="trigger(job.id)"><Play :size="15" /></button>
                    <button v-if="auth.can('job:update') && job.command !== 'ingested-run'" class="btn btn-ghost btn-xs btn-circle tooltip tooltip-left" data-tip="Edit job" @click="openEdit(job)"><Pencil :size="15" /></button>
                    <button v-if="auth.can('job:delete') && job.command !== 'ingested-run'" class="btn btn-ghost btn-xs btn-circle text-error tooltip tooltip-left" data-tip="Delete job" @click="confirmId = job.id"><Trash2 :size="15" /></button>
                  </div>
                  <span v-else class="block text-right text-xs text-base-content/50">Managed on client</span>
                </td>
              </tr>
              <tr v-if="!data?.jobs?.length"><td colspan="6" class="py-12 text-center"><CircleCheckBig :size="30" class="mx-auto text-success/50" /><p class="mt-2 text-sm text-base-content/50">No jobs found. Create one or change your filters.</p></td></tr>
            </tbody>
          </table>
        </div>
        <div v-if="data && data.pages > 1" class="flex items-center justify-between border-t border-base-200 p-3">
          <span class="text-xs text-base-content/50">Page {{ data.page }} of {{ data.pages }}</span>
          <div class="join"><button class="btn join-item btn-sm" :disabled="page <= 1" @click="page--"><ChevronLeft :size="15" /></button><button class="btn join-item btn-sm" :disabled="page >= data.pages" @click="page++"><ChevronRight :size="15" /></button></div>
        </div>
      </div>
    </div>

    <dialog class="modal" :class="{ 'modal-open': createOpen }">
      <div class="modal-box max-w-3xl">
        <div class="flex items-center justify-between"><h3 class="text-xl font-extrabold">{{ editing ? 'Edit job' : 'Create a job' }}</h3><button class="btn btn-ghost btn-sm btn-circle" @click="createOpen = false">✕</button></div>
        <p class="mt-1 text-sm text-base-content/50">Define what runs, when it runs, and how failures are handled.</p>
        <form class="mt-5 grid gap-4 sm:grid-cols-2" @submit.prevent="save">
          <fieldset class="fieldset"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Job name</legend><input v-model="form.name" class="input w-full" placeholder="nightly-backup" required /></fieldset>
          <fieldset class="fieldset"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Project</legend><select v-model="form.projectId" class="select w-full"><option value="">Unassigned</option><option v-for="p in projects || []" :key="p.id" :value="p.id">{{ p.name }}</option></select></fieldset>
          <fieldset class="fieldset sm:col-span-2"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Description</legend><input v-model="form.description" class="input w-full" placeholder="What does this job do?" /></fieldset>
          <ScheduleEditor v-if="createOpen" :key="editing || 'new'" v-model="form.schedule" v-model:timezone="form.timezone" class="sm:col-span-2" />
          <fieldset class="fieldset sm:col-span-2"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Command</legend><input v-model="form.command" class="input w-full font-mono" placeholder="powershell.exe -File C:\scripts\backup.ps1" required /></fieldset>
          <fieldset class="fieldset sm:col-span-2"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Working directory</legend><input v-model="form.workingDir" class="input w-full font-mono" placeholder="C:\scripts" /></fieldset>
          <fieldset class="fieldset"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Timeout (seconds)</legend><input v-model.number="form.timeoutSec" type="number" min="1" class="input w-full" /></fieldset>
          <fieldset class="fieldset"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Retries</legend><input v-model.number="form.retries" type="number" min="0" max="10" class="input w-full" /></fieldset><fieldset class="fieldset"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Retry delay (seconds)</legend><input v-model.number="form.retryDelaySec" type="number" min="0" max="86400" class="input w-full" /></fieldset>
          <fieldset class="fieldset"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Catch-up policy</legend><select v-model="form.catchUpPolicy" class="select w-full"><option v-for="p in CATCH_UP_POLICIES" :key="p" :value="p">{{ titleCase(p) }}</option></select></fieldset>
          <fieldset class="fieldset"><legend class="fieldset-legend text-xs font-bold uppercase tracking-wider">Tags</legend><input v-model="form.tags" class="input w-full" placeholder="backup, critical" /></fieldset>
          <label class="flex items-center gap-3 sm:col-span-2"><input v-model="form.enabled" type="checkbox" class="toggle toggle-primary" /><span class="text-sm font-medium">Job enabled</span></label>
          <div v-if="saveError" class="alert alert-error sm:col-span-2" role="alert">{{ saveError }}</div>
          <div class="modal-action sm:col-span-2 flex-wrap"><p v-if="scheduleError" class="mr-auto self-center text-xs text-error" role="status">Correct the schedule before saving.</p><button type="button" class="btn btn-ghost" :disabled="saving" @click="createOpen = false">Cancel</button><button type="submit" class="btn btn-primary" :disabled="saving || !!scheduleError"><span v-if="saving" class="loading loading-spinner loading-sm" />{{ saving ? 'Saving…' : editing ? 'Save changes' : 'Create job' }}</button></div>
        </form>
      </div>
    </dialog>

    <dialog class="modal" :class="{ 'modal-open': !!confirmId }">
      <div class="modal-box max-w-sm">
        <h3 class="text-lg font-extrabold">Delete this job?</h3>
        <p class="py-3 text-sm text-base-content/60">Its entire run history will be removed. This cannot be undone.</p>
        <div class="modal-action"><button class="btn btn-ghost" @click="confirmId = ''">Cancel</button><button class="btn btn-error" @click="remove">Delete job</button></div>
      </div>
    </dialog>
  </div>
</template>
