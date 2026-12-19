<script setup lang="ts">
import {
  Search, CornerDownLeft, X, ArrowUp, ArrowDown, LayoutDashboard, ListTodo, ScrollText,
  BellRing, Users, KeyRound, CreditCard, Settings, BookOpen, Activity, Sun, Moon,
} from '@lucide/vue'

type PaletteItem = {
  id: string
  label: string
  group: string
  icon: any
  hint?: string
  action: () => void
}

const router = useRouter()
const theme = useTheme()
const open = ref(false)
const query = ref('')
const activeIndex = ref(0)
const dialogRef = ref<HTMLDialogElement | null>(null)
const inputRef = ref<HTMLInputElement | null>(null)
const isMac = ref(false)

const items = computed<PaletteItem[]>(() => {
  const navigation = [
    { label: 'Overview', path: '/dashboard', icon: LayoutDashboard },
    { label: 'Jobs', path: '/dashboard/jobs', icon: ListTodo },
    { label: 'Run history', path: '/dashboard/runs', icon: ScrollText },
    { label: 'Alerts', path: '/dashboard/alerts', icon: BellRing },
  ].map(l => ({ id: l.path, label: l.label, group: 'Navigate', icon: l.icon, action: () => router.push(l.path) }))

  const manage = [
    { label: 'Team', path: '/dashboard/team', icon: Users },
    { label: 'API keys', path: '/dashboard/api-keys', icon: KeyRound },
    { label: 'Billing', path: '/dashboard/billing', icon: CreditCard },
    { label: 'Settings', path: '/dashboard/settings', icon: Settings },
  ].map(l => ({ id: l.path, label: l.label, group: 'Manage', icon: l.icon, action: () => router.push(l.path) }))

  const resources = [
    { label: 'API docs', path: '/docs', icon: BookOpen },
    { label: 'System status', path: '/status', icon: Activity },
  ].map(l => ({ id: l.path, label: l.label, group: 'Resources', icon: l.icon, action: () => router.push(l.path) }))

  const dark = theme.current.value === 'dark'
  const actions: PaletteItem[] = [{
    id: 'toggle-theme',
    label: dark ? 'Switch to light theme' : 'Switch to dark theme',
    group: 'Actions',
    icon: dark ? Sun : Moon,
    action: () => theme.set(dark ? 'light' : 'dark'),
  }]

  return [...navigation, ...manage, ...resources, ...actions]
})

const filtered = computed(() => {
  const q = query.value.trim().toLowerCase()
  return q ? items.value.filter(i => i.label.toLowerCase().includes(q) || i.group.toLowerCase().includes(q)) : items.value
})

const grouped = computed(() => ['Navigate', 'Manage', 'Resources', 'Actions']
  .map(group => ({ group, items: filtered.value.filter(i => i.group === group) }))
  .filter(section => section.items.length))

function indexOf(item: PaletteItem) {
  return filtered.value.findIndex(i => i.id === item.id)
}

function scrollActive() {
  nextTick(() => {
    document.querySelector('[data-palette-active="true"]')?.scrollIntoView({ block: 'nearest' })
  })
}

async function openPalette() {
  if (dialogRef.value?.open) return
  open.value = true
  query.value = ''
  activeIndex.value = 0
  await nextTick()
  dialogRef.value?.showModal()
  inputRef.value?.focus()
}

function closePalette() {
  dialogRef.value?.close()
  open.value = false
}

function run(item?: PaletteItem) {
  if (!item) return
  closePalette()
  item.action()
}

function onGlobalKey(e: KeyboardEvent) {
  if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
    e.preventDefault()
    if (open.value) closePalette()
    else void openPalette()
    return
  }
  if (!open.value) return
  if (e.key === 'ArrowDown') {
    e.preventDefault()
    activeIndex.value = filtered.value.length ? (activeIndex.value + 1) % filtered.value.length : 0
    scrollActive()
  } else if (e.key === 'ArrowUp') {
    e.preventDefault()
    activeIndex.value = filtered.value.length ? (activeIndex.value - 1 + filtered.value.length) % filtered.value.length : 0
    scrollActive()
  } else if (e.key === 'Enter') {
    if ((e.target as HTMLElement)?.tagName === 'BUTTON') return
    e.preventDefault()
    run(filtered.value[activeIndex.value])
  }
}

watch(query, () => { activeIndex.value = 0 })
onMounted(() => {
  isMac.value = /Mac|iPhone|iPad/.test(navigator.platform || navigator.userAgent)
  window.addEventListener('keydown', onGlobalKey)
})
onUnmounted(() => window.removeEventListener('keydown', onGlobalKey))
</script>

<template>
  <div>
    <button class="btn btn-ghost btn-sm gap-2 text-base-content/60" aria-keyshortcuts="Control+K Meta+K" @click="openPalette">
      <Search :size="17" />
      <span class="hidden xl:inline">Search anything…</span>
      <kbd class="hidden kbd kbd-sm xl:inline-flex">{{ isMac ? '⌘' : 'Ctrl' }} K</kbd>
    </button>

    <dialog ref="dialogRef" class="modal" :class="{ 'modal-open': open }" @close="open = false">
      <div class="modal-box w-[calc(100%-1rem)] max-w-xl p-0">
        <div class="flex items-center gap-3 border-b border-base-200 px-4">
          <Search :size="20" class="shrink-0 text-base-content/40" />
          <input
            ref="inputRef"
            v-model="query"
            class="input input-ghost w-full border-0 bg-transparent px-0 text-base font-medium focus:outline-none"
            placeholder="Jump to a page or action…"
            aria-label="Search pages and actions"
          />
          <button class="btn btn-ghost btn-xs btn-circle" aria-label="Close" @click="closePalette"><X :size="16" /></button>
        </div>

        <div class="max-h-[min(24rem,calc(100dvh-14rem))] overflow-y-auto p-2">
          <template v-for="section in grouped" :key="section.group">
            <div class="px-3 pb-1 pt-3 text-[10px] font-bold uppercase tracking-widest text-base-content/40">{{ section.group }}</div>
            <button
              v-for="item in section.items"
              :key="item.id"
              :data-palette-active="indexOf(item) === activeIndex"
              class="flex w-full items-center gap-3 rounded-xl px-3 py-2.5 text-left transition"
              :class="indexOf(item) === activeIndex ? 'bg-primary/10 text-primary' : 'hover:bg-base-200'"
              @mouseenter="activeIndex = indexOf(item)"
              @click="run(item)"
            >
              <span class="grid size-8 shrink-0 place-items-center rounded-lg bg-base-200"><component :is="item.icon" :size="17" /></span>
              <span class="flex-1 text-sm font-semibold">{{ item.label }}</span>
              <CornerDownLeft v-if="indexOf(item) === activeIndex" :size="14" />
            </button>
          </template>
          <div v-if="!filtered.length" class="p-8 text-center text-sm text-base-content/50">No results for “{{ query }}”</div>
        </div>

        <div class="flex flex-wrap items-center justify-between gap-2 border-t border-base-200 px-4 py-2 text-[11px] text-base-content/40">
          <span>Cadence command palette</span>
          <span class="flex items-center gap-2">
            <kbd class="kbd kbd-xs flex items-center gap-0.5"><ArrowUp :size="10" /><ArrowDown :size="10" /></kbd> navigate
            <kbd class="kbd kbd-xs">↵</kbd> open
            <kbd class="kbd kbd-xs">esc</kbd> close
          </span>
        </div>
      </div>
      <form method="dialog" class="modal-backdrop"><button @click="closePalette">close</button></form>
    </dialog>
  </div>
</template>
