<script setup lang="ts">
import { CreditCard, Zap, Check, Download, CircleCheckBig, Clock3, TrendingUp, Users, Activity, Receipt } from '@lucide/vue'
import { PLANS } from '~~/shared/constants'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Billing' })
useHead({ title: 'Billing' })
const api = useApi()
const auth = useAuth()
const { data, pending, refresh } = await useAsyncData<any>('billing', () => api.get('/api/billing'), { watch: [auth.activeId] })
const upgrade = ref<string | null>(null)
const plans = Object.values(PLANS)

function invoice(inv: any) {
  const text = `CADENCE INVOICE ${inv.number}\nPlan: ${inv.plan}\nAmount: $${(inv.amountCents / 100).toFixed(2)}\nStatus: ${inv.status}\nIssued: ${formatDate(inv.issuedAt, false)}`
  const blob = new Blob([text], { type: 'text/plain' })
  const url = URL.createObjectURL(blob); const a = document.createElement('a'); a.href = url; a.download = `${inv.number}.txt`; a.click(); URL.revokeObjectURL(url)
}
</script>

<template>
  <div>
    <PageHeader eyebrow="Subscription" title="Plans & billing" subtitle="Usage, seats and invoices — everything in one place.">
      <template #actions><span class="badge badge-primary badge-lg">{{ data?.currentPlanId }}</span></template>
    </PageHeader>

    <div v-if="pending && !data" class="skeleton h-96 rounded-2xl" />
    <template v-else-if="data">
      <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-figure text-primary"><Activity :size="24" /></div><div class="stat-title text-xs">Runs this month</div><div class="stat-value text-2xl">{{ formatNumber(data.usage.runs) }}</div><div class="stat-desc">of {{ formatNumber(data.plan.runs) }} included</div></div>
        <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-figure text-error"><TrendingUp :size="24" /></div><div class="stat-title text-xs">Failed runs</div><div class="stat-value text-2xl text-error">{{ data.usage.failures }}</div><div class="stat-desc">included in your plan</div></div>
        <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-figure text-secondary"><Users :size="24" /></div><div class="stat-title text-xs">Seats</div><div class="stat-value text-2xl">{{ data.seats.used }}<span class="text-base text-base-content/40">/{{ data.seats.limit }}</span></div><div class="stat-desc">active members</div></div>
        <div class="stat rounded-2xl border border-base-200 bg-base-100"><div class="stat-figure text-warning"><Receipt :size="24" /></div><div class="stat-title text-xs">Est. overage</div><div class="stat-value text-2xl">${{ data.projections.overageCost.toFixed(2) }}</div><div class="stat-desc">{{ data.usage.overage }} extra runs</div></div>
      </div>

      <div class="card mt-5 border border-base-200 bg-base-100">
        <div class="card-body">
          <div class="flex flex-wrap items-center justify-between gap-2"><h2 class="card-title text-lg">Usage this cycle</h2><span class="badge badge-outline">{{ data.usage.percent }}% consumed</span></div>
          <progress class="progress progress-primary mt-2 w-full" :value="data.usage.percent" max="100" />
          <div class="mt-2 flex justify-between text-xs text-base-content/50"><span>Current period ends {{ formatDate(data.subscription?.currentPeriodEnd, false) }}</span><span>{{ formatNumber(Math.max(0, data.plan.runs - data.usage.runs)) }} runs remaining</span></div>
        </div>
      </div>

      <h2 class="mt-8 mb-3 text-xl font-extrabold">Choose your plan</h2>
      <div class="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
        <div v-for="p in plans" :key="p.id" class="card card-hover border bg-base-100" :class="data.currentPlanId === p.id ? 'border-primary ring-2 ring-primary/20' : 'border-base-200'">
          <div class="card-body">
            <div class="flex items-center justify-between"><span class="text-lg font-extrabold">{{ p.name }}</span><span v-if="data.currentPlanId === p.id" class="badge badge-primary badge-sm">Current</span></div>
            <div class="mt-2 text-3xl font-extrabold">${{ p.price }}<span class="text-sm font-normal text-base-content/45">/mo</span></div>
            <div class="divider my-1" />
            <ul class="flex-1 space-y-1.5 text-xs">
              <li v-for="f in p.features.slice(0, 5)" :key="f" class="flex items-start gap-1.5"><Check :size="13" class="mt-0.5 shrink-0 text-success" />{{ f }}</li>
            </ul>
            <button v-if="data.currentPlanId !== p.id && data.role !== 'VIEWER' && data.role !== 'MEMBER'" class="btn btn-outline btn-sm mt-4" @click="upgrade = p.id"><Zap :size="14" /> Switch to {{ p.name }}</button>
            <div v-else-if="data.currentPlanId !== p.id" class="mt-4 text-center text-[11px] text-base-content/40">Ask an admin to upgrade</div>
          </div>
        </div>
      </div>

      <div class="card mt-5 border border-base-200 bg-base-100">
        <div class="card-body p-0">
          <div class="px-5 pt-5"><h2 class="card-title text-lg">Invoice history</h2></div>
          <div class="overflow-x-auto">
            <table class="table table-sm"><thead><tr><th>Number</th><th>Plan</th><th>Amount</th><th>Issued</th><th>Status</th><th /></tr></thead>
              <tbody><tr v-for="inv in data.invoices" :key="inv.id"><td class="font-mono text-xs">{{ inv.number }}</td><td class="text-sm">{{ inv.plan }}</td><td class="font-semibold">${{ (inv.amountCents / 100).toFixed(2) }}</td><td class="text-xs text-base-content/50">{{ formatDate(inv.issuedAt, false) }}</td><td><span class="badge badge-sm" :class="inv.status === 'PAID' ? 'badge-success' : 'badge-warning'">{{ titleCase(inv.status) }}</span></td><td><button class="btn btn-ghost btn-xs" @click="invoice(inv)"><Download :size="14" /></button></td></tr>
                <tr v-if="!data.invoices.length"><td colspan="6" class="py-8 text-center text-sm text-base-content/50">No invoices yet.</td></tr>
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </template>

    <dialog class="modal" :class="{ 'modal-open': !!upgrade }">
      <div class="modal-box max-w-sm">
        <h3 class="text-xl font-extrabold">Switch to {{ upgrade }}?</h3>
        <p class="py-3 text-sm text-base-content/60">Plan changes require a configured payment provider.</p>
        <div class="modal-action"><button class="btn btn-ghost" @click="upgrade = null">Cancel</button><button class="btn btn-primary" disabled><CreditCard :size="15" /> Checkout unavailable</button></div>
      </div>
    </dialog>
  </div>
</template>
