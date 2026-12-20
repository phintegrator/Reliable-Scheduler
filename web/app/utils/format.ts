import { fromCron, weekdays } from './schedule'
import { describeCronField, splitCron } from './cron-builder'

export function formatNumber(value: number | null | undefined): string {
  if (value == null) return '—'
  if (value >= 1_000_000) return (value / 1_000_000).toFixed(1).replace(/\.0$/, '') + 'M'
  if (value >= 1_000) return (value / 1_000).toFixed(1).replace(/\.0$/, '') + 'k'
  return String(value)
}

export function formatDuration(ms: number | null | undefined): string {
  if (ms == null) return '—'
  if (ms < 1000) return `${ms}ms`
  const s = ms / 1000
  if (s < 60) return `${s.toFixed(1)}s`
  const m = Math.floor(s / 60)
  const rem = Math.round(s % 60)
  if (m < 60) return `${m}m ${rem}s`
  const h = Math.floor(m / 60)
  return `${h}h ${m % 60}m`
}

export function formatDate(value: string | Date | null | undefined, withTime = true): string {
  if (!value) return '—'
  return new Date(value).toLocaleDateString('en-US', {
    month: 'short', day: 'numeric', year: 'numeric',
    ...(withTime ? { hour: 'numeric', minute: '2-digit' } : {}),
  })
}

export function timeAgo(value: string | Date | null | undefined): string {
  if (!value) return 'never'
  const diff = Date.now() - new Date(value).getTime()
  const abs = Math.abs(diff)
  const future = diff < 0
  const units: [number, string][] = [
    [31536000000, 'year'], [2592000000, 'month'], [604800000, 'week'],
    [86400000, 'day'], [3600000, 'h'], [60000, 'm'], [1000, 's'],
  ]
  for (const [ms, label] of units) {
    if (abs >= ms) {
      const n = Math.floor(abs / ms)
      return future ? `in ${n}${label === 'm' || label === 'h' || label === 's' ? '' : ' ' + (n === 1 ? '' : 's')}${label}` : `${n}${label === 'm' || label === 'h' || label === 's' ? '' : ' ' + (n === 1 ? '' : 's')}${label} ago`
    }
  }
  return 'just now'
}

export function initials(name: string): string {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map(p => p[0]!.toUpperCase()).join('')
}

export function titleCase(value: string): string {
  return value.toLowerCase().replace(/_/g, ' ').replace(/\b\w/g, c => c.toUpperCase())
}

export function percent(n: number, total: number): number {
  return total === 0 ? 0 : Math.round((n / total) * 100)
}

export function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value))
}

export function cronDescription(cron: string): string {
  const schedule = fromCron(cron)
  if (!schedule) {
    const fields = splitCron(cron)
    if (!fields) return 'Custom cron schedule'
    const and = fields[4].startsWith('+')
    const dayOfWeek = and ? fields[4].slice(1) : fields[4]
    const restricted = (value: string) => value !== '*' && value !== '?'
    const time = `${restricted(fields[0]) ? `Minutes ${describeCronField(fields[0], 0)}` : 'Every minute'} · ${restricted(fields[1]) ? `Hours ${describeCronField(fields[1], 1)}` : 'Every hour'}`
    const month = restricted(fields[3]) ? ` · Months ${describeCronField(fields[3], 3)}` : ''
    const days = [restricted(fields[2]) ? `Month days ${describeCronField(fields[2], 2)}` : '', restricted(dayOfWeek) ? `Weekdays ${describeCronField(dayOfWeek, 4)}` : ''].filter(Boolean)
    return time + month + (days.length ? ` · ${days.join(and ? ' AND ' : ' OR ')}` : '')
  }
  const { frequency, interval, time, days, monthDay } = schedule
  if (frequency === 'minutes') return interval === 1 ? 'Every minute' : `Every ${interval} minutes`
  if (frequency === 'hours') return interval === 1 ? 'Every hour' : `Every ${interval} hours`
  if (frequency === 'daily') return `Daily at ${time}`
  if (frequency === 'monthly') return `Monthly on day ${monthDay} at ${time}`
  if (days.length === 5 && days.every((day, index) => day === index + 1)) return `Weekdays at ${time}`
  return `${days.map(day => weekdays[day].slice(0, 3)).join(', ')} at ${time}`
}
