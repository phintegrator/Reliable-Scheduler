<script setup lang="ts">
const props = withDefaults(defineProps<{
  name?: string
  color?: string
  size?: number
  squircle?: boolean
}>(), {
  name: '?',
  color: '#570df8',
  size: 36,
  squircle: false,
})

function luminance(value: string): number {
  const raw = value.replace('#', '')
  const hex = raw.length === 3 ? raw.split('').map(c => c + c).join('') : raw
  if (!/^[0-9a-f]{6}$/i.test(hex)) return 0
  const channels = [0, 2, 4].map(i => {
    const v = parseInt(hex.slice(i, i + 2), 16) / 255
    return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4)
  })
  return 0.2126 * channels[0]! + 0.7152 * channels[1]! + 0.0722 * channels[2]!
}

const textColor = computed(() => luminance(props.color || '') > 0.55 ? '#111827' : '#ffffff')
const shape = computed(() => props.squircle ? 'mask mask-squircle' : props.size >= 64 ? 'rounded-2xl' : 'rounded-full')
const fontSize = computed(() => Math.round(props.size * 0.34))
const label = computed(() => initials(props.name || '?') || '?')
</script>

<template>
  <div class="avatar">
    <div
      class="grid shrink-0 place-items-center font-bold leading-none tracking-tight"
      :class="shape"
      :style="{
        width: `${size}px`,
        height: `${size}px`,
        backgroundColor: color,
        color: textColor,
        fontSize: `${fontSize}px`,
      }"
    >
      {{ label }}
    </div>
  </div>
</template>
