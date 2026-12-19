<script setup lang="ts">
import { Check, Sparkles, ArrowRight, Minus } from '@lucide/vue'
import { PLANS } from '~~/shared/constants'
useHead({ title: 'Pricing' })
const annual = ref(false)
const plans = Object.values(PLANS)
const rows = [
  { label: 'Runs per month', key: 'runs' },
  { label: 'Team seats', key: 'seats' },
  { label: 'Projects', key: 'projects' },
  { label: 'Alert rules', key: 'alertRules' },
  { label: 'Log retention (days)', key: 'retentionDays' },
]
function price(p: any) { return annual.value ? Math.round(p.price * 0.8) : p.price }
</script>

<template>
  <div>
    <section class="relative overflow-hidden border-b border-base-200 py-14 text-center sm:py-20">
      <div class="grid-pattern absolute inset-0 opacity-50" />
      <div class="absolute left-1/2 top-0 size-96 -translate-x-1/2 rounded-full bg-primary/15 blur-[90px]" />
      <div class="relative mx-auto max-w-3xl px-4 sm:px-6">
        <div class="badge badge-primary badge-outline gap-2"><Sparkles :size="14" /> Simple, metered pricing</div>
        <h1 class="mt-5 text-4xl font-extrabold tracking-tight sm:text-5xl">Pay for the runs<br />you actually make.</h1>
        <p class="mt-4 text-lg text-base-content/60">Start free. Upgrade when your fleet grows. Cancel anytime — your history stays yours.</p>
        <div class="join mt-8">
          <button class="btn join-item btn-sm" :class="!annual ? 'btn-active btn-primary' : ''" @click="annual = false">Monthly</button>
          <button class="btn join-item btn-sm" :class="annual ? 'btn-active btn-primary' : ''" @click="annual = true">Yearly <span class="badge badge-xs">-20%</span></button>
        </div>
      </div>
    </section>

    <section class="mx-auto max-w-7xl px-4 py-12 sm:px-6 sm:py-16">
      <div class="grid gap-6 lg:grid-cols-4">
        <div v-for="(p, i) in plans" :key="p.id" class="card card-hover relative border bg-base-100 shadow-sm" :class="p.id === 'TEAM' ? 'border-primary shadow-xl shadow-primary/10 ring-2 ring-primary/20' : 'border-base-200'">
          <div v-if="p.id === 'TEAM'" class="absolute -top-3 left-1/2 -translate-x-1/2"><span class="badge badge-primary badge-lg">Most popular</span></div>
          <div class="card-body">
            <div class="flex items-center justify-between">
              <span class="text-lg font-extrabold">{{ p.name }}</span>
              <span class="badge badge-sm" :class="i === 0 ? 'badge-ghost' : 'badge-primary'">{{ p.id }}</span>
            </div>
            <p class="min-h-10 text-sm text-base-content/55">{{ p.tagline }}</p>
            <div class="my-2 flex items-end gap-1">
              <span class="text-4xl font-extrabold tracking-tight sm:text-5xl">${{ price(p) }}</span>
              <span class="pb-2 text-sm text-base-content/50">/ month</span>
            </div>
            <div v-if="annual && p.price" class="text-xs text-success">Billed annually · save ${{ p.price * 12 - price(p) * 12 }}</div>
            <div class="divider my-1" />
            <ul class="space-y-2.5 text-sm">
              <li v-for="f in p.features" :key="f" class="flex items-start gap-2"><Check :size="16" class="mt-0.5 shrink-0 text-success" /><span>{{ f }}</span></li>
            </ul>
            <NuxtLink :to="i === 3 ? '/docs' : '/register'" class="btn mt-5 w-full" :class="p.id === 'TEAM' ? 'btn-primary' : 'btn-outline'">
              {{ i === 3 ? 'Talk to sales' : i === 0 ? 'Start for free' : `Choose ${p.name}` }} <ArrowRight :size="15" />
            </NuxtLink>
          </div>
        </div>
      </div>

      <div class="mt-16 overflow-x-auto rounded-2xl border border-base-200 bg-base-100">
        <table class="table table-zebra w-full min-w-[720px]">
          <thead><tr><th class="text-base">Compare plans</th><th v-for="p in plans" :key="p.id" class="text-center">{{ p.name }}</th></tr></thead>
          <tbody>
            <tr v-for="r in rows" :key="r.key">
              <td class="font-medium">{{ r.label }}</td>
              <td v-for="p in plans" :key="p.id" class="text-center tabular-nums">
                <span v-if="(p as any)[r.key] >= 1000">Unlimited*</span>
                <span v-else>{{ (p as any)[r.key] }}</span>
              </td>
            </tr>
            <tr>
              <td class="font-medium">SSO & audit log</td>
              <td v-for="p in plans" :key="p.id" class="text-center">
                <Check v-if="p.id === 'TEAM' || p.id === 'ENTERPRISE'" :size="18" class="mx-auto text-success" />
                <Minus v-else :size="18" class="mx-auto text-base-content/25" />
              </td>
            </tr>
          </tbody>
        </table>
        <div class="border-t border-base-200 p-3 text-center text-xs text-base-content/40">* Fair use limits apply. Overage runs are never dropped — they are metered and reported.</div>
      </div>
    </section>
  </div>
</template>
