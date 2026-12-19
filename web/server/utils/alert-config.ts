export function validateAlertConfig(rule: Record<string, any>) {
  if (!['RUN_FAILED', 'JOB_TIMEOUT'].includes(rule.type)) {
    throw createError({ statusCode: 400, statusMessage: 'Choose a supported run event' })
  }
  if (!['WEBHOOK', 'SLACK'].includes(rule.channel)) {
    throw createError({ statusCode: 503, statusMessage: 'Email delivery provider is not configured' })
  }
  try {
    const url = new URL(rule.target)
    if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) throw new Error()
    if (rule.channel === 'SLACK' && (url.protocol !== 'https:' || url.hostname !== 'hooks.slack.com')) throw new Error()
  } catch {
    throw createError({ statusCode: 400, statusMessage: 'A valid webhook URL is required' })
  }
  if (!Number.isInteger(rule.threshold) || rule.threshold < 1 || rule.threshold > 1000) {
    throw createError({ statusCode: 400, statusMessage: 'Threshold must be an integer from 1 to 1000' })
  }
}
