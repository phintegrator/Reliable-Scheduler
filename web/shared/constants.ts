export const THEMES = [
  { id: 'light', label: 'Light', group: 'Classic' },
  { id: 'dark', label: 'Dark', group: 'Classic' },
  { id: 'cupcake', label: 'Cupcake', group: 'Playful' },
  { id: 'bumblebee', label: 'Bumblebee', group: 'Playful' },
  { id: 'emerald', label: 'Emerald', group: 'Nature' },
  { id: 'corporate', label: 'Corporate', group: 'Business' },
  { id: 'synthwave', label: 'Synthwave', group: 'Retro' },
  { id: 'retro', label: 'Retro', group: 'Retro' },
  { id: 'cyberpunk', label: 'Cyberpunk', group: 'Retro' },
  { id: 'valentine', label: 'Valentine', group: 'Playful' },
  { id: 'halloween', label: 'Halloween', group: 'Seasonal' },
  { id: 'garden', label: 'Garden', group: 'Nature' },
  { id: 'forest', label: 'Forest', group: 'Nature' },
  { id: 'aqua', label: 'Aqua', group: 'Nature' },
  { id: 'lofi', label: 'Lofi', group: 'Modern' },
  { id: 'pastel', label: 'Pastel', group: 'Playful' },
  { id: 'fantasy', label: 'Fantasy', group: 'Playful' },
  { id: 'wireframe', label: 'Wireframe', group: 'Utility' },
  { id: 'black', label: 'Black', group: 'Utility' },
  { id: 'luxury', label: 'Luxury', group: 'Business' },
  { id: 'dracula', label: 'Dracula', group: 'Dark' },
  { id: 'cmyk', label: 'CMYK', group: 'Playful' },
  { id: 'autumn', label: 'Autumn', group: 'Seasonal' },
  { id: 'business', label: 'Business', group: 'Business' },
  { id: 'acid', label: 'Acid', group: 'Retro' },
  { id: 'lemonade', label: 'Lemonade', group: 'Playful' },
  { id: 'night', label: 'Night', group: 'Dark' },
  { id: 'coffee', label: 'Coffee', group: 'Dark' },
  { id: 'winter', label: 'Winter', group: 'Seasonal' },
  { id: 'dim', label: 'Dim', group: 'Dark' },
  { id: 'nord', label: 'Nord', group: 'Dark' },
  { id: 'sunset', label: 'Sunset', group: 'Retro' },
  { id: 'caramellatte', label: 'Caramel Latte', group: 'Modern' },
  { id: 'abyss', label: 'Abyss', group: 'Dark' },
  { id: 'silk', label: 'Silk', group: 'Modern' },
] as const

export type ThemeId = (typeof THEMES)[number]['id']

export const PLANS = {
  FREE: {
    id: 'FREE', name: 'Free', price: 0, runs: 500, seats: 2, projects: 2, alertRules: 3, retentionDays: 7,
    tagline: 'For the curious tinkerer',
    features: ['500 runs / month', '2 team seats', '2 projects', '3 alert rules', '7-day log retention', 'Community support'],
  },
  PRO: {
    id: 'PRO', name: 'Pro', price: 19, runs: 10000, seats: 5, projects: 10, alertRules: 25, retentionDays: 30,
    tagline: 'For serious operators',
    features: ['10,000 runs / month', '5 team seats', '10 projects', '25 alert rules', '30-day log retention', 'Email + webhook alerts', 'Priority support'],
  },
  TEAM: {
    id: 'TEAM', name: 'Team', price: 79, runs: 100000, seats: 25, projects: 100, alertRules: 250, retentionDays: 90,
    tagline: 'For teams running fleets',
    features: ['100,000 runs / month', '25 team seats', 'Unlimited projects', 'Unlimited alert rules', '90-day log retention', 'SSO-ready roles', 'Audit log', 'SLA support'],
  },
  ENTERPRISE: {
    id: 'ENTERPRISE', name: 'Enterprise', price: 299, runs: 1000000, seats: 500, projects: 1000, alertRules: 1000, retentionDays: 365,
    tagline: 'For regulated, large-scale fleets',
    features: ['Unlimited runs (fair use)', 'Unlimited seats', 'Unlimited projects', 'Unlimited alert rules', '1-year log retention', 'Custom data residency', 'Dedicated support'],
  },
} as const

export type PlanId = keyof typeof PLANS

export const ROLES = ['OWNER', 'ADMIN', 'MEMBER', 'VIEWER'] as const
export type Role = (typeof ROLES)[number]

export const RUN_STATUSES = ['SUCCESS', 'FAILED', 'TIMEOUT', 'SKIPPED', 'INTERRUPTED', 'RUNNING', 'QUEUED'] as const
export type RunStatus = (typeof RUN_STATUSES)[number]

export const STATUS_META: Record<RunStatus, { label: string; badge: string; dot: string }> = {
  SUCCESS: { label: 'Success', badge: 'badge-success', dot: 'bg-success' },
  FAILED: { label: 'Failed', badge: 'badge-error', dot: 'bg-error' },
  TIMEOUT: { label: 'Timeout', badge: 'badge-warning', dot: 'bg-warning' },
  SKIPPED: { label: 'Skipped', badge: 'badge-ghost', dot: 'bg-base-content/40' },
  INTERRUPTED: { label: 'Interrupted', badge: 'badge-secondary', dot: 'bg-secondary' },
  QUEUED: { label: 'Queued', badge: 'badge-ghost', dot: 'bg-base-content/40' },
  RUNNING: { label: 'Running', badge: 'badge-info', dot: 'bg-info' },
}

export const TRIGGERS = ['SCHEDULED', 'MANUAL', 'RETRY', 'CATCH_UP'] as const
export type Trigger = (typeof TRIGGERS)[number]

export const CATCH_UP_POLICIES = ['RUN_ONCE', 'SKIP', 'ALWAYS'] as const
export type CatchUpPolicy = (typeof CATCH_UP_POLICIES)[number]

export const ALERT_TYPES = ['RUN_FAILED', 'JOB_TIMEOUT', 'JOB_SILENT', 'QUOTA_WARNING'] as const
export type AlertType = (typeof ALERT_TYPES)[number]

export const CHANNELS = ['WEBHOOK', 'EMAIL', 'SLACK'] as const
export type Channel = (typeof CHANNELS)[number]

export const PERMISSIONS: Record<Role, string[]> = {
  OWNER: ['*'],
  ADMIN: ['workspace:update', 'job:*', 'run:*', 'alert:*', 'key:*', 'member:*', 'billing:read'],
  MEMBER: ['job:read', 'job:create', 'job:update', 'run:read', 'alert:read', 'alert:create', 'key:read', 'member:read'],
  VIEWER: ['job:read', 'run:read', 'alert:read', 'key:read', 'member:read'],
}

export function slugify(value: string): string {
  return value.toLowerCase().trim().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 48) || 'workspace'
}

export function can(role: string, permission: string): boolean {
  const granted = PERMISSIONS[role as Role] || []
  return granted.includes('*') || granted.includes(permission) || granted.includes(permission.split(':')[0] + ':*')
}

export const INTEGRATIONS = [
  { id: 'relatablescheduler', name: 'ReliableScheduler', description: 'Windows service agent with durable journal & catch-up', category: 'Agent', installed: true },
  { id: 'slack', name: 'Slack', description: 'Post failures into channels and threads', category: 'Notify', installed: true },
  { id: 'webhook', name: 'Webhooks', description: 'HTTP deliveries for failed and timed out runs', category: 'Notify', installed: true },
  { id: 'email', name: 'Email', description: 'Requires an email provider', category: 'Notify', installed: false },
  { id: 'github', name: 'GitHub Actions', description: 'Receive workflow outcomes via ingest API', category: 'CI/CD', installed: false },
  { id: 'k8s', name: 'Kubernetes CronJobs', description: 'Side-car agent for cluster schedules', category: 'Infra', installed: false },
  { id: 'pagerduty', name: 'PagerDuty', description: 'Escalate critical incidents on-call', category: 'Notify', installed: false },
  { id: 'datadog', name: 'Datadog', description: 'Forward metrics and events', category: 'Observability', installed: false },
] as const
