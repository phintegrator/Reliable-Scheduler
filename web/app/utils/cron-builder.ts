export const cronFields = [
  { label: 'Minutes', singular: 'minute', min: 0, max: 59, maxStep: 60 },
  { label: 'Hours', singular: 'hour', min: 0, max: 23, maxStep: 24 },
  { label: 'Days of the month', singular: 'day', min: 1, max: 31, maxStep: 31 },
  { label: 'Months', singular: 'month', min: 1, max: 12, maxStep: 12 },
  { label: 'Days of the week', singular: 'weekday', min: 0, max: 7, maxStep: 7 },
] as const

export type CronFieldIndex = 0 | 1 | 2 | 3 | 4
export type RuleKind = 'any' | 'values' | 'range' | 'step' | 'rangeStep' | 'lastDay' | 'lastWeekday' | 'nearestWeekday' | 'custom'
export type CronRule = { kind: RuleKind; values: number[]; start: number; end: number; step: number; occurrence: string; raw: string }
const monthNames = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
const weekdayNames = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun (7)']

export function cronValueLabel(index: CronFieldIndex, value: number): string {
  if (index === 3) return monthNames[value - 1] || String(value)
  if (index === 4) return weekdayNames[value] || String(value)
  return String(value).padStart(index < 2 ? 2 : 1, '0')
}

export function newCronRule(index: CronFieldIndex, kind: RuleKind = 'any'): CronRule {
  const field = cronFields[index]
  return { kind, values: [field.min], start: field.min, end: field.max, step: 1, occurrence: '', raw: '' }
}

export function splitCron(expression: string): string[] | null {
  const fields = expression.trim().split(/\s+/)
  return fields.length === 5 && fields.every(Boolean) ? fields : null
}

export function parseCronField(expression: string, index: CronFieldIndex): CronRule[] {
  const field = cronFields[index]
  const number = (raw: string): number | null => {
    const names = index === 3 ? monthNames : index === 4 ? weekdayNames.slice(0, 7) : []
    const named = names.findIndex(name => name.toUpperCase() === raw.toUpperCase())
    const value = named >= 0 ? named + field.min : /^\d+$/.test(raw) ? Number(raw) : NaN
    return Number.isInteger(value) && value >= field.min && value <= field.max ? value : null
  }
  const rules: CronRule[] = []
  for (const raw of expression.split(',')) {
    let token = raw.toUpperCase()
    const rule = newCronRule(index)
    if (index === 2 && token === 'L') rule.kind = 'lastDay'
    else if (index === 2 && token === 'LW') rule.kind = 'lastWeekday'
    else if (index === 2 && /^\d+W$/.test(token) && number(token.slice(0, -1)) !== null) {
      rule.kind = 'nearestWeekday'
      rule.start = number(token.slice(0, -1))!
    } else {
      if (index === 4) {
        const occurrence = token.match(/#([1-5]|L)$/)
        if (occurrence) { rule.occurrence = occurrence[1]; token = token.slice(0, -occurrence[0].length) }
        else if (token.endsWith('L') && token.length > 1) { rule.occurrence = 'L'; token = token.slice(0, -1) }
      }
      const step = token.match(/^(.+)\/(\d+)$/)
      const base = step ? step[1] : token
      const range = base.split('-')
      const start = number(range[0])
      const end = range.length === 2 ? number(range[1]) : null
      if ((base === '*' || base === '?') && !step) rule.kind = 'any'
      else if ((base === '*' || base === '?') && step && Number(step[2]) > 0) { rule.kind = 'step'; rule.step = Number(step[2]) }
      else if (range.length === 2 && start !== null && end !== null && start <= end && (!step || Number(step[2]) > 0)) {
        rule.kind = step ? 'rangeStep' : 'range'; rule.start = start; rule.end = end; rule.step = step ? Number(step[2]) : 1
      } else if (range.length === 1 && start !== null && !step) { rule.kind = 'values'; rule.values = [start] }
      else { rule.kind = 'custom'; rule.raw = raw; rule.occurrence = '' }
    }
    const previous = rules.at(-1)
    if (rule.kind === 'values' && previous?.kind === 'values' && previous.occurrence === rule.occurrence) previous.values.push(...rule.values)
    else rules.push(rule)
  }
  return rules
}

export function buildCronField(rules: CronRule[], index: CronFieldIndex): string {
  const field = cronFields[index]
  const valid = (value: number) => Number.isInteger(value) && value >= field.min && value <= field.max
  const validStep = (value: number) => Number.isInteger(value) && value >= 1 && value <= field.maxStep
  const parts = rules.map(rule => {
    if (rule.occurrence && (index !== 4 || !/^[1-5L]$/.test(rule.occurrence) || rule.kind === 'any')) return ''
    const suffix = index === 4 && rule.occurrence ? `#${rule.occurrence}` : ''
    switch (rule.kind) {
      case 'any': return `*${suffix}`
      case 'values': return rule.values.length && rule.values.every(valid) ? [...new Set(rule.values)].sort((a, b) => a - b).map(value => `${value}${suffix}`).join(',') : ''
      case 'range': return valid(rule.start) && valid(rule.end) && rule.start <= rule.end ? `${rule.start}-${rule.end}${suffix}` : ''
      case 'step': return validStep(rule.step) ? `*/${rule.step}${suffix}` : ''
      case 'rangeStep': return valid(rule.start) && valid(rule.end) && rule.start <= rule.end && validStep(rule.step) ? `${rule.start}-${rule.end}/${rule.step}${suffix}` : ''
      case 'lastDay': return index === 2 ? 'L' : ''
      case 'lastWeekday': return index === 2 ? 'LW' : ''
      case 'nearestWeekday': return index === 2 && valid(rule.start) ? `${rule.start}W` : ''
      case 'custom': return /^\S+$/.test(rule.raw.trim()) ? rule.raw.trim() : ''
    }
  })
  return parts.length && parts.every(Boolean) ? parts.join(',') : ''
}

export function describeCronField(expression: string, index: CronFieldIndex): string {
  const rules = parseCronField(expression, index)
  const label = (value: number) => cronValueLabel(index, value)
  const unit = cronFields[index].singular
  return rules.map(rule => {
    let description = ''
    switch (rule.kind) {
      case 'any': description = `Every ${unit}`; break
      case 'values': description = rule.values.map(label).join(', '); break
      case 'range': description = `${label(rule.start)} through ${label(rule.end)}`; break
      case 'step': description = `Every ${rule.step} ${unit}${rule.step === 1 ? '' : 's'}`; break
      case 'rangeStep': description = `Every ${rule.step} from ${label(rule.start)} to ${label(rule.end)}`; break
      case 'lastDay': return 'Last day of the month'
      case 'lastWeekday': return 'Last weekday of the month'
      case 'nearestWeekday': return `Weekday nearest day ${rule.start}`
      case 'custom': return rule.raw
    }
    if (rule.occurrence === 'L') return `${description} · last occurrence in month`
    if (rule.occurrence) return `${description} · occurrence ${rule.occurrence} in month`
    return description
  }).join(' + ')
}
