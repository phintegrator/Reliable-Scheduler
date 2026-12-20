<script setup lang="ts">
import { ChevronDown, Plus, X } from '@lucide/vue'
import { buildCronField, cronFields, cronValueLabel, describeCronField, newCronRule, parseCronField, type CronFieldIndex, type RuleKind } from '~/utils/cron-builder'

const props = defineProps<{ index: CronFieldIndex }>()
const fieldValue = defineModel<string>({ required: true })
const field = cronFields[props.index]
const values = Array.from({ length: field.max - field.min + 1 }, (_, index) => index + field.min)
const rules = ref(parseCronField(fieldValue.value, props.index))
const options: { value: RuleKind; label: string }[] = [
  { value: 'any', label: 'Any value' },
  { value: 'values', label: 'Selected values' },
  { value: 'range', label: 'Range' },
  { value: 'step', label: 'Every N values' },
  { value: 'rangeStep', label: 'Every N within a range' },
]
if (props.index === 2) options.push({ value: 'lastDay', label: 'Last day of month' }, { value: 'lastWeekday', label: 'Last weekday of month' }, { value: 'nearestWeekday', label: 'Weekday nearest a date' })
options.push({ value: 'custom', label: 'Custom field expression' })

function update() { fieldValue.value = buildCronField(rules.value, props.index) }
function changeKind(index: number, kind: RuleKind) {
  const previous = rules.value[index]
  rules.value[index] = { ...newCronRule(props.index, kind), occurrence: kind === 'any' || kind === 'custom' ? '' : previous.occurrence }
  update()
}
function toggleValue(ruleIndex: number, value: number) {
  const selected = rules.value[ruleIndex].values
  if (selected.includes(value)) {
    if (selected.length === 1) return
    rules.value[ruleIndex].values = selected.filter(item => item !== value)
  } else rules.value[ruleIndex].values = [...selected, value].sort((a, b) => a - b)
  update()
}
function addRule() { rules.value.push(newCronRule(props.index, 'values')); update() }
function removeRule(index: number) { rules.value.splice(index, 1); update() }
</script>

<template>
  <details class="group rounded-lg border border-base-300 bg-base-100">
    <summary class="flex cursor-pointer list-none flex-wrap items-center gap-x-3 gap-y-1 px-3 py-3 [&::-webkit-details-marker]:hidden">
      <span class="w-36 shrink-0 text-sm font-semibold">{{ field.label }}</span>
      <span class="min-w-0 flex-1 text-xs text-base-content/70">{{ fieldValue ? describeCronField(fieldValue, index) : 'Incomplete rule' }}</span>
      <code class="max-w-40 break-all rounded bg-base-200 px-2 py-1 text-xs">{{ fieldValue || '—' }}</code>
      <ChevronDown :size="16" class="shrink-0 transition-transform group-open:rotate-180" />
    </summary>
    <div class="space-y-3 border-t border-base-200 p-3">
      <div v-for="(rule, ruleIndex) in rules" :key="ruleIndex" class="space-y-3 rounded-lg bg-base-200/40 p-3">
        <div class="flex items-end gap-2">
          <label class="fieldset min-w-0 flex-1"><span class="fieldset-label font-semibold">{{ rules.length > 1 ? `Rule ${ruleIndex + 1}` : 'Choose values' }}</span><select :value="rule.kind" class="select select-sm w-full" :aria-label="`${field.label} rule type`" @change="changeKind(ruleIndex, ($event.target as HTMLSelectElement).value as RuleKind)"><option v-for="option in options" :key="option.value" :value="option.value">{{ option.label }}</option></select></label>
          <button v-if="rules.length > 1" type="button" class="btn btn-ghost btn-sm btn-square text-error" :aria-label="`Remove ${field.label} rule ${ruleIndex + 1}`" @click="removeRule(ruleIndex)"><X :size="16" /></button>
        </div>
        <div v-if="rule.kind === 'values'" class="flex flex-wrap gap-1" role="group" :aria-label="`Select ${field.label.toLowerCase()}`">
          <button v-for="value in values" :key="value" type="button" class="btn btn-xs min-w-9" :class="rule.values.includes(value) ? 'btn-primary' : 'btn-outline'" :aria-pressed="rule.values.includes(value)" :aria-label="`${field.singular} ${cronValueLabel(index, value)}`" :disabled="rule.values.length === 1 && rule.values.includes(value)" @click="toggleValue(ruleIndex, value)">{{ cronValueLabel(index, value) }}</button>
        </div>
        <div v-if="rule.kind === 'range' || rule.kind === 'rangeStep'" class="grid grid-cols-2 gap-3">
          <label class="fieldset"><span class="fieldset-label">From</span><select v-model.number="rule.start" class="select select-sm w-full" @change="update()"><option v-for="value in values" :key="value" :value="value">{{ cronValueLabel(index, value) }}</option></select></label>
          <label class="fieldset"><span class="fieldset-label">Through</span><select v-model.number="rule.end" class="select select-sm w-full" @change="update()"><option v-for="value in values" :key="value" :value="value">{{ cronValueLabel(index, value) }}</option></select></label>
          <p v-if="rule.start > rule.end" class="col-span-2 text-xs text-error" role="alert">The end of a range must be at or after its start.</p>
        </div>
        <label v-if="rule.kind === 'step' || rule.kind === 'rangeStep'" class="fieldset"><span class="fieldset-label">Every N {{ field.singular }} values</span><input v-model.number="rule.step" type="number" min="1" :max="field.maxStep" step="1" required class="input input-sm w-full" :aria-invalid="!Number.isInteger(rule.step) || rule.step < 1 || rule.step > field.maxStep" @input="update()" /><span v-if="!Number.isInteger(rule.step) || rule.step < 1 || rule.step > field.maxStep" class="fieldset-label text-error">Enter a whole number from 1 to {{ field.maxStep }}.</span></label>
        <label v-if="rule.kind === 'nearestWeekday'" class="fieldset"><span class="fieldset-label">Nearest weekday to day</span><select v-model.number="rule.start" class="select select-sm w-full" @change="update()"><option v-for="value in values" :key="value" :value="value">{{ value }}</option></select><span class="fieldset-label">The run stays within the same month.</span></label>
        <label v-if="index === 4 && rule.kind !== 'custom' && rule.kind !== 'any'" class="fieldset"><span class="fieldset-label">Which occurrence in the month?</span><select v-model="rule.occurrence" class="select select-sm w-full" @change="update()"><option value="">Every matching weekday</option><option v-for="n in 5" :key="n" :value="String(n)">Occurrence {{ n }}</option><option value="L">Last occurrence</option></select></label>
        <label v-if="rule.kind === 'custom'" class="fieldset"><span class="fieldset-label">Field expression</span><input v-model="rule.raw" class="input input-sm w-full font-mono" spellcheck="false" required :aria-invalid="!/^\S+$/.test(rule.raw.trim())" @input="update()" /><span v-if="!/^[^\s]+$/.test(rule.raw.trim())" class="fieldset-label text-error">Enter one field expression without spaces.</span></label>
      </div>
      <button type="button" class="btn btn-outline btn-xs" :disabled="rules.some(rule => rule.kind === 'any' && !rule.occurrence)" @click="addRule"><Plus :size="14" /> Add another rule</button>
      <p v-if="rules.length > 1" class="text-xs text-base-content/60">Values from these rules are combined within this field.</p>
    </div>
  </details>
</template>
