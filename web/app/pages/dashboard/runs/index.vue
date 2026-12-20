<script setup lang="ts">
import { Search, RefreshCw, ChevronLeft, ChevronRight, Download, ScrollText, CircleAlert, CircleCheckBig, Timer, Filter } from '@lucide/vue'
import { RUN_STATUSES } from '~~/shared/constants'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Run history' })
useHead({ title: 'Run history' })
const api = useApi()
const toast = useToast()
const search = ref('')
const status = ref('')
const page = ref(1)
const { data, pending, refresh } = await useAsyncData<any>(
  () => `runs-${page.value}-${search.value}-${status.value}-${useAuth().activeId.value}`,
  () => api.get('/api/runs', { page: page.value, search: search.value, status: status.value }),
  { watch: [page, search, status, useAuth().activeId] },
)
watch([search, status], () => { page.value = 1 })
let timer: ReturnType<typeof setInterval>
onMounted(() => { timer = setInterval(() => { if (!pending.value) void refresh() }, 10000) })
onUnmounted(() => clearInterval(timer))

function exportCsv() {
  const rows = data.value?.runs || []
  if (!rows.length) { toast.warning('Nothing to export'); return }
  const header = ['id', 'job', 'status', 'trigger', 'exitCode', 'durationMs', 'createdAt']
  const lines = rows.map((r: any) => [r.id, `"${r.job.name}"`, r.status, r.trigger, r.exitCode ?? '', r.durationMs ?? '', r.createdAt].join(','))
  const blob = new Blob([[header.join(','), ...lines].join('\n')], { type: 'text/csv' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a'); a.href = url; a.download = 'cadence-runs.csv'; a.click(); URL.revokeObjectURL(url)
  toast.success(`Exported ${rows.length} runs`)
}
const statusBadge: Record<string, string> = {
  SUCCESS: 'badge-success', FAILED: 'badge-error', TIMEOUT: 'badge-warning',
  SKIPPED: 'badge-ghost', INTERRUPTED: 'badge-secondary', RUNNING: 'badge-info', QUEUED: 'badge-ghost',
}
</script>

<template>
  <div>
    <PageHeader eyebrow="Observability" title="Run history" subtitle="Every attempt, every outcome — searchable and exportable.">
      <template #actions>
        <button class="btn btn-outline btn-sm gap-2" @click="exportCsv"><Download :size="15" /> Export CSV</button>
        <button class="btn btn-ghost btn-sm" @click="refresh()"><RefreshCw :size="15" :class="{ 'animate-spin': pending }" /></button>
      </template>
    </PageHeader>

    <div class="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
      <button v-for="item in [
        { key: '', label: 'All runs', icon: ScrollText, cls: 'text-primary' },
        { key: 'SUCCESS', label: 'Success', icon: CircleCheckBig, cls: 'text-success' },
        { key: 'FAILED', label: 'Failed', icon: CircleAlert, cls: 'text-error' },
        { key: 'TIMEOUT', label: 'Timeout', icon: Timer, cls: 'text-warning' },
      ]" :key="item.key" class="card card-hover border p-3 text-left" :class="status === item.key ? 'border-primary bg-primary/5' : 'border-base-200 bg-base-100'" @click="status = item.key">
        <div class="flex items-center justify-between"><component :is="item.icon" :size="19" :class="item.cls" /><span class="text-2xl font-extrabold tabular-nums">{{ item.key ? (data?.statusCounts?.[item.key] || 0) : (data?.total || 0) }}</span></div>
        <div class="mt-1 text-xs font-semibold">{{ item.label }}</div>
      </button>
    </div>

    <div class="card mb-5 border border-base-200 bg-base-100">
      <div class="card-body flex-col gap-3 p-4 sm:flex-row sm:items-center">
        <label class="input input-sm w-full sm:max-w-sm"><Search :size="16" class="text-base-content/40" /><input v-model="search" placeholder="Search by job name…" /></label>
        <select v-model="status" class="select select-sm w-full sm:w-auto"><option value="">All statuses</option><option v-for="s in RUN_STATUSES" :key="s" :value="s">{{ titleCase(s) }}</option></select>
        <div class="ml-auto flex items-center gap-2 text-xs text-base-content/50"><Filter :size="15" /> {{ data?.total || 0 }} results</div>
      </div>
    </div>

    <div class="card border border-base-200 bg-base-100">
      <div class="card-body p-0">
        <div v-if="pending && !data" class="space-y-2 p-5"><div v-for="n in 8" :key="n" class="skeleton h-11 rounded-lg" /></div>
        <div v-else class="overflow-x-auto">
          <table class="table table-sm">
            <thead><tr><th>Job</th><th>Status</th><th>Trigger</th><th>Scheduled</th><th>Duration</th><th>Exit code</th><th>Attempts</th><th /></tr></thead>
            <tbody>
              <tr v-for="run in data?.runs || []" :key="run.id" class="hover">
                <td><NuxtLink :to="`/dashboard/runs/${run.id}`" class="font-mono text-xs font-semibold hover:underline">{{ run.job.name }}</NuxtLink><div class="font-mono text-[10px] text-base-content/35">{{ run.id.slice(0, 12) }}</div></td>
                <td><StatusBadge :status="run.status" /></td>
                <td><span class="badge badge-ghost badge-sm">{{ titleCase(run.trigger) }}</span></td>
                <td class="text-xs text-base-content/60">{{ formatDate(run.scheduledAt) }}</td>
                <td class="text-xs tabular-nums">{{ formatDuration(run.durationMs) }}</td>
                <td><code class="text-xs" :class="run.exitCode === 0 ? 'text-success' : 'text-error'">{{ run.exitCode ?? '—' }}</code></td>
                <td class="text-xs">{{ run.attempts }}</td>
                <td><NuxtLink :to="`/dashboard/runs/${run.id}`" class="btn btn-ghost btn-xs">View</NuxtLink></td>
              </tr>
              <tr v-if="!data?.runs?.length"><td colspan="8" class="py-12 text-center text-sm text-base-content/50">No runs match these filters.</td></tr>
            </tbody>
          </table>
        </div>
        <div v-if="data && data.pages > 1" class="flex items-center justify-between border-t border-base-200 p-3">
          <span class="text-xs text-base-content/50">Page {{ data.page }} of {{ data.pages }} · {{ data.total }} runs</span>
          <div class="join"><button class="btn join-item btn-sm" :disabled="page <= 1" @click="page--"><ChevronLeft :size="15" /></button><button class="btn join-item btn-sm" :disabled="page >= data.pages" @click="page++"><ChevronRight :size="15" /></button></div>
        </div>
      </div>
    </div>
  </div>
</template>
