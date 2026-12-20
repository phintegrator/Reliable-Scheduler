<script setup lang="ts">
import {
  Activity, ListTodo, CircleCheckBig, CircleX, Timer, BellRing, ArrowRight,
  TrendingUp, RefreshCw, Plus, Zap, Clock3, ChevronRight,
} from '@lucide/vue'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Overview' })
useHead({ title: 'Overview' })
const auth = useAuth()
const api = useApi()
const toast = useToast()
const { data, pending, refresh } = await useAsyncData<any>(
  'overview',
  () => api.get('/api/overview'),
  { watch: [auth.activeId] },
)

const statusColors: Record<string, string> = {
  SUCCESS: 'var(--color-success)', FAILED: 'var(--color-error)', TIMEOUT: 'var(--color-warning)',
  SKIPPED: 'var(--color-base-content/40)', INTERRUPTED: 'var(--color-secondary)', RUNNING: 'var(--color-info)',
}
const donut = computed(() => Object.entries(data.value?.statusCounts || {}).map(([label, value]) => ({
  label: titleCase(label), value: value as number, color: statusColors[label] || 'var(--color-primary)',
})))
const kpiCards = computed(() => {
  const k = data.value?.kpis || {}
  return [
    { label: 'Success rate', value: k.successRate == null ? '—' : `${k.successRate}%`, sub: `${k.failedRuns ?? 0} failed runs`, icon: CircleCheckBig, tone: 'text-success', spark: data.value?.series?.map((s: any) => s.success) || [] },
    { label: 'Runs this month', value: formatNumber(k.runsThisMonth), sub: 'across all jobs', icon: Activity, tone: 'text-primary', spark: data.value?.series?.map((s: any) => s.total) || [] },
    { label: 'Active jobs', value: `${k.activeJobs ?? 0}/${k.jobs ?? 0}`, sub: `${k.projects ?? 0} projects`, icon: ListTodo, tone: 'text-secondary', spark: [] },
    { label: 'Avg duration', value: formatDuration(k.avgDurationMs), sub: 'last 14 days', icon: Timer, tone: 'text-info', spark: data.value?.series?.map((s: any) => s.total ? Math.round(s.durationMs / s.total) : 0) || [] },
  ]
})

async function triggerRefresh() { await refresh(); toast.info('Dashboard refreshed') }
let timer: ReturnType<typeof setInterval>
onMounted(() => { timer = setInterval(() => { if (!pending.value) void refresh() }, 10000) })
onUnmounted(() => clearInterval(timer))
</script>

<template>
  <div>
    <PageHeader eyebrow="Workspace pulse" title="Good to see you." :subtitle="`Here's what's happening in ${auth.activeWorkspace.value?.name || 'your workspace'} today.`">
      <template #actions>
        <button class="btn btn-ghost btn-sm gap-2" @click="triggerRefresh"><RefreshCw :size="15" :class="{ 'animate-spin': pending }" /> Refresh</button>
        <NuxtLink v-if="auth.can('job:create')" to="/dashboard/jobs" class="btn btn-primary btn-sm gap-2"><Plus :size="16" /> New job</NuxtLink>
      </template>
    </PageHeader>

    <div v-if="pending && !data" class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
      <div v-for="n in 4" :key="n" class="skeleton h-32 rounded-2xl" />
    </div>

    <template v-else-if="data">
      <div class="card mb-5 border border-base-200 bg-base-100">
        <div class="card-body gap-3 p-4">
          <div class="flex items-center justify-between"><h2 class="font-bold">Execution agents</h2><NuxtLink to="/dashboard/api-keys" class="btn btn-outline btn-sm">Connect Windows client</NuxtLink></div>
          <p v-if="!data.agents.length" class="text-sm text-base-content/60">No execution keys created. Connect a client to receive its jobs and run history.</p>
          <div v-for="agent in data.agents" :key="agent.id" class="flex flex-wrap items-center gap-3 rounded-lg bg-base-200/50 p-3 text-sm">
            <span class="badge" :class="agent.connected ? 'badge-success' : 'badge-warning'">{{ agent.connected ? 'Connected' : agent.lastUsedAt ? 'Offline or delayed' : 'Awaiting connection' }}</span>
            <span class="font-semibold">{{ agent.name }}</span><span v-if="agent.inventorySyncedAt" class="text-xs text-base-content/60">{{ agent.inventoryHost }} · {{ agent.inventoryJobCount }} jobs received</span><span class="ml-auto text-xs text-base-content/60">{{ agent.lastUsedAt ? `Last contact ${formatDate(agent.lastUsedAt)}` : 'No contact yet' }}</span>
          </div>
        </div>
      </div>
      <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <div v-for="card in kpiCards" :key="card.label" class="card card-hover border border-base-200 bg-base-100">
          <div class="card-body gap-1 p-4">
            <div class="flex items-start justify-between">
              <div class="text-xs font-semibold uppercase tracking-wider text-base-content/45">{{ card.label }}</div>
              <span class="grid size-9 place-items-center rounded-xl bg-base-200/70" :class="card.tone"><component :is="card.icon" :size="18" /></span>
            </div>
            <div class="text-3xl font-extrabold tracking-tight tabular-nums">{{ card.value }}</div>
            <div class="flex items-end justify-between gap-2">
              <span class="text-xs text-base-content/45">{{ card.sub }}</span>
              <div v-if="card.spark.length" class="w-24 opacity-70"><charts-sparkline :values="card.spark" :height="28" /></div>
            </div>
          </div>
        </div>
      </div>

      <div class="mt-5 grid gap-5 xl:grid-cols-[1.7fr_1fr]">
        <div class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <div class="flex flex-wrap items-center justify-between gap-3">
              <div><h2 class="card-title text-lg">Run volume</h2><p class="text-xs text-base-content/50">Last 14 days · success vs. failures</p></div>
              <div class="flex items-center gap-3 text-xs font-medium">
                <span class="flex items-center gap-1.5"><span class="size-2.5 rounded-full bg-primary" /> Total</span>
                <span class="flex items-center gap-1.5"><span class="size-2.5 rounded-full bg-success" /> Success</span>
                <span class="flex items-center gap-1.5"><span class="size-2.5 rounded-full bg-error" /> Failed</span>
              </div>
            </div>
            <charts-area-chart class="mt-4" :series="data.series" :height="260" />
          </div>
        </div>

        <div class="card border border-base-200 bg-base-100">
          <div class="card-body items-center">
            <div class="flex w-full items-center justify-between"><h2 class="card-title text-lg">Health</h2></div>
            <div v-if="data.healthScore !== null" class="radial-progress my-3 text-primary" :style="{ '--value': data.healthScore }" role="progressbar">
              <span class="text-lg font-extrabold">{{ data.healthScore }}<span class="text-xs">%</span></span>
            </div>
            <p v-else class="my-4 text-sm text-base-content/60">Awaiting run data</p>
            <div class="charts-donut w-full"><charts-donut-chart :data="donut" :size="130" :thickness="18" /></div>
          </div>
        </div>
      </div>

      <div class="mt-5 grid gap-5 xl:grid-cols-[1.7fr_1fr]">
        <div class="card border border-base-200 bg-base-100">
          <div class="card-body p-0">
            <div class="flex items-center justify-between px-5 pb-2 pt-5">
              <div><h2 class="card-title text-lg">Recent runs</h2><p class="text-xs text-base-content/50">Latest activity across every job</p></div>
              <NuxtLink to="/dashboard/runs" class="btn btn-ghost btn-sm gap-1">View all <ArrowRight :size="14" /></NuxtLink>
            </div>
            <div class="overflow-x-auto">
              <table class="table table-sm">
                <thead><tr><th>Job</th><th>Status</th><th>Trigger</th><th>Duration</th><th>When</th><th /></tr></thead>
                <tbody>
                  <tr v-for="run in data.recentRuns" :key="run.id" class="hover">
                    <td><NuxtLink :to="`/dashboard/runs/${run.id}`" class="font-mono text-xs font-semibold hover:underline">{{ run.job.name }}</NuxtLink></td>
                    <td><StatusBadge :status="run.status" /></td>
                    <td><span class="badge badge-ghost badge-sm">{{ titleCase(run.trigger) }}</span></td>
                    <td class="text-xs tabular-nums">{{ formatDuration(run.durationMs) }}</td>
                    <td class="text-xs text-base-content/50">{{ timeAgo(run.createdAt) }}</td>
                    <td><NuxtLink :to="`/dashboard/runs/${run.id}`" class="btn btn-ghost btn-xs"><ChevronRight :size="14" /></NuxtLink></td>
                  </tr>
                  <tr v-if="!data.recentRuns.length"><td colspan="6" class="text-center text-sm text-base-content/50 py-8">No runs yet — ingest your first run or trigger a job.</td></tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div class="space-y-5">
          <div class="card border border-base-200 bg-base-100">
            <div class="card-body">
              <div class="flex items-center justify-between"><h2 class="card-title text-lg">Monthly quota</h2><span class="badge badge-primary badge-sm">{{ data.workspace?.plan }}</span></div>
              <div class="mt-1 flex items-end gap-2"><span class="text-3xl font-extrabold tabular-nums">{{ formatNumber(data.kpis.quota) }}</span><span class="pb-1 text-sm text-base-content/45">/ {{ formatNumber(data.kpis.quotaLimit) }} runs</span></div>
              <progress class="progress progress-primary mt-3 w-full" :value="data.kpis.quotaPercent" max="100" />
              <div class="mt-2 flex items-center justify-between text-xs text-base-content/50"><span>{{ data.kpis.quotaPercent }}% used</span><NuxtLink to="/dashboard/billing" class="link link-primary">Manage plan</NuxtLink></div>
            </div>
          </div>
          <div class="card border border-base-200 bg-base-100">
            <div class="card-body">
              <div class="flex items-center gap-2"><BellRing :size="18" class="text-warning" /><h2 class="card-title text-lg">Alert rules</h2></div>
              <div v-if="!data.alerts.length" class="py-4 text-sm text-base-content/50">No alert rules configured.</div>
              <div v-for="a in data.alerts.slice(0, 3)" :key="a.id" class="flex items-center gap-3 border-b border-base-200/70 py-2 last:border-0">
                <span class="size-2 rounded-full" :class="a.enabled ? 'bg-success' : 'bg-base-content/30'" />
                <div class="min-w-0 flex-1"><div class="truncate text-sm font-semibold">{{ a.name }}</div><div class="text-[11px] text-base-content/45">{{ titleCase(a.channel) }} · {{ titleCase(a.type) }}</div></div>
                <span class="badge badge-ghost badge-xs">{{ a.enabled ? 'On' : 'Off' }}</span>
              </div>
              <NuxtLink to="/dashboard/alerts" class="btn btn-outline btn-sm mt-3">Manage alerts</NuxtLink>
            </div>
          </div>
        </div>
      </div>

      <div class="mt-5 grid gap-5 lg:grid-cols-2">
        <div class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <h2 class="card-title text-lg">Top failing jobs</h2>
            <div v-if="!data.failureBreakdown.length" class="py-4 text-sm text-success">No failures this month. Nice work.</div>
            <div v-for="f in data.failureBreakdown" :key="f.job.id" class="mb-3 last:mb-0">
              <div class="flex items-center justify-between text-sm"><NuxtLink :to="`/dashboard/jobs/${f.job.id}`" class="font-mono font-semibold hover:underline">{{ f.job.name }}</NuxtLink><span class="badge badge-error badge-sm">{{ f.count }}</span></div>
              <progress class="progress progress-error mt-1 h-1.5 w-full" :value="f.count" :max="data.failureBreakdown[0].count" />
            </div>
          </div>
        </div>
        <div class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <h2 class="card-title text-lg">Activity</h2>
            <ul class="timeline timeline-vertical timeline-compact mt-2">
              <li v-for="log in data.audit.slice(0, 4)" :key="log.id">
                <div class="timeline-middle"><span class="size-2.5 rounded-full bg-primary" /></div>
                <div class="timeline-end mb-3 text-xs"><span class="font-semibold">{{ log.action.replace('.', ' · ') }}</span> <span class="font-mono text-base-content/50">{{ log.target }}</span><div class="text-[10px] text-base-content/35">{{ timeAgo(log.createdAt) }}</div></div>
                <hr />
              </li>
            </ul>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
