<script setup lang="ts">
const props = withDefaults(defineProps<{ items: { label: string; value: number; color: string }[]; height?: number }>(), { height: 200 })
const max = computed(() => Math.max(1, ...props.items.map(i => i.value)))
</script>

<template>
  <div class="flex h-full items-end gap-2" :style="{ height: `${height}px` }">
    <div v-for="item in items" :key="item.label" class="group flex h-full flex-1 flex-col justify-end gap-1.5">
      <div class="relative flex-1 flex items-end">
        <div
          class="w-full rounded-t-md transition-all duration-500 group-hover:opacity-80"
          :style="{ height: `${Math.max(4, (item.value / max) * 100)}%`, background: item.color }"
        >
          <span class="absolute -top-5 left-1/2 hidden -translate-x-1/2 rounded bg-base-content px-1.5 py-0.5 text-[10px] font-bold text-base-100 group-hover:block">{{ item.value }}</span>
        </div>
      </div>
      <span class="truncate text-center text-[10px] font-medium text-base-content/50">{{ item.label }}</span>
    </div>
  </div>
</template>
