<script setup lang="ts">
import {
  LayoutDashboard, ListTodo, ScrollText, BellRing, Users, KeyRound, CreditCard, Settings,
  BookOpen, Activity, ChevronDown, Plus, LogOut, Menu, CirclePlus, Zap, X, Check, ShieldAlert,
} from '@lucide/vue'

const auth = useAuth()
const toast = useToast()
const route = useRoute()
const router = useRouter()

const primaryNav = [
  { label: 'Overview', to: '/dashboard', icon: LayoutDashboard },
  { label: 'Jobs', to: '/dashboard/jobs', icon: ListTodo },
  { label: 'Run history', to: '/dashboard/runs', icon: ScrollText },
  { label: 'Alerts', to: '/dashboard/alerts', icon: BellRing },
]
const manageNav = [
  { label: 'Team', to: '/dashboard/team', icon: Users },
  { label: 'API keys', to: '/dashboard/api-keys', icon: KeyRound },
  { label: 'Billing', to: '/dashboard/billing', icon: CreditCard },
  { label: 'Settings', to: '/dashboard/settings', icon: Settings },
]
const resourceNav = [
  { label: 'API docs', to: '/docs', icon: BookOpen },
  { label: 'System status', to: '/status', icon: Activity },
]
const navGroups = [
  { label: 'Workspace', items: primaryNav },
  { label: 'Manage', items: manageNav },
  { label: 'Resources', items: resourceNav },
]

function isActive(to: string) {
  if (to === '/dashboard') return route.path === '/dashboard'
  return route.path === to || route.path.startsWith(`${to}/`)
}

const dockItems = [
  { label: 'Home', to: '/dashboard', icon: LayoutDashboard },
  { label: 'Jobs', to: '/dashboard/jobs', icon: ListTodo },
  { label: 'Runs', to: '/dashboard/runs', icon: ScrollText },
  { label: 'Alerts', to: '/dashboard/alerts', icon: BellRing },
  { label: 'Settings', to: '/dashboard/settings', icon: Settings },
]
const title = computed(() => route.meta.title || 'Dashboard')
const drawer = ref(false)
watch(() => route.fullPath, () => { drawer.value = false })

type WorkspaceDialogMode = 'switch' | 'create' | null
const workspaceMode = ref<WorkspaceDialogMode>(null)
const workspaceDialog = ref<HTMLDialogElement | null>(null)
const newWorkspaceName = ref('')
const workspaceInput = ref<HTMLInputElement | null>(null)

watch(workspaceMode, async (mode) => {
  if (!mode) {
    workspaceDialog.value?.close()
    return
  }
  await nextTick()
  if (!workspaceDialog.value?.open) workspaceDialog.value?.showModal()
  if (mode === 'create') workspaceInput.value?.focus()
})

const resendingVerification = ref(false)
async function resendVerification() {
  if (resendingVerification.value) return
  resendingVerification.value = true
  try {
    const result = await $fetch<any>('/api/auth/resend-verification', { method: 'POST' })
    toast.success(result.delivery === 'log'
      ? 'Verification email written to the server outbox log.'
      : 'Verification email sent. Check your inbox.')
  } catch (e: any) {
    toast.error(e?.data?.statusMessage || 'Could not send verification email')
  } finally { resendingVerification.value = false }
}

function closeWorkspaceDialog() {
  workspaceMode.value = null
}

function selectWorkspace(id: string) {
  auth.selectWorkspace(id)
  closeWorkspaceDialog()
  router.push('/dashboard')
}

async function createWorkspace() {
  const name = newWorkspaceName.value.trim()
  if (name.length < 2) {
    toast.warning('Enter a workspace name')
    return
  }
  try {
    const ws = await $fetch<any>('/api/workspaces', { method: 'POST', body: { name }, headers: { 'x-workspace-id': auth.activeId.value } })
    await auth.refresh()
    auth.selectWorkspace(ws.id)
    newWorkspaceName.value = ''
    closeWorkspaceDialog()
    toast.success(`Workspace “${ws.name}” created`)
    router.push('/dashboard')
  } catch (e: any) { toast.error(e?.data?.statusMessage || 'Could not create workspace') }
}
</script>

<template>
  <div class="min-h-screen bg-base-200/45">
    <div class="drawer lg:drawer-open">
      <input id="app-drawer" v-model="drawer" type="checkbox" class="drawer-toggle" />
      <div class="drawer-content flex min-h-screen flex-col">
        <header class="navbar sticky top-0 z-30 min-h-14 gap-1 border-b border-base-200 bg-base-100/90 px-2 backdrop-blur-xl sm:min-h-16 sm:gap-2 sm:px-4">
          <label for="app-drawer" class="btn btn-ghost btn-sm btn-square lg:hidden" aria-label="Open menu"><Menu :size="20" /></label>
          <div class="flex min-w-0 flex-1 items-center gap-2">
            <span class="hidden text-sm font-semibold text-base-content/40 sm:inline">Workspace</span>
            <span class="hidden text-base-content/20 sm:inline">/</span>
            <span class="truncate text-xs font-bold sm:text-sm">{{ title }}</span>
          </div>
            <button class="btn btn-ghost btn-sm gap-1 lg:hidden" aria-label="Switch workspace" @click="workspaceMode = 'switch'">
              <span class="grid size-6 place-items-center rounded-md bg-primary text-[10px] font-extrabold text-primary-content">
                {{ (auth.activeWorkspace.value?.name || 'W')[0] }}
              </span>
              <span class="hidden max-w-20 truncate text-xs font-semibold sm:block">{{ auth.activeWorkspace.value?.name }}</span>
            </button>
            <NotificationMenu />
            <ThemePicker />
          <details class="dropdown dropdown-end">
            <summary class="btn btn-ghost btn-sm gap-1 sm:gap-2">
              <UserAvatar :name="auth.user.value?.name" :color="auth.user.value?.avatarColor" :size="32" />
              <span class="hidden max-w-28 truncate text-sm font-semibold xl:inline">{{ auth.user.value?.name }}</span>
              <ChevronDown :size="14" class="hidden sm:block" />
            </summary>
            <ul class="dropdown-content z-50 mt-2 w-56 max-w-[calc(100vw-1.5rem)] rounded-box border border-base-300 bg-base-100 p-2 shadow-2xl">
              <li class="menu-title text-xs">{{ auth.user.value?.email }}</li>
              <li><NuxtLink to="/dashboard/settings"><Settings :size="16" /> Profile settings</NuxtLink></li>
              <li><NuxtLink to="/pricing"><Zap :size="16" /> Plans & billing</NuxtLink></li>
              <li><button @click="auth.logout()"><LogOut :size="16" /> Log out</button></li>
            </ul>
          </details>
        </header>

        <main class="mx-auto w-full max-w-[1600px] flex-1 p-3 pb-24 sm:p-6 sm:pb-28 lg:p-8 lg:pb-8">
          <div v-if="auth.user.value && !auth.user.value.emailVerifiedAt" class="alert alert-warning mb-5 items-center text-sm">
            <ShieldAlert :size="18" class="shrink-0" />
            <span class="flex-1">Verify your email address to accept workspace invitations and recover your account.</span>
            <button class="btn btn-sm btn-warning" :disabled="resendingVerification" @click="resendVerification">
              <span v-if="resendingVerification" class="loading loading-spinner loading-xs" />
              <span v-else>Resend email</span>
            </button>
          </div>
          <slot />
        </main>
      </div>

      <aside class="drawer-side z-50">
        <label for="app-drawer" class="drawer-overlay z-50" aria-label="Close menu" />
        <div class="flex min-h-screen w-[min(19rem,calc(100vw-3rem))] flex-col border-r border-base-200 bg-base-100 sm:w-72">
          <div class="flex h-16 items-center gap-2 border-b border-base-200 px-5">
            <NuxtLink to="/" class="flex items-center gap-2"><AppLogo :size="32" /></NuxtLink>
          </div>

          <div class="p-3">
            <button
              class="flex w-full items-center gap-3 rounded-xl border border-base-200 bg-base-200/40 p-2.5 text-left transition hover:border-primary hover:bg-base-200"
              aria-label="Switch workspace"
              @click="workspaceMode = 'switch'"
            >
              <span class="grid size-9 shrink-0 place-items-center rounded-lg bg-primary text-sm font-extrabold text-primary-content">
                {{ (auth.activeWorkspace.value?.name || 'W')[0] }}
              </span>
              <span class="min-w-0 flex-1">
                <span class="block truncate text-sm font-bold leading-tight">{{ auth.activeWorkspace.value?.name || 'No workspace' }}</span>
                <span class="block text-[10px] font-semibold uppercase tracking-wider text-base-content/45">{{ auth.activeWorkspace.value?.role || '—' }}</span>
              </span>
              <ChevronDown :size="15" class="shrink-0 text-base-content/40" />
            </button>
          </div>

          <nav class="flex-1 space-y-4 overflow-y-auto px-3 pb-4">
            <div v-for="group in navGroups" :key="group.label">
              <div class="mb-1 flex items-center gap-2 px-3 text-[10px] font-bold uppercase tracking-[0.16em] text-base-content/35">
                <span class="h-px flex-1 bg-base-200" />{{ group.label }}
              </div>
              <ul class="space-y-0.5">
                <li v-for="item in group.items" :key="item.to">
                  <NuxtLink
                    :to="item.to"
                    class="group flex w-full items-center gap-3 rounded-xl px-3 py-2 text-sm font-medium text-base-content/60 transition-colors hover:bg-base-200/70 hover:text-base-content"
                    :class="isActive(item.to) ? 'sidebar-active' : ''"
                  >
                    <span
                      class="grid size-7 shrink-0 place-items-center rounded-lg transition-colors"
                      :class="isActive(item.to) ? 'bg-primary text-primary-content' : 'bg-base-200/70 text-base-content/50 group-hover:bg-base-200 group-hover:text-base-content'"
                    >
                      <component :is="item.icon" :size="16" />
                    </span>
                    <span class="truncate">{{ item.label }}</span>
                    <span v-if="isActive(item.to)" class="ml-auto size-1.5 rounded-full bg-primary" />
                  </NuxtLink>
                </li>
              </ul>
            </div>
          </nav>

          <div class="border-t border-base-200 p-3">
            <div v-if="auth.activeWorkspace.value?.plan === 'FREE'" class="rounded-2xl bg-gradient-to-br from-primary to-secondary p-4 text-primary-content shadow-lg">
              <div class="flex items-center gap-1.5 text-xs font-bold uppercase tracking-wider"><Zap :size="14" /> Unlock more</div>
              <p class="mt-1 text-xs opacity-85">More runs, seats, alerts and 90-day retention.</p>
              <NuxtLink to="/dashboard/billing" class="btn btn-sm mt-3 w-full bg-base-100 text-base-content border-0 hover:bg-base-200">Upgrade plan</NuxtLink>
            </div>
            <NuxtLink to="/dashboard/settings" class="mt-3 flex items-center gap-3 rounded-xl p-2 hover:bg-base-200">
              <UserAvatar :name="auth.user.value?.name" :color="auth.user.value?.avatarColor" :size="36" />
              <div class="min-w-0 flex-1">
                <div class="truncate text-sm font-semibold">{{ auth.user.value?.name }}</div>
                <div class="truncate text-[11px] text-base-content/50">{{ auth.user.value?.email }}</div>
              </div>
            </NuxtLink>
          </div>
        </div>
      </aside>
    </div>

    <div class="dock dock-sm fixed inset-x-0 bottom-0 z-40 border-t border-base-200 bg-base-100/95 backdrop-blur-xl lg:hidden">
      <NuxtLink
        v-for="item in dockItems"
        :key="item.to"
        :to="item.to"
        class="gap-0.5"
        active-class="text-primary"
      >
        <component :is="item.icon" :size="20" />
        <span class="dock-label">{{ item.label }}</span>
      </NuxtLink>
    </div>

    <dialog
      ref="workspaceDialog"
      class="modal"
      :class="{ 'modal-open': !!workspaceMode }"
      @close="workspaceMode = null"
    >
      <div class="modal-box w-[calc(100%-1rem)] max-w-md p-0">
        <template v-if="workspaceMode === 'switch'">
          <div class="flex items-center justify-between border-b border-base-200 px-4 py-3">
            <div>
              <h3 class="text-lg font-extrabold">Switch workspace</h3>
              <p class="text-xs text-base-content/50">{{ auth.workspaces.value.length }} workspaces available</p>
            </div>
            <button class="btn btn-ghost btn-sm btn-circle" aria-label="Close" @click="closeWorkspaceDialog"><X :size="17" /></button>
          </div>
          <div class="max-h-[min(22rem,calc(100dvh-14rem))] overflow-y-auto p-2">
            <button
              v-for="ws in auth.workspaces.value"
              :key="ws.id"
              class="flex w-full items-center gap-3 rounded-xl px-3 py-2.5 text-left transition hover:bg-base-200/70"
              :class="ws.id === auth.activeId.value ? 'sidebar-active' : ''"
              @click="selectWorkspace(ws.id)"
            >
              <span
                class="grid size-9 shrink-0 place-items-center rounded-xl text-sm font-extrabold"
                :class="ws.id === auth.activeId.value ? 'bg-primary text-primary-content' : 'bg-base-200 text-base-content/60'"
              >
                {{ (ws.name || 'W')[0] }}
              </span>
              <span class="min-w-0 flex-1">
                <span class="block truncate text-sm font-semibold">{{ ws.name }}</span>
                <span class="block text-[11px] text-base-content/45">{{ titleCase(ws.role) }} · {{ ws.plan }}</span>
              </span>
              <span class="badge badge-xs" :class="ws.plan === 'FREE' ? 'badge-ghost' : 'badge-primary'">{{ ws.plan }}</span>
              <Check v-if="ws.id === auth.activeId.value" :size="16" class="shrink-0 text-primary" />
            </button>
            <div class="my-2 h-px bg-base-200" />
            <button class="flex w-full items-center gap-3 rounded-xl px-3 py-2.5 text-left text-sm font-semibold text-primary transition hover:bg-primary/10" @click="workspaceMode = 'create'">
              <span class="grid size-9 shrink-0 place-items-center rounded-xl bg-primary/10"><CirclePlus :size="17" /></span>
              New workspace
            </button>
          </div>
        </template>

        <template v-else-if="workspaceMode === 'create'">
          <div class="flex items-center justify-between border-b border-base-200 px-4 py-3">
            <div>
              <h3 class="text-lg font-extrabold">New workspace</h3>
              <p class="text-xs text-base-content/50">Create a separate space for a team or project.</p>
            </div>
            <button class="btn btn-ghost btn-sm btn-circle" aria-label="Close" @click="closeWorkspaceDialog"><X :size="17" /></button>
          </div>
          <form class="space-y-3 p-4" @submit.prevent="createWorkspace">
            <label class="form-control">
              <span class="label-text text-xs font-bold uppercase tracking-wider">Workspace name</span>
              <input ref="workspaceInput" v-model="newWorkspaceName" class="input" placeholder="Acme Automation" required />
            </label>
            <div class="flex justify-end gap-2 pt-1">
              <button type="button" class="btn btn-ghost" @click="workspaceMode = 'switch'">Back</button>
              <button type="submit" class="btn btn-primary">Create</button>
            </div>
          </form>
        </template>
      </div>
      <form method="dialog" class="modal-backdrop"><button @click="closeWorkspaceDialog">close</button></form>
    </dialog>
  </div>
</template>
