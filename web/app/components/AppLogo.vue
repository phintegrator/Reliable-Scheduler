<script setup lang="ts">
const props = withDefaults(defineProps<{ size?: number; showText?: boolean }>(), { size: 32, showText: true })
const size = computed(() => props.size)
</script>

<template>
  <div class="flex items-center gap-2.5">
    <div
      class="relative grid shrink-0 place-items-center rounded-xl bg-primary text-primary-content shadow-lg shadow-primary/25"
      :style="{ width: `${size}px`, height: `${size}px` }"
    >
      <svg :width="size * 0.62" :height="size * 0.62" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round">
        <path d="M4 14h4l3-8 4 12 3-6h2" />
      </svg>
      <span class="absolute -right-0.5 -top-0.5 size-2 rounded-full bg-success ring-2 ring-base-100" />
    </div>
    <span v-if="showText !== false" class="text-lg font-extrabold tracking-tight">Cadence<span class="text-primary">.</span></span>
  </div>
</template>
