<script setup lang="ts">
const props = withDefaults(defineProps<{ values: number[]; color?: string; height?: number }>(), { color: 'var(--color-primary)', height: 48 })
const max = computed(() => Math.max(1, ...props.values))
const points = computed(() => props.values.map((v, i) => `${(i / Math.max(1, props.values.length - 1)) * 100},${28 - (v / max.value) * 24}`).join(' '))
</script>

<template>
  <svg viewBox="0 0 100 30" preserveAspectRatio="none" class="w-full" :style="{ height: `${height}px` }">
    <polyline :points="points" fill="none" :stroke="color" stroke-width="2" vector-effect="non-scaling-stroke" stroke-linecap="round" stroke-linejoin="round" />
  </svg>
</template>
