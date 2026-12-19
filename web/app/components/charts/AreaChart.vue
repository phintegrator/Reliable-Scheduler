<script setup lang="ts">
const props = withDefaults(defineProps<{ series: { label: string; date?: string; total: number; success: number; failed: number }[]; height?: number }>(), { height: 220 })
const uid = useId().replace(/:/g, '')
const W = 800
const H = computed(() => props.height)
const padX = 36
const padY = 18
const max = computed(() => Math.max(1, ...props.series.map(s => s.total)))

function x(i: number) { return padX + (i * (W - padX * 2)) / Math.max(1, props.series.length - 1) }
function y(v: number) { return H.value - padY - (v / max.value) * (H.value - padY * 2) }
function line(key: 'total' | 'success' | 'failed') {
  return props.series.map((s, i) => `${i === 0 ? 'M' : 'L'} ${x(i).toFixed(1)} ${y(s[key]).toFixed(1)}`).join(' ')
}
function area(key: 'total' | 'success') {
  return `${line(key)} L ${x(props.series.length - 1).toFixed(1)} ${H.value - padY} L ${x(0).toFixed(1)} ${H.value - padY} Z`
}
const gridLines = computed(() => [0, 0.25, 0.5, 0.75, 1].map(f => ({ y: padY + f * (H.value - padY * 2), label: Math.round(max.value * (1 - f)) })))
const labelIndexes = computed(() => props.series.map((_, i) => i).filter(i => i % Math.max(1, Math.ceil(props.series.length / 7)) === 0))
</script>

<template>
  <div class="w-full">
    <svg :viewBox="`0 0 ${W} ${H}`" class="w-full overflow-visible" :style="{ height: `${height}px` }" preserveAspectRatio="none" role="img" aria-label="Run volume over time">
      <defs>
        <linearGradient :id="`area-${uid}`" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stop-color="var(--color-primary)" stop-opacity="0.38" />
          <stop offset="100%" stop-color="var(--color-primary)" stop-opacity="0" />
        </linearGradient>
        <linearGradient :id="`success-${uid}`" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stop-color="var(--color-success)" stop-opacity="0.22" />
          <stop offset="100%" stop-color="var(--color-success)" stop-opacity="0" />
        </linearGradient>
      </defs>
      <g v-for="g in gridLines" :key="g.y">
        <line :x1="padX" :x2="W - padX" :y1="g.y" :y2="g.y" stroke="var(--color-base-content)" stroke-opacity="0.1" stroke-dasharray="4 5" />
        <text :x="2" :y="g.y + 4" font-size="11" fill="var(--color-base-content)" fill-opacity="0.45">{{ g.label }}</text>
      </g>
      <path :d="area('total')" :fill="`url(#area-${uid})`" />
      <path :d="area('success')" :fill="`url(#success-${uid})`" />
      <path :d="line('total')" fill="none" stroke="var(--color-primary)" stroke-width="3" stroke-linecap="round" stroke-linejoin="round" vector-effect="non-scaling-stroke" />
      <path :d="line('success')" fill="none" stroke="var(--color-success)" stroke-width="2" stroke-dasharray="5 4" stroke-linecap="round" vector-effect="non-scaling-stroke" />
      <g v-for="(s, i) in series" :key="s.date || s.label">
        <circle :cx="x(i)" :cy="y(s.total)" r="7" fill="transparent">
          <title>{{ s.label }}: {{ s.total }} runs · {{ s.success }} success · {{ s.failed }} failed</title>
        </circle>
        <circle :cx="x(i)" :cy="y(s.total)" r="3.2" fill="var(--color-primary)" stroke="var(--color-base-100)" stroke-width="1.5" />
      </g>
      <g v-for="i in labelIndexes" :key="`l-${i}`">
        <text :x="x(i)" :y="H - 2" text-anchor="middle" font-size="11" fill="var(--color-base-content)" fill-opacity="0.5">{{ series[i]?.label }}</text>
      </g>
    </svg>
  </div>
</template>
