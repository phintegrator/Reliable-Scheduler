<script setup lang="ts">
import { CircleCheckBig, TriangleAlert, RefreshCw } from '@lucide/vue'
useHead({ title: 'System status' })
const { data, refresh, pending } = await useFetch<any>('/api/health')
</script>

<template>
  <div class="mx-auto max-w-5xl px-4 py-12 sm:px-6 sm:py-16">
    <div class="flex flex-wrap items-end justify-between gap-4">
      <div>
        <div class="badge badge-outline gap-2" :class="data?.status === 'operational' ? 'badge-success' : 'badge-warning'">{{ data?.status === 'operational' ? 'All checked systems operational' : 'System health degraded or unavailable' }}</div>
        <h1 class="mt-4 text-3xl font-extrabold tracking-tight sm:text-4xl">System status</h1>
        <p class="mt-2 text-base-content/60">Live health of the Cadence control plane. Last checked {{ data ? timeAgo(data.updatedAt) : 'just now' }}.</p>
      </div>
      <button class="btn btn-outline btn-sm gap-2" @click="refresh()"><RefreshCw :size="15" :class="{ 'animate-spin': pending }" /> Refresh</button>
    </div>

    <div class="mt-8 grid gap-4 sm:grid-cols-2">
      <div v-for="s in data?.services || []" :key="s.name" class="card border border-base-200 bg-base-100">
        <div class="card-body flex-row items-center gap-4">
          <span class="grid size-10 place-items-center rounded-xl" :class="s.status === 'operational' ? 'bg-success/10 text-success' : 'bg-warning/10 text-warning'"><component :is="s.status === 'operational' ? CircleCheckBig : TriangleAlert" :size="20" /></span>
          <div class="flex-1"><div class="font-bold">{{ s.name }}</div><div class="text-xs text-base-content/50">{{ s.latencyMs }}ms response</div></div>
          <span class="badge badge-sm" :class="s.status === 'operational' ? 'badge-success' : 'badge-warning'">{{ s.status }}</span>
        </div>
      </div>
    </div>

  </div>
</template>
