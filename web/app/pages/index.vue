<script setup lang="ts">
import {
  ArrowRight, Play, ShieldCheck, Activity, BellRing, KeyRound, Users, CreditCard,
  TimerReset, History, GitBranch, Radio, Check, Zap, Globe2, LockKeyhole, Code2, Star,
  ChevronRight, Cpu, CircleCheckBig, TriangleAlert, Workflow,
} from '@lucide/vue'
import { INTEGRATIONS } from '~~/shared/constants'

useHead({ title: 'Cadence — Mission control for scheduled automation' })
const auth = useAuth()
const faqs = [
  { q: 'How is Cadence different from Windows Task Scheduler?', a: 'Cadence is the control plane above your agents. Agents like ReliableScheduler own execution with a durable journal and catch-up; Cadence gives you fleet-wide history, failure triage, alert routing, teams and billing in one place.' },
  { q: 'Does Cadence run my jobs?', a: 'No. Your agent runs them locally. Cadence receives immutable run reports through a signed ingest API, so your scripts, credentials and data never have to leave your infrastructure.' },
  { q: 'Can I self-host?', a: 'The application uses Prisma with SQLite out of the box, so a single-node deployment is straightforward. Enterprise plans can add Postgres adapters and custom data residency.' },
  { q: 'What happens when I exceed my plan?', a: 'Ingest keeps working — runs are never dropped. Overages are metered and surfaced in billing, and we notify workspace owners at 80% and 100% of the quota.' },
  { q: 'Do you support SSO?', a: 'Role-based access is included on Team and Enterprise. SAML/OIDC SSO and SCIM provisioning are on the Enterprise roadmap.' },
]
</script>

<template>
  <div>
    <section class="relative overflow-hidden border-b border-base-200">
      <div class="grid-pattern absolute inset-0 opacity-60" />
      <div class="absolute left-1/2 top-[-14rem] size-[38rem] -translate-x-1/2 rounded-full bg-primary/15 blur-[100px]" />
      <div class="relative mx-auto grid max-w-7xl gap-8 px-4 py-14 sm:px-6 sm:py-20 lg:grid-cols-2 lg:items-center lg:gap-12 lg:py-28">
        <div class="animate-fade-up">
          <div class="badge badge-primary badge-outline gap-2 rounded-full px-3 py-2 text-xs font-semibold sm:px-4 sm:py-3 sm:text-sm">
            <span class="pulse-dot size-2 rounded-full bg-primary" /> v1.0 · Now with fleet ingest
          </div>
          <h1 class="mt-6 text-4xl font-extrabold leading-[1.05] tracking-tight sm:text-5xl lg:text-6xl xl:text-7xl">
            Scheduled work,<br />
            <span class="bg-gradient-to-r from-primary via-secondary to-accent bg-clip-text text-transparent">finally observable.</span>
          </h1>
          <p class="mt-6 max-w-xl text-base leading-relaxed text-base-content/65 sm:text-lg">
            Cadence turns silent cron jobs into an auditable, alertable, billable operation. One control plane for every schedule your team relies on.
          </p>
          <div class="mt-8 flex flex-col gap-3 sm:flex-row sm:flex-wrap">
            <NuxtLink to="/register" class="btn btn-primary btn-lg w-full gap-2 sm:w-auto">Start for free <ArrowRight :size="18" /></NuxtLink>
            <NuxtLink to="/docs" class="btn btn-outline btn-lg w-full gap-2 sm:w-auto"><Play :size="17" /> Read the API docs</NuxtLink>
          </div>
          <div class="mt-7 flex flex-wrap items-center gap-x-6 gap-y-2 text-sm text-base-content/50">
            <span class="flex items-center gap-1.5"><Check :size="16" class="text-success" /> No credit card</span>
            <span class="flex items-center gap-1.5"><Check :size="16" class="text-success" /> 500 runs / month free</span>
            <span class="flex items-center gap-1.5"><Check :size="16" class="text-success" /> Self-hostable</span>
          </div>
        </div>

        <div class="animate-fade-up" style="animation-delay: 120ms">
          <div class="card border border-base-300 bg-base-100/90 shadow-2xl shadow-primary/10 backdrop-blur">
            <div class="card-body gap-4 p-4 sm:gap-5 sm:p-5">
              <div class="flex items-center justify-between">
                <div class="flex items-center gap-2">
                  <span class="size-2.5 rounded-full bg-error" /><span class="size-2.5 rounded-full bg-warning" /><span class="size-2.5 rounded-full bg-success" />
                  <span class="ml-2 text-xs font-semibold text-base-content/40">cadence / overview</span>
                </div>
                <span class="badge badge-success badge-sm gap-1"><span class="pulse-dot size-1.5 rounded-full bg-success" /> Live</span>
              </div>
              <div class="stats stats-vertical w-full divide-base-200 rounded-xl bg-base-200/40 shadow-none sm:stats-horizontal">
                <div class="stat px-4 py-3"><div class="stat-title text-xs">Success rate</div><div class="stat-value text-2xl text-success">99.4%</div><div class="stat-desc text-success">↗ 2.1% this week</div></div>
                <div class="stat px-4 py-3"><div class="stat-title text-xs">Runs today</div><div class="stat-value text-2xl">1,284</div><div class="stat-desc">across 42 jobs</div></div>
                <div class="stat px-4 py-3"><div class="stat-title text-xs">Incidents</div><div class="stat-value text-2xl text-warning">2</div><div class="stat-desc text-warning">needs triage</div></div>
              </div>
              <div class="rounded-xl border border-base-200 bg-base-100 p-3">
                <div class="mb-2 flex items-center justify-between text-xs font-bold uppercase tracking-widest text-base-content/40">Run volume · 14 days</div>
                <charts-area-chart :height="170" :series="[
                  { label: 'Mon', total: 42, success: 40, failed: 1 }, { label: 'Tue', total: 58, success: 56, failed: 1 },
                  { label: 'Wed', total: 51, success: 49, failed: 2 }, { label: 'Thu', total: 72, success: 70, failed: 1 },
                  { label: 'Fri', total: 64, success: 61, failed: 2 }, { label: 'Sat', total: 33, success: 33, failed: 0 },
                  { label: 'Sun', total: 28, success: 27, failed: 1 }, { label: 'Mon', total: 61, success: 59, failed: 1 },
                  { label: 'Tue', total: 78, success: 76, failed: 2 }, { label: 'Wed', total: 69, success: 66, failed: 2 },
                  { label: 'Thu', total: 84, success: 82, failed: 1 }, { label: 'Fri', total: 91, success: 88, failed: 3 },
                ]" />
              </div>
              <div class="space-y-2">
                <div v-for="r in [
                  { name: 'nightly-backup', status: 'FAILED', time: '2m ago' },
                  { name: 'invoice-sync', status: 'SUCCESS', time: '8m ago' },
                  { name: 'report-export', status: 'TIMEOUT', time: '14m ago' },
                ]" :key="r.name" class="flex items-center gap-3 rounded-lg bg-base-200/50 px-3 py-2 text-sm">
                  <span class="size-2 rounded-full" :class="r.status === 'SUCCESS' ? 'bg-success' : 'bg-error'" />
                  <span class="flex-1 font-mono text-xs">{{ r.name }}</span>
                  <StatusBadge :status="r.status" />
                  <span class="text-[11px] text-base-content/40">{{ r.time }}</span>
                </div>
              </div>
            </div>
          </div>
          <div class="absolute -bottom-6 -left-6 hidden rounded-2xl border border-base-300 bg-base-100 p-3 shadow-xl sm:block">
            <div class="flex items-center gap-2"><span class="grid size-8 place-items-center rounded-lg bg-error/10 text-error"><TriangleAlert :size="17" /></span><div><div class="text-xs font-bold">Failure detected</div><div class="text-[10px] text-base-content/50">Slack alert delivered · 1.2s</div></div></div>
          </div>
        </div>
      </div>
    </section>

    <section class="border-b border-base-200 bg-base-200/30 py-12">
      <div class="mx-auto max-w-7xl px-4 sm:px-6">
        <p class="text-center text-xs font-bold uppercase tracking-[0.2em] text-base-content/40">Built for the tools you already run</p>
        <div class="mt-6 flex flex-wrap items-center justify-center gap-3">
          <span v-for="i in INTEGRATIONS" :key="i.id" class="badge badge-lg badge-outline gap-2 rounded-full px-4 py-3 font-semibold">
            <Cpu :size="15" />{{ i.name }}
          </span>
        </div>
      </div>
    </section>

    <section id="features" class="mx-auto max-w-7xl px-4 py-14 sm:px-6 sm:py-20">
      <div class="mx-auto max-w-2xl text-center">
        <div class="badge badge-primary badge-outline">The platform</div>
        <h2 class="mt-4 text-3xl font-extrabold tracking-tight sm:text-4xl">Everything a schedule needs,<br />except the guesswork.</h2>
        <p class="mt-3 text-base-content/60">From the first cron expression to the thousandth run, Cadence keeps the whole story.</p>
      </div>
      <div class="mt-12 grid gap-5 md:grid-cols-2 lg:grid-cols-3">
        <div v-for="(f, i) in [
          { icon: Activity, title: 'Run observability', text: 'Every attempt journaled with status, exit code, duration, stdout and stderr. Search and filter across your entire fleet.', badge: 'Core' },
          { icon: BellRing, title: 'Smart alerting', text: 'Route failures, timeouts and silence to webhook, email or Slack. Threshold rules stop the noise.', badge: 'Notify' },
          { icon: History, title: 'Durable history', text: 'Catch-up policies, retries and interrupted-run reconciliation make missed slots visible instead of silent.', badge: 'Reliable' },
          { icon: Users, title: 'Team workspaces', text: 'Owners, admins, members and viewers with scoped permissions. Invite teammates and share one source of truth.', badge: 'Collaborate' },
          { icon: KeyRound, title: 'Agent ingest API', text: 'A signed, high-throughput endpoint designed for Windows services, CI runners and cluster sidecars.', badge: 'Integrate' },
          { icon: CreditCard, title: 'Usage & billing', text: 'Metered plans, seats, overages and invoices built in. Turn an internal tool into a real product.', badge: 'Monetize' },
        ]" :key="f.title" class="card card-hover border border-base-200 bg-base-100 shadow-sm" :style="{ animationDelay: `${i * 60}ms` }">
          <div class="card-body">
            <div class="flex items-start justify-between">
              <span class="grid size-11 place-items-center rounded-xl bg-primary/10 text-primary"><component :is="f.icon" :size="22" /></span>
              <span class="badge badge-sm badge-ghost">{{ f.badge }}</span>
            </div>
            <h3 class="card-title mt-3 text-lg">{{ f.title }}</h3>
            <p class="text-sm leading-relaxed text-base-content/60">{{ f.text }}</p>
          </div>
        </div>
      </div>
    </section>

    <section class="bg-base-200/40 py-20">
      <div class="mx-auto grid max-w-7xl gap-8 px-4 sm:px-6 lg:grid-cols-2 lg:items-center lg:gap-12">
        <div>
          <div class="badge badge-secondary badge-outline">How it works</div>
          <h2 class="mt-4 text-3xl font-extrabold tracking-tight sm:text-4xl">Three steps to calm.</h2>
          <ul class="timeline timeline-vertical mt-8">
            <li><div class="timeline-start text-sm font-bold">01</div><div class="timeline-middle"><div class="grid size-7 place-items-center rounded-full bg-primary text-primary-content"><Check :size="15" /></div></div><div class="timeline-end pb-6"><div class="font-bold">Connect an agent</div><p class="text-sm text-base-content/60">Generate a scoped API key and point your scheduler at the ingest endpoint.</p></div></li>
            <li><div class="timeline-start text-sm font-bold">02</div><div class="timeline-middle"><div class="grid size-7 place-items-center rounded-full bg-primary text-primary-content"><Check :size="15" /></div></div><div class="timeline-end pb-6"><div class="font-bold">Watch runs arrive</div><p class="text-sm text-base-content/60">Status, duration and logs stream into your workspace in real time.</p></div></li>
            <li><div class="timeline-start text-sm font-bold">03</div><div class="timeline-middle"><div class="grid size-7 place-items-center rounded-full bg-primary text-primary-content"><Check :size="15" /></div></div><div class="timeline-end"><div class="font-bold">Get alerted, not surprised</div><p class="text-sm text-base-content/60">Rules route the important failures to the right person, immediately.</p></div></li>
          </ul>
        </div>
        <div class="card border border-base-300 bg-base-100 shadow-xl">
          <div class="card-body">
            <div class="flex items-center gap-2"><Code2 :size="18" class="text-primary" /><span class="font-bold">One POST away</span></div>
            <div class="mockup-code mt-4 overflow-x-auto text-xs">
              <pre data-prefix="$"><code>curl -X POST https://api.cadence.dev/ingest \</code></pre>
              <pre data-prefix=" "><code>  -H "x-api-key: cd_live_••••••••" \</code></pre>
              <pre data-prefix=" "><code>  -d '{"jobName":"nightly-backup",</code></pre>
              <pre data-prefix=" "><code>       "status":"FAILED","exitCode":1,}</code></pre>
              <pre class="bg-success text-success-content" data-prefix="→"><code>{"accepted":1,"rejected":[]}</code></pre>
            </div>
            <div class="mt-4 flex items-center gap-2 text-sm text-base-content/60"><LockKeyhole :size="16" /> Keys are scoped, revocable and hashed at rest.</div>
            <NuxtLink to="/docs" class="btn btn-outline btn-sm mt-2">Explore the API <ChevronRight :size="15" /></NuxtLink>
          </div>
        </div>
      </div>
    </section>

    <section class="border-t border-base-200 bg-base-100 py-16">
      <div class="mx-auto max-w-7xl px-4 sm:px-6">
        <div class="mb-8 text-center"><div class="badge badge-secondary badge-outline">Loved by operators</div><h2 class="mt-4 text-3xl font-extrabold tracking-tight">Quiet nights, happy teams.</h2></div>
        <div class="grid gap-5 md:grid-cols-3">
          <div v-for="t in [
            { quote: 'We found three silent failures in the first week. That had been happening for months.', name: 'Priya S.', role: 'SRE lead', color: '#570df8', initials: 'PS' },
            { quote: 'The ingest API took ten minutes to wire up. Now every agent reports into one place.', name: 'Marcus D.', role: 'Platform engineer', color: '#37cdbe', initials: 'MD' },
            { quote: 'Our on-call rotation finally has context. Alerts arrive with the actual stderr.', name: 'Lena K.', role: 'Engineering manager', color: '#f000b8', initials: 'LK' },
          ]" :key="t.name" class="card border border-base-200 bg-base-100 shadow-sm">
            <div class="card-body">
              <div class="rating rating-sm"><input v-for="n in 5" :key="n" type="radio" name="rating" class="mask mask-star-2 bg-orange-400" :checked="n === 5" readonly /></div>
              <p class="flex-1 text-sm italic leading-relaxed text-base-content/70">“{{ t.quote }}”</p>
              <div class="mt-3 flex items-center gap-3"><UserAvatar :name="t.name" :color="t.color" :size="40" squircle /><div><div class="text-sm font-bold">{{ t.name }}</div><div class="text-[11px] text-base-content/45">{{ t.role }}</div></div></div>
            </div>
          </div>
        </div>
      </div>
    </section>

    <section class="mx-auto max-w-7xl px-4 py-14 sm:px-6 sm:py-20">
      <div class="mx-auto mb-10 max-w-2xl text-center"><div class="badge badge-accent badge-outline">FAQ</div><h2 class="mt-4 text-3xl font-extrabold sm:text-4xl">Good questions.</h2></div>
      <div class="mx-auto max-w-3xl space-y-3">
        <div v-for="f in faqs" :key="f.q" class="collapse collapse-arrow rounded-box border border-base-200 bg-base-100">
          <input type="checkbox" />
          <div class="collapse-title font-semibold">{{ f.q }}</div>
          <div class="collapse-content"><p class="text-sm leading-relaxed text-base-content/60">{{ f.a }}</p></div>
        </div>
      </div>
    </section>

    <section class="px-4 pb-14 sm:px-6 sm:pb-20">
      <div class="relative mx-auto max-w-6xl overflow-hidden rounded-3xl bg-primary p-6 text-center text-primary-content shadow-2xl sm:p-10 lg:p-16">
        <div class="grid-pattern absolute inset-0 opacity-20" />
        <div class="relative">
          <Zap :size="32" class="mx-auto" />
          <h2 class="mt-4 text-3xl font-extrabold tracking-tight sm:text-4xl lg:text-5xl">Stop learning about failures from users.</h2>
          <p class="mx-auto mt-4 max-w-xl text-lg opacity-80">Start free, connect an agent in minutes, and see your first run light up.</p>
          <NuxtLink to="/register" class="btn btn-lg mt-8 w-full bg-base-100 text-base-content border-0 hover:bg-base-200 sm:w-auto">Create your workspace <ArrowRight :size="18" /></NuxtLink>
        </div>
      </div>
    </section>
  </div>
</template>
