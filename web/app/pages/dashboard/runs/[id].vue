<script setup lang="ts">
import { ArrowLeft, Clock3, Terminal, Timer, Server, Repeat2, Webhook, Copy, Check, ExternalLink } from '@lucide/vue'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Run details' })
useHead({ title: 'Run details' })
const route = useRoute()
const api = useApi()
const toast = useToast()
const id = String(route.params.id)
const { data, pending, refresh } = await useAsyncData<any>(`run-${id}`, () => api.get(`/api/runs/${id}`))
const pane = ref<'stdout' | 'stderr' | 'deliveries'>('stdout')
const copied = ref(false)
let poll: ReturnType<typeof setInterval> | undefined
onMounted(() => { poll = setInterval(() => { if (['QUEUED', 'RUNNING'].includes(data.value?.status)) refresh() }, 3000) })
onUnmounted(() => { if (poll) clearInterval(poll) })

function copyLog() {
  navigator.clipboard?.writeText(pane.value === 'deliveries' ? JSON.stringify(data.value?.deliveries, null, 2) : (data.value?.[pane.value] || ''))
  copied.value = true
  toast.success('Copied to clipboard')
  setTimeout(() => { copied.value = false }, 1500)
}
</script>

<template>
  <div>
    <div class="mb-4"><NuxtLink to="/dashboard/runs" class="btn btn-ghost btn-sm gap-1"><ArrowLeft :size="15" /> Run history</NuxtLink></div>
    <div v-if="pending && !data" class="skeleton h-96 rounded-2xl" />
    <template v-else-if="data">
      <PageHeader :eyebrow="`Run ${data.id.slice(0, 12)}`" :title="data.job.name" :subtitle="`${titleCase(data.trigger)} · ${formatDate(data.scheduledAt)}`">
        <template #actions><StatusBadge :status="data.status" :show-dot="true" /></template>
      </PageHeader>

      <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-title text-xs">Duration</div><div class="stat-value text-2xl">{{ formatDuration(data.durationMs) }}</div><div class="stat-desc">{{ data.finishedAt ? 'completed' : 'in progress' }}</div></div>
        <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-title text-xs">Exit code</div><div class="stat-value text-2xl" :class="data.exitCode === 0 ? 'text-success' : 'text-error'">{{ data.exitCode ?? '—' }}</div><div class="stat-desc">process result</div></div>
        <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-title text-xs">Attempts</div><div class="stat-value text-2xl">{{ data.attempts }}</div><div class="stat-desc">retry count</div></div>
        <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-title text-xs">Host</div><div class="stat-value truncate text-base">{{ data.host || '—' }}</div><div class="stat-desc">execution agent</div></div>
      </div>

      <div class="mt-5 grid gap-5 lg:grid-cols-3">
        <div class="card border border-base-200 bg-base-100 lg:col-span-2">
          <div class="card-body p-0">
            <div class="flex flex-wrap items-center justify-between gap-2 border-b border-base-200 px-4 pt-3">
              <div class="tabs tabs-bordered"><button class="tab gap-2 text-xs" :class="{ 'tab-active': pane === 'stdout' }" @click="pane = 'stdout'"><Terminal :size="14" /> stdout</button><button class="tab gap-2 text-xs" :class="{ 'tab-active': pane === 'stderr' }" @click="pane = 'stderr'"><Terminal :size="14" /> stderr</button><button class="tab gap-2 text-xs" :class="{ 'tab-active': pane === 'deliveries' }" @click="pane = 'deliveries'"><Webhook :size="14" /> deliveries <span class="badge badge-sm">{{ data.deliveries.length }}</span></button></div>
              <button class="btn btn-ghost btn-xs gap-1" @click="copyLog"><component :is="copied ? Check : Copy" :size="13" /> {{ copied ? 'Copied' : 'Copy' }}</button>
            </div>
            <pre v-if="pane !== 'deliveries'" class="max-h-96 overflow-auto whitespace-pre-wrap break-all bg-base-300/30 p-5 font-mono text-xs leading-relaxed">{{ data[pane] || 'No output captured.' }}</pre>
            <div v-else class="max-h-96 overflow-auto p-4">
              <div v-if="!data.deliveries.length" class="py-6 text-center text-sm text-base-content/50">No alert deliveries for this run.</div>
              <div v-for="d in data.deliveries" :key="d.id" class="mb-2 rounded-xl border border-base-200 p-3">
                <div class="flex items-center justify-between"><span class="text-sm font-semibold">{{ d.alertRule.name }}</span><span class="badge badge-sm" :class="d.status === 'SENT' ? 'badge-success' : 'badge-warning'">{{ d.status }} · {{ d.responseCode }}</span></div>
                <pre class="mt-2 overflow-auto rounded bg-base-200/60 p-2 text-[11px]">{{ JSON.stringify(JSON.parse(d.payload), null, 2) }}</pre>
              </div>
            </div>
          </div>
        </div>

        <div class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <h2 class="card-title text-lg">Timeline</h2>
            <ul class="timeline timeline-vertical timeline-compact">
              <li><div class="timeline-middle"><Clock3 :size="14" class="text-info" /></div><div class="timeline-end mb-2 text-xs"><b>Scheduled</b><div class="text-base-content/50">{{ formatDate(data.scheduledAt) }}</div></div><hr /></li>
              <li v-if="data.startedAt"><div class="timeline-middle"><Repeat2 :size="14" class="text-primary" /></div><div class="timeline-end mb-2 text-xs"><b>Started</b><div class="text-base-content/50">{{ formatDate(data.startedAt) }}</div></div><hr /></li>
              <li v-if="data.finishedAt"><div class="timeline-middle"><Check :size="14" class="text-success" /></div><div class="timeline-end text-xs"><b>Finished · {{ data.status }}</b><div class="text-base-content/50">{{ formatDate(data.finishedAt) }}</div></div></li>
            </ul>
            <div class="divider my-2" />
            <div class="space-y-2 text-xs">
              <div class="flex justify-between"><span class="text-base-content/50">Job ID</span><NuxtLink :to="`/dashboard/jobs/${data.jobId}`" class="link link-primary font-mono">{{ data.jobId.slice(0, 12) }} <ExternalLink :size="11" class="inline" /></NuxtLink></div>
              <div class="flex justify-between"><span class="text-base-content/50">Command</span><span class="max-w-36 truncate font-mono">{{ data.job.command }}</span></div>
              <div class="flex justify-between"><span class="text-base-content/50">Schedule</span><span class="font-mono">{{ data.job.schedule }}</span></div>
              <div class="flex justify-between"><span class="text-base-content/50">Trigger</span><b>{{ titleCase(data.trigger) }}</b></div>
            </div>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
