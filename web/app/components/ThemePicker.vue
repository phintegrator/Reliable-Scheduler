<script setup lang="ts">
import { Palette, Check } from '@lucide/vue'
import { THEMES } from '~~/shared/constants'
const theme = useTheme()
type ThemeItem = (typeof THEMES)[number]
const groups = computed(() => {
  const map = new Map<string, ThemeItem[]>()
  for (const t of THEMES) {
    const list = map.get(t.group) || []
    list.push(t)
    map.set(t.group, list)
  }
  return Array.from(map.entries())
})
</script>

<template>
  <details class="dropdown dropdown-end">
    <summary class="btn btn-ghost btn-sm gap-2" aria-label="Change theme">
      <Palette :size="18" />
      <span class="hidden lg:inline">Theme</span>
    </summary>
    <div class="dropdown-content z-50 mt-2 w-[min(22rem,calc(100vw-2rem))] rounded-box border border-base-300 bg-base-100 p-3 shadow-2xl">
      <div class="mb-2 flex items-center justify-between">
        <span class="text-xs font-bold uppercase tracking-widest text-base-content/50">35 DaisyUI themes</span>
        <span class="badge badge-primary badge-sm">{{ theme.current.value }}</span>
      </div>
      <div class="max-h-[min(22rem,calc(100dvh-11rem))] overflow-y-auto pr-1">
        <div v-for="[group, items] in groups" :key="group" class="mb-3">
          <div class="mb-1.5 text-[10px] font-bold uppercase tracking-widest text-base-content/40">{{ group }}</div>
          <div class="grid grid-cols-2 gap-1.5">
            <button
              v-for="t in items"
              :key="t.id"
              :data-theme="t.id"
              class="flex items-center gap-2 rounded-lg border bg-base-100 px-2 py-1.5 text-left text-xs font-medium text-base-content transition hover:bg-base-200"
              :class="theme.current.value === t.id ? 'border-primary ring-1 ring-primary' : 'border-base-200'"
              @click="theme.set(t.id)"
            >
              <span class="flex -space-x-1">
                <span class="size-3 rounded-full bg-primary ring-1 ring-base-100" />
                <span class="size-3 rounded-full bg-secondary ring-1 ring-base-100" />
                <span class="size-3 rounded-full bg-accent ring-1 ring-base-100" />
              </span>
              <span class="flex-1 truncate">{{ t.label }}</span>
              <Check v-if="theme.current.value === t.id" :size="13" class="text-primary" />
            </button>
          </div>
        </div>
      </div>
    </div>
  </details>
</template>
