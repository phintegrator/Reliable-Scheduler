<script setup lang="ts">
import { STATUS_META, type RunStatus } from '~~/shared/constants'
const props = withDefaults(defineProps<{ status: string; showDot?: boolean }>(), { showDot: true })
const meta = computed(() => STATUS_META[(props.status as RunStatus)] || { label: props.status, badge: 'badge-ghost', dot: 'bg-base-content/40' })
</script>

<template>
  <span class="badge badge-sm gap-1.5 font-semibold" :class="meta.badge">
    <span v-if="showDot" class="size-1.5 rounded-full" :class="meta.dot" />
    {{ meta.label }}
  </span>
</template>
