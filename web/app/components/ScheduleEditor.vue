<script setup lang="ts">
import { CalendarClock, Check, Code2, Clock3, CircleAlert } from '@lucide/vue'
import { defaultGuidedSchedule, fromCron, toCron, minuteIntervals, hourIntervals, weekdays, detectLocalTimezone, formatScheduleOccurrence, schedulePreview, type ScheduleFrequency } from '~/utils/schedule'
import { cronFields, splitCron, type CronFieldIndex } from '~/utils/cron-builder'

const schedule = defineModel<string>({ required: true })
const timezone = defineModel<string>('timezone', { required: true })
const initial = fromCron(schedule.value)
const guided = reactive(initial || defaultGuidedSchedule())
const mode = ref<'guided' | 'builder' | 'cron'>(initial ? 'guided' : splitCron(schedule.value) ? 'builder' : 'cron')
const showReplace = ref<'guided' | 'builder' | null>(null)
const builderFields = ref(splitCron(schedule.value) || ['0', '*', '*', '*', '*'])
const andDays = ref(builderFields.value[4].startsWith('+'))
if (andDays.value) builderFields.value[4] = builderFields.value[4].slice(1)
const timezoneId = useId()
const localTimezone = ref('')
const now = ref(new Date())
const zones = ['UTC', 'Asia/Manila', 'Asia/Singapore', 'Asia/Tokyo', 'Asia/Kolkata', 'America/New_York', 'America/Chicago', 'America/Los_Angeles', 'Europe/London', 'Europe/Berlin', 'Australia/Sydney']
const availableZones = ref(zones)
let timer: ReturnType<typeof setInterval>
onMounted(() => {
  localTimezone.value = detectLocalTimezone()
  availableZones.value = [...new Set([localTimezone.value, ...zones, ...(Intl.supportedValuesOf?.('timeZone') || [])])]
  if (!timezone.value) timezone.value = localTimezone.value
  timer = setInterval(() => { now.value = new Date() }, 30000)
})
onUnmounted(() => clearInterval(timer))

function update() { schedule.value = toCron(guided) }
function setFrequency(frequency: ScheduleFrequency) {
  guided.frequency = frequency
  guided.interval = 1
  update()
}
function setMode(next: 'guided' | 'builder' | 'cron') {
  if (next === mode.value) return
  if (next === 'cron') { mode.value = next; showReplace.value = null; return }
  if (next === 'builder') {
    const fields = splitCron(schedule.value)
    if (!fields) { showReplace.value = 'builder'; return }
    builderFields.value = fields
    andDays.value = fields[4].startsWith('+')
    if (andDays.value) fields[4] = fields[4].slice(1)
    mode.value = 'builder'
    showReplace.value = null
    return
  }
  const parsed = fromCron(schedule.value)
  if (!parsed) { showReplace.value = 'guided'; return }
  Object.assign(guided, parsed)
  mode.value = next
  showReplace.value = null
}
function replaceSchedule() {
  const target = showReplace.value
  Object.assign(guided, defaultGuidedSchedule())
  update()
  mode.value = 'guided'
  showReplace.value = null
  if (target === 'builder') {
    builderFields.value = ['0', '*', '*', '*', '*']
    andDays.value = false
    mode.value = 'builder'
  }
}
function updateBuilder(index: CronFieldIndex, value: string) {
  builderFields.value[index] = value
  writeBuilder()
}
function writeBuilder() {
  const fields = [...builderFields.value]
  if (andDays.value) fields[4] = '+' + fields[4]
  schedule.value = fields.join(' ')
}
function toggleDay(day: number) {
  if (guided.days.includes(day)) {
    if (guided.days.length === 1) return
    guided.days = guided.days.filter(value => value !== day)
  } else guided.days = [...guided.days, day].sort((a, b) => a - b)
  update()
}
const preview = computed(() => schedulePreview(schedule.value, timezone.value, now.value))
const previewZones = computed(() => {
  const columns = [{ zone: 'UTC', label: 'UTC' }]
  if (localTimezone.value && localTimezone.value !== 'UTC') columns.push({ zone: localTimezone.value, label: `Local (${localTimezone.value})` })
  if (!columns.some(column => column.zone === timezone.value)) columns.unshift({ zone: timezone.value, label: timezone.value })
  return columns
})
</script>

<template>
  <fieldset class="rounded-xl border border-base-300 bg-base-100 p-4">
    <legend class="px-1 text-sm font-semibold">Schedule</legend>
    <div class="flex flex-wrap items-center justify-between gap-3">
      <div class="flex items-center gap-2 text-sm font-medium"><CalendarClock :size="18" class="text-primary" /> When should this job run?</div>
      <div class="join" role="group" aria-label="Schedule editor mode">
        <button type="button" class="btn btn-sm join-item" :class="mode === 'guided' ? 'btn-primary' : 'btn-outline'" :aria-pressed="mode === 'guided'" @click="setMode('guided')">Simple</button>
        <button type="button" class="btn btn-sm join-item" :class="mode === 'builder' ? 'btn-primary' : 'btn-outline'" :aria-pressed="mode === 'builder'" @click="setMode('builder')">Builder</button>
        <button type="button" class="btn btn-sm join-item" :class="mode === 'cron' ? 'btn-primary' : 'btn-outline'" :aria-pressed="mode === 'cron'" @click="setMode('cron')"><Code2 :size="15" /> Cron</button>
      </div>
    </div>

    <div v-if="mode === 'guided'" class="mt-4 space-y-4">
      <label class="fieldset"><span class="fieldset-label font-semibold">Repeat</span><select :value="guided.frequency" class="select w-full" @change="setFrequency(($event.target as HTMLSelectElement).value as ScheduleFrequency)"><option value="minutes">Every few minutes</option><option value="hours">Every few hours</option><option value="daily">Every day</option><option value="weekly">On selected weekdays</option><option value="monthly">Every month</option></select></label>
      <label v-if="guided.frequency === 'minutes' || guided.frequency === 'hours'" class="fieldset"><span class="fieldset-label font-semibold">Interval</span><select v-model.number="guided.interval" class="select w-full" @change="update()"><option v-for="interval in guided.frequency === 'minutes' ? minuteIntervals : hourIntervals" :key="interval" :value="interval">Every {{ interval }} {{ guided.frequency === 'minutes' ? (interval === 1 ? 'minute' : 'minutes') : (interval === 1 ? 'hour' : 'hours') }}</option></select><span class="fieldset-label">Runs at fixed clock intervals{{ guided.frequency === 'hours' ? ', on the hour' : '' }}.</span></label>
      <template v-else>
        <div v-if="guided.frequency === 'weekly'" class="space-y-2"><div class="text-sm font-semibold">Days of the week</div><div class="flex flex-wrap gap-1.5"><button v-for="(day, index) in weekdays" :key="day" type="button" class="btn btn-sm min-w-12" :class="guided.days.includes(index) ? 'btn-primary' : 'btn-outline'" :aria-label="day" :aria-pressed="guided.days.includes(index)" :disabled="guided.days.length === 1 && guided.days.includes(index)" @click="toggleDay(index)">{{ day.slice(0, 3) }}</button></div></div>
        <label v-if="guided.frequency === 'monthly'" class="fieldset"><span class="fieldset-label font-semibold">Day of the month</span><select v-model.number="guided.monthDay" class="select w-full" @change="update()"><option v-for="day in 31" :key="day" :value="day">{{ day }}</option></select><span v-if="guided.monthDay > 28" class="fieldset-label text-warning">Months without this day will be skipped.</span></label>
        <label class="fieldset"><span class="fieldset-label font-semibold">Run at</span><input v-model="guided.time" type="time" required class="input w-full" @input="update()" /></label>
      </template>
      <p class="text-xs text-base-content/60">Cron equivalent <code class="ml-1 font-mono text-base-content">{{ schedule || '—' }}</code></p>
    </div>
    <div v-else-if="mode === 'builder'" class="mt-4 space-y-2">
      <p class="text-sm text-base-content/60">Expand a field to select values, ranges, intervals or calendar rules. All time fields must match.</p>
      <CronFieldEditor v-for="(_, index) in cronFields" :key="index" :index="index as CronFieldIndex" :model-value="builderFields[index]" @update:model-value="value => updateBuilder(index as CronFieldIndex, value)" />
      <label class="fieldset rounded-lg border border-base-200 p-3"><span class="fieldset-label font-semibold">When both day fields have restrictions</span><select v-model="andDays" class="select select-sm w-full" @change="writeBuilder()"><option :value="false">Either day-of-month or weekday matches (OR)</option><option :value="true">Both day-of-month and weekday match (AND)</option></select><span class="fieldset-label">Example: the 1st of the month OR Monday, or only when the 1st falls on Monday.</span></label>
      <p class="text-xs text-base-content/60">Cron equivalent <code class="ml-1 break-all font-mono text-base-content">{{ schedule }}</code></p>
    </div>
    <div v-else class="mt-4 space-y-3">
      <label class="fieldset"><span class="fieldset-label font-semibold">Cron expression</span><input v-model="schedule" required class="input w-full font-mono" placeholder="0 9 * * 1-5" spellcheck="false" @input="showReplace = null" /></label>
      <div class="grid grid-cols-5 gap-1 text-center text-[11px] text-base-content/60"><span>Minute<br />0–59</span><span>Hour<br />0–23</span><span>Day<br />1–31</span><span>Month<br />1–12</span><span>Weekday<br />0–6</span></div>
      <p class="text-xs text-base-content/60">Sunday is 0. Example <code>0 9 * * 1-5</code> runs weekdays at 09:00.</p>
    </div>
    <div v-if="showReplace" class="alert alert-warning mt-3 text-sm"><CircleAlert :size="18" /><div><p>{{ showReplace === 'guided' ? 'This expression uses custom cron features. Switching to Simple requires replacing it.' : 'The expression has incomplete fields. Correct it in Cron mode or replace it with an hourly schedule.' }}</p><button v-if="showReplace === 'guided' && mode !== 'builder' && splitCron(schedule)" type="button" class="btn btn-primary btn-sm mt-2" @click="setMode('builder')">Open Builder</button><button type="button" class="btn btn-sm mt-2" @click="replaceSchedule()">Replace with hourly schedule</button><button type="button" class="btn btn-ghost btn-sm mt-2" @click="showReplace = null">Keep current schedule</button></div></div>

    <div class="mt-4 border-t border-base-200 pt-4">
      <div class="mb-2 flex flex-wrap items-center justify-between gap-2"><span class="text-sm font-semibold">Schedule timezone</span><span v-if="localTimezone" class="text-xs text-base-content/60">Detected automatically: {{ localTimezone }}</span></div>
      <div class="mb-3 flex flex-wrap gap-2" role="group" aria-label="Timezone shortcuts">
        <button type="button" class="btn btn-sm" :class="timezone === 'UTC' ? 'btn-primary' : 'btn-outline'" :aria-pressed="timezone === 'UTC'" @click="timezone = 'UTC'">UTC</button>
        <button type="button" class="btn btn-sm" :class="localTimezone !== 'UTC' && timezone === localTimezone ? 'btn-primary' : 'btn-outline'" :disabled="!localTimezone" :aria-pressed="!!localTimezone && timezone === localTimezone" @click="timezone = localTimezone">Local{{ localTimezone ? ` (${localTimezone})` : '' }}</button>
      </div>
      <label class="fieldset"><span class="fieldset-label">Timezone (choose or search)</span><input v-model="timezone" :list="timezoneId" required class="input w-full" placeholder="Asia/Manila" autocomplete="off" /><datalist :id="timezoneId"><option v-for="zone in availableZones" :key="zone" :value="zone" /></datalist></label>
      <p class="mt-1 text-xs text-base-content/60">The job uses the selected timezone. Changing it keeps the schedule's clock values and updates the actual run times.</p>
    </div>
    <div class="mt-4 rounded-lg border border-base-200 bg-base-200/40 p-3" aria-live="polite">
      <div v-if="preview.error" class="flex items-start gap-2 text-sm text-error" role="alert"><CircleAlert :size="18" class="shrink-0" /><div><div class="font-bold">Invalid schedule</div><p class="mt-1">{{ preview.error }}</p></div></div>
      <template v-else>
        <div class="flex items-center gap-2 text-sm font-bold text-success"><Check :size="16" /> Valid schedule</div>
        <p class="mt-1 text-sm font-medium">{{ cronDescription(schedule) }}</p>
        <div class="mt-2 flex items-center gap-2 text-xs font-semibold"><Clock3 :size="14" /> Next 3 scheduled times</div>
        <div class="mt-2 overflow-x-auto"><table class="table table-xs"><thead><tr><th v-for="column in previewZones" :key="column.zone" class="whitespace-normal align-top">{{ column.label }} <span v-if="column.zone === timezone" class="block text-primary">Schedule timezone</span></th></tr></thead><tbody><tr v-for="date in preview.occurrences" :key="date.toISOString()"><td v-for="column in previewZones" :key="column.zone" class="whitespace-normal align-top tabular-nums">{{ formatScheduleOccurrence(date, column.zone) }}</td></tr></tbody></table></div>
      </template>
    </div>
  </fieldset>
</template>
