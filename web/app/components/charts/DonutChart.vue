<script setup lang="ts">
const props = withDefaults(defineProps<{ data: { label: string; value: number; color: string }[]; size?: number; thickness?: number }>(), { size: 180, thickness: 22 })
const total = computed(() => props.data.reduce((sum, d) => sum + d.value, 0))
const radius = computed(() => (props.size - props.thickness) / 2)
const circumference = computed(() => 2 * Math.PI * radius.value)
const segments = computed(() => {
  let offset = 0
  return props.data.map(d => {
    const fraction = total.value ? d.value / total.value : 0
    const seg = { ...d, length: fraction * circumference.value, offset }
    offset += seg.length
    return seg
  })
})
</script>

<template>
  <div class="flex flex-wrap items-center justify-center gap-6">
    <div class="relative shrink-0" :style="{ width: `${size}px`, height: `${size}px` }">
      <svg :width="size" :height="size" :viewBox="`0 0 ${size} ${size}`" class="-rotate-90">
        <circle :cx="size / 2" :cy="size / 2" :r="radius" fill="none" stroke="oklch(var(--bc))" stroke-opacity="0.08" :stroke-width="thickness" />
        <circle
          v-for="seg in segments"
          :key="seg.label"
          :cx="size / 2" :cy="size / 2" :r="radius"
          fill="none" :stroke="seg.color" :stroke-width="thickness"
          :stroke-dasharray="`${seg.length} ${circumference - seg.length}`"
          :stroke-dashoffset="-seg.offset"
          stroke-linecap="butt"
        >
          <title>{{ seg.label }}: {{ seg.value }}</title>
        </circle>
      </svg>
      <div class="absolute inset-0 grid place-content-center text-center">
        <span class="text-3xl font-extrabold leading-none">{{ total }}</span>
        <span class="text-[10px] font-semibold uppercase tracking-widest text-base-content/50">total</span>
      </div>
    </div>
    <div class="min-w-36 space-y-2">
      <div v-for="seg in segments" :key="seg.label" class="flex items-center gap-2 text-sm">
        <span class="size-2.5 rounded-full" :style="{ background: seg.color }" />
        <span class="flex-1">{{ seg.label }}</span>
        <span class="font-bold tabular-nums">{{ seg.value }}</span>
        <span class="w-8 text-right text-xs text-base-content/40">{{ total ? Math.round((seg.value / total) * 100) : 0 }}%</span>
      </div>
    </div>
  </div>
</template>
