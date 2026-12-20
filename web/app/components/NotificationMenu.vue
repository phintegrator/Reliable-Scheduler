<script setup lang="ts">
import { Bell, CheckCheck, CircleAlert, Clock3, Info, ArrowRight } from '@lucide/vue'
const api = useApi()
const items = ref<any[]>([])
const unread = computed(() => items.value.filter(n => !n.read).length)
let timer: ReturnType<typeof setInterval> | null = null
let loading = false

async function load() {
  if (loading) return
  loading = true
  try {
    items.value = await api.get<any[]>('/api/notifications')
  } catch {
  } finally { loading = false }
}
async function markAll() {
  await api.post('/api/notifications/read-all')
  items.value = items.value.map(i => ({ ...i, read: true }))
  useToast().success('All notifications marked as read')
}
async function markOne(id: string) {
  await api.patch(`/api/notifications/${id}`, { read: true })
  const n = items.value.find(i => i.id === id)
  if (n) n.read = true
}
function onVisible() {
  if (document.visibilityState === 'visible') void load()
}
onMounted(() => {
  void load()
  timer = setInterval(() => { if (document.visibilityState === 'visible') void load() }, 30_000)
  window.addEventListener('focus', onVisible)
  document.addEventListener('visibilitychange', onVisible)
})
onUnmounted(() => {
  if (timer) clearInterval(timer)
  window.removeEventListener('focus', onVisible)
  document.removeEventListener('visibilitychange', onVisible)
})
</script>

<template>
  <details class="dropdown dropdown-end">
    <summary class="btn btn-ghost btn-sm btn-circle" aria-label="Notifications">
      <div class="indicator">
        <Bell :size="19" />
        <span v-if="unread" class="badge badge-xs badge-error indicator-item">{{ unread > 9 ? '9+' : unread }}</span>
      </div>
    </summary>
    <div class="dropdown-content z-50 mt-2 w-[min(24rem,calc(100vw-2rem))] rounded-box border border-base-300 bg-base-100 shadow-2xl">
      <div class="flex items-center justify-between border-b border-base-200 px-4 py-3">
        <div>
          <div class="font-bold">Notifications</div>
          <div class="text-xs text-base-content/50">{{ unread }} unread</div>
        </div>
        <button v-if="unread" class="btn btn-ghost btn-xs gap-1 text-primary" @click="markAll"><CheckCheck :size="14" /> Mark all read</button>
      </div>
      <div class="max-h-96 overflow-y-auto">
        <div v-if="!items.length" class="p-8 text-center text-sm text-base-content/50">You're all caught up.</div>
        <div v-for="n in items" :key="n.id" class="flex gap-3 border-b border-base-200/70 px-4 py-3 last:border-0" :class="{ 'bg-primary/5': !n.read }">
          <span class="mt-0.5 grid size-8 shrink-0 place-items-center rounded-lg" :class="n.type === 'ERROR' ? 'bg-error/10 text-error' : 'bg-info/10 text-info'">
            <component :is="n.type === 'ERROR' ? CircleAlert : n.type === 'WARNING' ? Clock3 : Info" :size="16" />
          </span>
          <div class="min-w-0 flex-1">
            <NuxtLink :to="n.link || '/dashboard'" class="block truncate text-sm font-semibold hover:underline" @click="markOne(n.id)">{{ n.title }}</NuxtLink>
            <p class="line-clamp-2 text-xs text-base-content/50">{{ n.body }}</p>
            <span class="text-[10px] text-base-content/35">{{ timeAgo(n.createdAt) }}</span>
          </div>
          <button v-if="!n.read" class="btn btn-ghost btn-xs" aria-label="Mark read" @click="markOne(n.id)"><ArrowRight :size="14" /></button>
        </div>
      </div>
    </div>
  </details>
</template>
