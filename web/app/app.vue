<script setup lang="ts">
const theme = useTheme()
useHead(() => ({ htmlAttrs: { 'data-theme': theme.current.value } }))
onMounted(() => theme.init())
</script>

<template>
  <NuxtLayout>
    <NuxtPage />
  </NuxtLayout>
  <UiToastHost />
  <CommandPalette />
</template>
