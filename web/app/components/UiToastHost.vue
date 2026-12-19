<script setup lang="ts">
import { CheckCircle2, CircleAlert, Info, TriangleAlert, X } from '@lucide/vue'
const toast = useToast()
const items = toast.items
const icons = { success: CheckCircle2, error: CircleAlert, warning: TriangleAlert, info: Info }
</script>

<template>
  <div class="toast toast-top toast-end z-[100]">
    <div
      v-for="item in items"
      :key="item.id"
      class="alert flex max-w-sm shadow-2xl animate-fade-up"
      :class="{
        'alert-success': item.kind === 'success',
        'alert-error': item.kind === 'error',
        'alert-warning': item.kind === 'warning',
        'alert-info': item.kind === 'info',
      }"
    >
      <component :is="icons[item.kind]" :size="20" class="shrink-0" />
      <span class="flex-1 text-sm font-medium">{{ item.message }}</span>
      <button class="btn btn-ghost btn-xs btn-circle" aria-label="Dismiss" @click="toast.dismiss(item.id)">
        <X :size="15" />
      </button>
    </div>
  </div>
</template>
