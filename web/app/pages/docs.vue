<script setup lang="ts">
import { KeyRound, Send, Webhook, BookOpen, Copy, Check, ArrowUpRight } from '@lucide/vue'
useHead({ title: 'API Docs' })
const copied = ref('')
const origin = useRequestURL().origin
const installCommand = `powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -Url '${origin}'`
const localInstallCommand = 'powershell -ExecutionPolicy Bypass -File agent/scripts/install.ps1 -LocalOnly'
const curlCommand = `curl -X POST ${origin}/api/ingest -H "x-api-key: KEY" -H "content-type: application/json" -d @runs.json`
const endpoints = [
  { method: 'POST', path: '/api/ingest', desc: 'Report external scheduler outcomes using a runs:write key', body: `{ "runs": [{ "jobName": "nightly-backup", "status": "FAILED", "exitCode": 1, "durationMs": 4200, "stderr": "disk full" }] }` },
  { method: 'GET', path: '/api/runs', desc: 'List runs (signed-in session)', body: null },
  { method: 'GET', path: '/api/jobs', desc: 'List scheduled jobs (signed-in session)', body: null },
  { method: 'POST', path: '/api/jobs/:id/trigger', desc: 'Queue a manual run (signed-in session)', body: `{}` },
  { method: 'POST', path: '/api/keys', desc: 'Create a scoped ingest or execution key', body: `{ "name": "windows-agent", "scopes": "agent:execute" }` },
  { method: 'GET', path: '/api/agent/status', desc: 'Verify the workspace and execution key without claiming work', body: null },
  { method: 'POST', path: '/api/agent/claim', desc: 'Claim one eligible web-managed run using an execution key', body: null },
  { method: 'POST', path: '/api/agent/complete', desc: 'Report the final outcome of a web-claimed run', body: null },
  { method: 'POST', path: '/api/agent/local-report', desc: 'Idempotent reporting of a completed local Rust run using its client and run UUIDs', body: null },
  { method: 'POST', path: '/api/agent/delivery-claim', desc: 'Claim a pending webhook or Slack delivery', body: null },
  { method: 'POST', path: '/api/agent/delivery-complete', desc: 'Report the actual HTTP delivery outcome', body: null },
]
function copy(text: string, id: string) {
  navigator.clipboard?.writeText(text)
  copied.value = id
  setTimeout(() => { copied.value = '' }, 1600)
}
</script>

<template>
  <div>
    <section class="border-b border-base-200 bg-base-200/30 py-12 text-center sm:py-16">
      <div class="mx-auto max-w-3xl px-4 sm:px-6">
        <div class="badge badge-primary badge-outline gap-1"><BookOpen :size="14" /> Developer docs</div>
        <h1 class="mt-4 text-4xl font-extrabold tracking-tight sm:text-5xl">Scheduler API</h1>
        <p class="mt-4 text-lg text-base-content/60">Configure the Rust execution service, connect the native Windows client, report local results and integrate external schedulers using the Cadence HTTP API.</p>
        <div class="mt-6 flex justify-center gap-2"><NuxtLink to="/register" class="btn btn-primary">Get an API key</NuxtLink><NuxtLink to="/status" class="btn btn-outline">System status</NuxtLink></div>
      </div>
    </section>

    <section class="mx-auto grid max-w-7xl gap-8 px-4 py-12 sm:px-6 sm:py-16 lg:grid-cols-[240px_1fr]">
      <aside class="hidden lg:block">
        <ul class="menu sticky top-24 rounded-box border border-base-200 bg-base-100 p-3">
          <li class="menu-title text-xs uppercase tracking-widest">Reference</li>
          <li><a href="#auth">Authentication</a></li>
          <li><a href="#agent-setup">Windows agent setup</a></li>
          <li><a href="#local-reporting">Local job reporting</a></li>
          <li><a href="#ingest">Ingest runs</a></li>
          <li><a href="#endpoints">Endpoints</a></li>
          <li><a href="#webhooks">Webhooks</a></li>
        </ul>
      </aside>

      <div class="min-w-0 space-y-8">
        <div id="auth" class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <div class="flex items-center gap-2"><KeyRound :size="20" class="text-primary" /><h2 class="card-title text-xl">Authentication</h2></div>
            <p class="text-sm text-base-content/60">Create a key in <NuxtLink to="/dashboard/api-keys" class="link link-primary">Settings → API keys</NuxtLink>. Pass it as <code class="rounded bg-base-200 px-1.5 py-0.5 text-xs">x-api-key</code>. Keys are hashed at rest, scope-limited and revocable. Dashboard APIs use a signed-in browser session.</p>
            <div class="mockup-code mt-2 text-xs"><pre><code>{{ curlCommand }}</code></pre></div>
          </div>
        </div>

        <div id="agent-setup" class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <h2 class="card-title text-xl">Windows agent setup</h2>
            <p class="text-sm text-base-content/60">Create a workspace key with the <b>Agent execution</b> scope. On your execution host, open an administrator PowerShell terminal in the repository and run the installer. It also accepts a prebuilt executable from the agent distribution.</p>
            <pre class="overflow-x-auto rounded-lg bg-base-200 p-3 text-xs"><code>{{ installCommand }}</code></pre>
            <button class="btn btn-outline btn-sm self-start" @click="copy(installCommand, 'install')"><component :is="copied === 'install' ? Check : Copy" :size="14" /> {{ copied === 'install' ? 'Copied' : 'Copy install command' }}</button>
            <p class="text-sm text-base-content/60">Paste the key at the hidden prompt. The installer installs the Rust execution worker and native C# WinForms client, persists settings and registers ReliableSchedulerAgent as a delayed automatic Windows service with restart actions.</p>
            <pre class="overflow-x-auto rounded-lg bg-base-200 p-3 text-xs"><code>Get-Service ReliableSchedulerAgent
sc.exe qfailure ReliableSchedulerAgent</code></pre>
            <p class="text-sm text-base-content/60">For a remote client, use the reachable HTTPS address of the dashboard. Inspect the key's Last used timestamp and the service logs to verify connectivity.</p>
            <p class="text-sm text-base-content/60">For local-only scheduling without a Cadence account or key, use the local-only installer. Open the WinForms client from the Start menu to configure local jobs and view worker status.</p>
            <pre class="overflow-x-auto rounded-lg bg-base-200 p-3 text-xs"><code>{{ localInstallCommand }}</code></pre>
          </div>
        </div>

        <div id="local-reporting" class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <h2 class="card-title text-xl">Local job reporting</h2>
            <p class="text-sm text-base-content/60">Local schedules execute from the Rust worker's SQLite journal, including during network outages. Connected services upload terminal run results to Cadence using their Agent execution key. Each result has a persistent client UUID and original run UUID, so a retry after a lost acknowledgement returns the existing result. Pending results remain in the local journal until confirmed.</p>
            <p class="text-sm text-base-content/60">Cadence also mirrors the current local job inventory, including names, enabled state and schedule descriptions, before the first run. Configure their schedules and start local runs in the WinForms client. Web-managed jobs require a connected execution agent to claim them.</p>
          </div>
        </div>

        <div id="ingest" class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <div class="flex items-center justify-between"><div class="flex items-center gap-2"><Send :size="20" class="text-secondary" /><h2 class="card-title text-xl">Ingest runs</h2></div><span class="badge badge-success">200 OK</span></div>
            <p class="text-sm text-base-content/60">Send single objects or batches up to 500. Unknown jobs are created automatically. Failures create notifications and evaluate alert rules.</p>
            <div class="relative mt-2">
              <button class="btn btn-ghost btn-xs absolute right-2 top-2 z-10" @click="copy(curlCommand, 'curl')"><component :is="copied === 'curl' ? Check : Copy" :size="14" /> {{ copied === 'curl' ? 'Copied' : 'Copy' }}</button>
              <div class="mockup-code overflow-x-auto text-xs">
                <pre data-prefix="$"><code>curl -X POST /api/ingest \</code></pre>
                <pre data-prefix=" "><code>  -H "x-api-key: cd_live_xxx" \</code></pre>
                <pre data-prefix=" "><code>  -H "content-type: application/json" \</code></pre>
                <pre data-prefix=" "><code>  -d '{"runs":[{"jobName":"backup",</code></pre>
                <pre data-prefix=" "><code>    "status":"SUCCESS","durationMs":820}]}'</code></pre>
                <pre class="bg-success text-success-content" data-prefix="→"><code>{"accepted":1,"rejected":[],"ids":["..."]}</code></pre>
              </div>
            </div>
            <div class="alert alert-info mt-4 text-sm">Accepted statuses: <span class="font-mono">SUCCESS · FAILED · TIMEOUT · SKIPPED · INTERRUPTED · RUNNING</span>. Triggers: <span class="font-mono">SCHEDULED · MANUAL · RETRY · CATCH_UP</span>.</div>
          </div>
        </div>

        <div id="endpoints" class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <div class="flex items-center gap-2"><BookOpen :size="20" class="text-accent" /><h2 class="card-title text-xl">Core endpoints</h2></div>
            <div class="overflow-x-auto">
              <table class="table table-sm">
                <thead><tr><th>Method</th><th>Path</th><th>Description</th><th /></tr></thead>
                <tbody>
                  <tr v-for="e in endpoints" :key="e.path">
                    <td><span class="badge badge-sm" :class="e.method === 'GET' ? 'badge-info' : 'badge-success'">{{ e.method }}</span></td>
                    <td><code class="text-xs">{{ e.path }}</code></td>
                    <td class="text-sm text-base-content/60">{{ e.desc }}</td>
                    <td><ArrowUpRight :size="14" class="text-base-content/30" /></td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div id="webhooks" class="card border border-base-200 bg-base-100">
          <div class="card-body">
            <div class="flex items-center gap-2"><Webhook :size="20" class="text-warning" /><h2 class="card-title text-xl">Alert delivery</h2></div>
            <p class="text-sm text-base-content/60">Alert rules evaluate on ingested and executed failures. Connected execution agents deliver queued webhooks. Matching rules create a delivery record with the JSON payload, response code and timestamp — visible on each run's detail page.</p>
            <div class="grid gap-3 sm:grid-cols-3">
              <div class="rounded-xl border border-base-200 p-3"><div class="text-xs font-bold uppercase tracking-wider text-base-content/40">Webhook</div><p class="mt-1 text-xs text-base-content/60">JSON POST to the configured HTTP or HTTPS endpoint</p></div>
              <div class="rounded-xl border border-base-200 p-3"><div class="text-xs font-bold uppercase tracking-wider text-base-content/40">Email</div><p class="mt-1 text-xs text-base-content/60">Requires an email provider</p></div>
              <div class="rounded-xl border border-base-200 p-3"><div class="text-xs font-bold uppercase tracking-wider text-base-content/40">Slack</div><p class="mt-1 text-xs text-base-content/60">Incoming webhook with run context</p></div>
            </div>
          </div>
        </div>
      </div>
    </section>
  </div>
</template>
