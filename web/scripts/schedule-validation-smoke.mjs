import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'

const base = process.env.CADENCE_URL || 'http://127.0.0.1:3189'
let cookie
async function request(path, method = 'GET', body, status = 200) {
  const response = await fetch(base + path, {
    method,
    headers: { ...(cookie ? { cookie } : {}), 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal: AbortSignal.timeout(15000),
  })
  assert.equal(response.status, status, `${method} ${path}: ${JSON.stringify(body)}`)
  const session = response.headers.get('set-cookie')
  if (session) cookie = session.split(';')[0]
  return response.json()
}

await request('/api/auth/register', 'POST', {
  name: 'Schedule validation smoke', email: randomUUID() + '@example.invalid',
  password: randomUUID(), workspaceName: 'Schedule validation smoke',
})
const defaults = { name: 'Validation smoke', command: 'echo validation', enabled: false, timezone: 'UTC' }
const invalid = [
  { schedule: '' }, { schedule: null }, { schedule: ['0', '0', '*', '*', '*'] },
  { schedule: '0 0 * *' }, { schedule: '0 0 0 * * *' }, { schedule: '60 * * * *' },
  { schedule: '0 24 * * *' }, { schedule: '*/0 * * * *' }, { schedule: '*/61 * * * *' },
  { schedule: '0 0 * * MON#6' }, { schedule: '0 0 32W * *' }, { schedule: '0 0 * * 6-1' },
  { schedule: '0 0 31 2 *' }, { schedule: '0 0 31 2 +MON' },
  { schedule: '0 0 * * *', timezone: '' }, { schedule: '0 0 * * *', timezone: null },
  { schedule: '0 0 * * *', timezone: 'Invalid/Timezone' },
]
for (const body of invalid) {
  const response = await request('/api/jobs', 'POST', { ...defaults, ...body }, 400)
  assert.ok(response.data?.message, 'Expected a specific schedule validation error')
}
assert.equal((await request('/api/jobs')).total, 0)

const job = await request('/api/jobs', 'POST', { ...defaults, schedule: '0 0 29 2 *' })
try {
  for (const body of invalid) {
    const response = await request('/api/jobs/' + job.id, 'PATCH', body, 400)
    assert.ok(response.data?.message, 'Expected a specific schedule validation error')
  }
  const unchanged = await request('/api/jobs/' + job.id)
  assert.equal(unchanged.schedule, job.schedule)
  assert.equal(unchanged.timezone, job.timezone)
  assert.equal(unchanged.scheduleCursor, job.scheduleCursor)
  const valid = await request('/api/jobs/' + job.id, 'PATCH', { schedule: '0 0 31 2 MON', timezone: 'Asia/Manila' })
  assert.equal(valid.schedule, '0 0 31 2 MON')
  assert.equal(valid.timezone, 'Asia/Manila')
  console.log(`PASS: ${invalid.length} invalid creates and edits rejected, existing schedule untouched, leap-day and OR patterns accepted.`)
} finally {
  await request('/api/jobs/' + job.id, 'DELETE')
}
