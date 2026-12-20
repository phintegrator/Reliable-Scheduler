<script setup lang="ts">
import { UserRound, Building2, Palette, Bell, ShieldAlert, Check, Sun, Moon, Trash2, Sparkles } from '@lucide/vue'
import { THEMES } from '~~/shared/constants'
definePageMeta({ layout: 'dashboard', middleware: 'auth', title: 'Settings' })
useHead({ title: 'Settings' })
const api = useApi()
const auth = useAuth()
const toast = useToast()
const theme = useTheme()
const tab = ref<'profile' | 'workspace' | 'appearance' | 'notifications' | 'danger'>('profile')
const colors = ['#570df8', '#f000b8', '#37cdbe', '#ff9900', '#e11d48', '#0ea5e9', '#22c55e', '#64748b']

const profile = reactive({ name: '', bio: '', avatarColor: '' })
const workspace = reactive({ name: '', description: '' })
const prefs = reactive({ failures: true, digest: true, weekly: false, quota: true })

function syncFromAuth() {
  const user = auth.user.value
  if (user) {
    profile.name = user.name || ''
    profile.bio = user.bio || ''
    profile.avatarColor = user.avatarColor || colors[0]
    prefs.failures = user.emailNotifications ?? true
    prefs.digest = user.digestNotifications ?? true
    prefs.weekly = user.weeklyNotifications ?? false
    prefs.quota = user.quotaNotifications ?? true
  }
  const current = auth.activeWorkspace.value
  if (current) {
    workspace.name = current.name || ''
    workspace.description = current.description || ''
  }
}
watch(() => [auth.user.value?.id, auth.activeId.value], syncFromAuth, { immediate: true })

async function saveProfile() {
  await api.patch('/api/profile', { name: profile.name, bio: profile.bio, avatarColor: profile.avatarColor })
  await auth.refresh()
  toast.success('Profile saved')
}
async function saveWorkspace() {
  await api.patch(`/api/workspaces/${auth.activeId.value}`, { name: workspace.name, description: workspace.description.trim() || null })
  await auth.refresh()
  toast.success('Workspace saved')
}
async function savePrefs() {
  await api.patch('/api/profile', {
    emailNotifications: prefs.failures,
    digestNotifications: prefs.digest,
    weeklyNotifications: prefs.weekly,
    quotaNotifications: prefs.quota,
  })
  await auth.refresh()
  toast.success('Notification preferences saved')
}
type ThemeItem = (typeof THEMES)[number]
const grouped = computed(() => {
  const map = new Map<string, ThemeItem[]>()
  for (const t of THEMES) { const arr = map.get(t.group) || []; arr.push(t); map.set(t.group, arr) }
  return Array.from(map.entries())
})
</script>

<template>
  <div>
    <PageHeader eyebrow="Preferences" title="Settings" subtitle="Tune your profile, workspace and experience." />

    <div class="grid gap-5 lg:grid-cols-[220px_1fr]">
      <ul class="menu rounded-box border border-base-200 bg-base-100 p-2">
        <li><button :class="{ active: tab === 'profile' }" @click="tab = 'profile'"><UserRound :size="16" /> Profile</button></li>
        <li><button :class="{ active: tab === 'workspace' }" @click="tab = 'workspace'"><Building2 :size="16" /> Workspace</button></li>
        <li><button :class="{ active: tab === 'appearance' }" @click="tab = 'appearance'"><Palette :size="16" /> Appearance <span class="badge badge-xs">35</span></button></li>
        <li><button :class="{ active: tab === 'notifications' }" @click="tab = 'notifications'"><Bell :size="16" /> Notifications</button></li>
        <li><button :class="{ active: tab === 'danger' }" @click="tab = 'danger'" class="text-error"><ShieldAlert :size="16" /> Advanced</button></li>
      </ul>

      <div class="min-w-0">
        <template v-if="tab === 'profile'">
          <div class="card border border-base-200 bg-base-100">
            <div class="card-body">
              <h2 class="card-title text-lg">Your profile</h2>
              <div class="mt-4 flex flex-wrap items-center gap-4">
                <UserAvatar :name="profile.name" :color="profile.avatarColor" :size="80" />
                <div><div class="font-bold">{{ profile.name }}</div><div class="text-sm text-base-content/50">{{ auth.user.value?.email }}</div><div class="mt-2 flex gap-1.5"><button v-for="c in colors" :key="c" class="size-6 rounded-full ring-2 ring-base-100" :class="{ 'ring-base-content': profile.avatarColor === c }" :style="{ backgroundColor: c }" @click="profile.avatarColor = c" /></div></div>
              </div>
              <div class="mt-5 grid gap-3 sm:grid-cols-2">
                <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Display name</span><input v-model="profile.name" class="input input-sm" /></label>
                <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Email</span><input :value="auth.user.value?.email" class="input input-sm" disabled /></label>
                <label class="form-control sm:col-span-2"><span class="label-text text-xs font-bold uppercase tracking-wider">Bio</span><textarea v-model="profile.bio" class="textarea textarea-sm" rows="2" placeholder="A little about you" /></label>
              </div>
              <div class="card-actions mt-4 justify-end"><button class="btn btn-primary btn-sm gap-2" @click="saveProfile"><Check :size="15" /> Save profile</button></div>
            </div>
          </div>
        </template>

        <template v-else-if="tab === 'workspace'">
          <div class="card border border-base-200 bg-base-100">
            <div class="card-body">
              <h2 class="card-title text-lg">Workspace details</h2>
              <div class="mt-4 grid gap-3 sm:grid-cols-2">
                <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Name</span><input v-model="workspace.name" class="input input-sm" :disabled="!auth.can('workspace:update')" /></label>
                <label class="form-control"><span class="label-text text-xs font-bold uppercase tracking-wider">Slug</span><input :value="auth.activeWorkspace.value?.slug" class="input input-sm" disabled /></label>
                <label class="form-control sm:col-span-2"><span class="label-text text-xs font-bold uppercase tracking-wider">Description</span><textarea v-model="workspace.description" class="textarea textarea-sm" rows="2" placeholder="What is this workspace for?" :disabled="!auth.can('workspace:update')" /></label>
              </div>
              <div class="alert mt-4 text-sm"><Building2 :size="17" /> Workspace plan: <strong>{{ auth.activeWorkspace.value?.plan }}</strong> · Your role: <strong>{{ auth.activeWorkspace.value?.role }}</strong></div>
              <div class="card-actions items-center justify-end gap-2">
                <span v-if="!auth.can('workspace:update')" class="text-xs text-base-content/50">Only owners and admins can edit workspace details.</span>
                <button v-if="auth.can('workspace:update')" class="btn btn-primary btn-sm gap-2" @click="saveWorkspace"><Check :size="15" /> Save workspace</button>
              </div>
            </div>
          </div>
        </template>

        <template v-else-if="tab === 'appearance'">
          <div class="card border border-base-200 bg-base-100">
            <div class="card-body">
              <div class="flex flex-wrap items-center justify-between gap-2"><div><h2 class="card-title text-lg">Appearance</h2><p class="text-xs text-base-content/50">All 35 DaisyUI themes. Pick the one that fits your mood.</p></div><span class="badge badge-primary">{{ theme.current.value }}</span></div>
              <div v-for="[group, items] in grouped" :key="group" class="mt-5">
                <div class="mb-2 flex items-center gap-2 text-[11px] font-bold uppercase tracking-widest text-base-content/40"><Sun :size="13" /> {{ group }}</div>
                <div class="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
                  <button v-for="t in items" :key="t.id" class="card card-hover overflow-hidden border text-left" :class="theme.current.value === t.id ? 'border-primary ring-2 ring-primary/30' : 'border-base-200'" :data-theme="t.id" @click="theme.set(t.id)">
                    <div class="flex h-20 items-center justify-center gap-1.5 bg-base-200 p-3">
                      <span class="size-7 rounded-lg bg-primary" /><span class="size-7 rounded-lg bg-secondary" /><span class="size-7 rounded-lg bg-accent" /><span class="size-7 rounded-lg bg-neutral" />
                    </div>
                    <div class="flex items-center justify-between bg-base-100 px-3 py-2 text-sm font-semibold text-base-content"><span>{{ t.label }}</span><Check v-if="theme.current.value === t.id" :size="15" class="text-primary" /><Moon v-else :size="14" class="text-base-content/25" /></div>
                  </button>
                </div>
              </div>
            </div>
          </div>
        </template>

        <template v-else-if="tab === 'notifications'">
          <div class="card border border-base-200 bg-base-100">
            <div class="card-body">
              <h2 class="card-title text-lg">Notification preferences</h2>
              <div class="mt-4 space-y-3">
                <label v-for="p in [
                  { key: 'failures', label: 'Failure alerts', desc: 'Instant notification when a job fails or times out.' },
                  { key: 'digest', label: 'Daily digest', desc: 'A summary of every run at the end of your day.' },
                  { key: 'weekly', label: 'Weekly report', desc: 'Success rate, trends and quota usage every Monday.' },
                  { key: 'quota', label: 'Quota warnings', desc: 'Get notified at 80% and 100% of your monthly runs.' },
                ]" :key="p.key" class="flex items-center justify-between rounded-xl bg-base-200/50 p-4">
                  <div><div class="text-sm font-semibold">{{ p.label }}</div><div class="text-xs text-base-content/50">{{ p.desc }}</div></div>
                  <input v-model="(prefs as any)[p.key]" type="checkbox" class="toggle toggle-primary" />
                </label>
              </div>
              <div class="card-actions mt-4 justify-end"><button class="btn btn-primary btn-sm gap-2" @click="savePrefs"><Check :size="15" /> Save preferences</button></div>
            </div>
          </div>
        </template>

        <template v-else>
          <div class="card border border-error/30 bg-base-100">
            <div class="card-body">
              <h2 class="card-title text-lg text-error">Advanced</h2>
              <p class="text-sm text-base-content/60">Workspace deletion and data export are handled by enterprise support. Your data always remains yours.</p>
              <div class="mt-4 flex flex-wrap gap-2"><NuxtLink to="/docs" class="btn btn-outline btn-sm">Export via API</NuxtLink><NuxtLink to="/pricing" class="btn btn-outline btn-sm">Enterprise plan</NuxtLink></div>
              <div class="divider my-3" />
              <div class="text-xs text-base-content/40">Workspace ID: <code class="font-mono">{{ auth.activeId.value }}</code></div>
              <div class="text-xs text-base-content/40">User ID: <code class="font-mono">{{ auth.user.value?.id }}</code></div>
            </div>
          </div>
        </template>
      </div>
    </div>
  </div>
</template>
