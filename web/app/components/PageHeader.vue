<script setup lang="ts">
withDefaults(defineProps<{ title: string; subtitle?: string; eyebrow?: string }>(), { subtitle: '', eyebrow: '' })
</script>

<template>
  <header class="mb-6 flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
    <div>
      <div v-if="eyebrow" class="mb-1 flex items-center gap-2 text-xs font-bold uppercase tracking-[0.18em] text-primary">
        <span class="h-px w-5 bg-primary" />{{ eyebrow }}
      </div>
      <h1 class="text-2xl font-extrabold tracking-tight sm:text-3xl">{{ title }}</h1>
      <p v-if="subtitle" class="mt-1 max-w-2xl text-sm text-base-content/60">{{ subtitle }}</p>
    </div>
    <div class="flex w-full flex-wrap items-center gap-2 sm:w-auto">
      <slot name="actions" />
    </div>
    <div v-if="$slots.breadcrumbs" class="w-full">
      <slot name="breadcrumbs" />
    </div>
  </header>
</template>
