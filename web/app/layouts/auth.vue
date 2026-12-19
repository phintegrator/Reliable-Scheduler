<script setup lang="ts">
import { ArrowLeft, Sparkles } from '@lucide/vue'
defineProps<{ title: string; subtitle?: string }>()
</script>

<template>
  <div class="grid min-h-screen lg:grid-cols-2">
    <div class="relative hidden flex-col justify-between overflow-hidden bg-primary p-12 text-primary-content lg:flex">
      <div class="grid-pattern absolute inset-0 opacity-30" />
      <div class="absolute -right-24 -top-24 size-96 rounded-full bg-secondary/30 blur-3xl" />
      <div class="absolute -bottom-32 -left-20 size-96 rounded-full bg-accent/20 blur-3xl" />
      <NuxtLink to="/" class="relative z-10 flex items-center gap-2"><AppLogo :size="38" /></NuxtLink>
      <div class="relative z-10 max-w-lg">
        <div class="badge badge-gap badge-lg border-none bg-base-100/15 text-xs font-semibold uppercase tracking-widest"><Sparkles :size="14" /> Never miss a run again</div>
        <h2 class="mt-5 text-4xl font-extrabold leading-tight tracking-tight">Your schedules,<br />under control.</h2>
        <p class="mt-4 text-base opacity-80">Observability, alerting and billing for teams that run things on a schedule. Catch failures before your users do.</p>
        <div class="mt-8 grid grid-cols-3 gap-4">
          <div><div class="text-2xl font-extrabold">99.98%</div><div class="text-xs opacity-70">run visibility</div></div>
          <div><div class="text-2xl font-extrabold">35</div><div class="text-xs opacity-70">themes</div></div>
          <div><div class="text-2xl font-extrabold">&lt;2s</div><div class="text-xs opacity-70">alert delivery</div></div>
        </div>
      </div>
      <div class="relative z-10 text-xs opacity-60">© {{ new Date().getFullYear() }} Cadence Labs</div>
    </div>

    <div class="flex flex-col bg-base-100">
      <div class="flex items-center justify-between p-4 sm:p-6">
        <NuxtLink to="/" class="btn btn-ghost btn-sm gap-1 lg:invisible"><ArrowLeft :size="16" /> Back</NuxtLink>
        <ThemePicker />
      </div>
      <div class="mx-auto flex w-full max-w-md flex-1 flex-col justify-center px-4 pb-12 sm:px-6 sm:pb-16">
        <div class="mb-8 lg:hidden"><AppLogo :size="38" /></div>
        <h1 class="text-2xl font-extrabold tracking-tight sm:text-3xl">{{ title }}</h1>
        <p v-if="$props.subtitle" class="mt-2 text-sm text-base-content/60">{{ subtitle }}</p>
        <div class="mt-8"><slot /></div>
      </div>
    </div>
  </div>
</template>
