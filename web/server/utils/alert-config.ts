function isPrivateIPv4(host: string): boolean {
  const parts = host.split('.')
  if (parts.length !== 4) return false
  const octets = parts.map(part => /^\d{1,3}$/.test(part) ? Number(part) : NaN)
  if (octets.some(n => !Number.isInteger(n) || n < 0 || n > 255)) return false
  const [a, b] = octets as [number, number, number, number]
  return a === 0 || a === 10 || a === 127 || a >= 224 ||
    (a === 169 && b === 254) ||
    (a === 172 && b >= 16 && b <= 31) ||
    (a === 192 && b === 168) ||
    (a === 100 && b >= 64 && b <= 127) ||
    (a === 198 && (b === 18 || b === 19))
}

function isPrivateHostname(hostname: string): boolean {
  const host = hostname.toLowerCase().replace(/^\[|\]$/g, '')
  if (!host) return true
  if (host === 'localhost' || host.endsWith('.localhost') || host === 'metadata.google.internal') return true
  if (host.includes(':')) {
    const mapped = host.match(/::ffff:(\d+\.\d+\.\d+\.\d+)$/)
    if (mapped) return isPrivateIPv4(mapped[1]!)
    if (host === '::' || host === '::1') return true
    if (/^(fc|fd|fe8|fe9|fea|feb|ff)/.test(host)) return true
    return !/^[23]/.test(host)
  }
  if (isPrivateIPv4(host)) return true
  return false
}

export function validateAlertConfig(rule: Record<string, any>) {
  if (!['RUN_FAILED', 'JOB_TIMEOUT'].includes(rule.type)) {
    throw createError({ statusCode: 400, statusMessage: 'Choose a supported run event' })
  }
  if (rule.channel === 'EMAIL') {
    throw createError({ statusCode: 503, statusMessage: 'Email delivery provider is not configured' })
  }
  if (!['WEBHOOK', 'SLACK'].includes(rule.channel)) {
    throw createError({ statusCode: 400, statusMessage: 'Choose a supported delivery channel' })
  }
  try {
    const url = new URL(rule.target)
    const allowLocal = process.env.ALLOW_PRIVATE_WEBHOOKS === '1'
    if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) throw new Error()
    if (rule.channel === 'SLACK' && (url.protocol !== 'https:' || url.hostname !== 'hooks.slack.com')) throw new Error()
    if (rule.channel === 'WEBHOOK') {
      if (!allowLocal && url.protocol !== 'https:') throw new Error()
      if (!allowLocal && isPrivateHostname(url.hostname)) throw new Error()
    }
  } catch {
    throw createError({
      statusCode: 400,
      statusMessage: 'Use an HTTPS webhook URL on a public host (or set ALLOW_PRIVATE_WEBHOOKS=1 for local testing)',
    })
  }
  if (!Number.isInteger(rule.threshold) || rule.threshold < 1 || rule.threshold > 1000) {
    throw createError({ statusCode: 400, statusMessage: 'Threshold must be an integer from 1 to 1000' })
  }
}
