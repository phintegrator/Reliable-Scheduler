import { randomUUID } from 'node:crypto'
import { spawn } from 'node:child_process'
import { createServer } from 'node:http'
import { resolve } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'
import assert from 'node:assert/strict'

const base = process.env.CADENCE_URL || 'http://127.0.0.1:3189'
const binary = resolve(process.argv[2] || '../agent/target/debug/reliable-scheduler-agent.exe')
let cookie
let agent
let receiver
let receivedAlert
async function request(path, body, headers = {}) {
  const response = await fetch(base + path, {
    method: body === undefined ? 'GET' : 'POST',
    headers: { ...headers, ...(cookie ? { cookie } : {}), 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal: AbortSignal.timeout(15000),
  })
  assert.ok(response.ok, path + ': HTTP ' + response.status)
  const session = response.headers.get('set-cookie')
  if (session) cookie = session.split(';')[0]
  return response.json()
}

try {
  receiver = createServer(async (req, res) => {
    const chunks = []
    for await (const chunk of req) chunks.push(chunk)
    receivedAlert = { payload: JSON.parse(Buffer.concat(chunks).toString()), key: req.headers['x-api-key'] }
    res.writeHead(204).end()
  })
  await new Promise(resolve => receiver.listen(0, '127.0.0.1', resolve))
  const identity = randomUUID()
  await request('/api/auth/register', {
    name: 'Agent smoke test', email: identity + '@example.invalid',
    password: randomUUID(), workspaceName: 'Agent smoke ' + identity,
  })
  const key = await request('/api/keys', { name: 'Smoke agent', scopes: 'agent:execute' })
  const agentIdentity = await request('/api/agent/status', undefined, { 'x-api-key': key.secret })
  assert.equal(agentIdentity.keyId, key.id)
  assert.equal(agentIdentity.scope, 'agent:execute')
  const windows = process.platform === 'win32'
  const specs = [
    { name: 'Success smoke', command: 'echo actual-output', retries: 0, timeoutSec: 10 },
    { name: 'Failure smoke', command: windows ? 'exit /b 7' : 'exit 7', retries: 1, retryDelaySec: 0, timeoutSec: 10 },
    { name: 'Timeout smoke', command: windows ? 'ping -n 15 127.0.0.1' : 'sleep 15', retries: 0, timeoutSec: 1 },
  ]
  const ids = []
  for (const spec of specs) {
    const job = await request('/api/jobs', { ...spec, enabled: false })
    if (spec.name === 'Failure smoke') {
      await request('/api/alerts', { name: 'Smoke webhook', type: 'RUN_FAILED', channel: 'WEBHOOK', target: `http://127.0.0.1:${receiver.address().port}/alert`, jobId: job.id, threshold: 1 })
    }
    const run = await request('/api/jobs/' + job.id + '/trigger', {})
    assert.equal(run.status, 'QUEUED')
    ids.push(run.id)
  }

  agent = spawn(binary, [], {
    env: { ...process.env, CADENCE_URL: base, CADENCE_AGENT_KEY: key.secret, ALLOW_PRIVATE_WEBHOOKS: '1' },
    stdio: 'inherit',
    windowsHide: true,
  })
  await new Promise((resolve, reject) => {
    agent.once('spawn', resolve)
    agent.once('error', reject)
  })
  const scheduledJob = await request('/api/jobs', { name: 'Scheduled smoke', command: 'echo scheduled-output', schedule: '* * * * *', timezone: 'UTC', timeoutSec: 10, retries: 0 })
  let results
  const deadline = Date.now() + 60_000
  do {
    assert.equal(agent.exitCode, null, 'Agent exited unexpectedly')
    await delay(1000)
    results = await Promise.all(ids.map(id => request('/api/runs/' + id)))
    if (results.every(run => !['QUEUED', 'RUNNING'].includes(run.status))) break
  } while (Date.now() < deadline)
  assert.equal(results[0].status, 'SUCCESS')
  assert.match(results[0].stdout, /actual-output/)
  assert.equal(results[1].status, 'FAILED')
  assert.equal(results[1].exitCode, 7)
  assert.equal(results[1].attempts, 2)
  assert.equal(results[2].status, 'TIMEOUT')
  console.log('Real process success, retry, exit code, and timeout: PASS')
  const deliveryDeadline = Date.now() + 20000
  let delivery
  do {
    const run = await request('/api/runs/' + ids[1])
    delivery = run.deliveries.find(item => item.status === 'SENT')
    if (delivery) break
    await delay(1000)
  } while (Date.now() < deliveryDeadline)
  assert.equal(delivery?.responseCode, 204)
  assert.equal(receivedAlert?.payload.runId, ids[1])
  assert.equal(receivedAlert?.key, undefined)
  console.log('Real webhook receipt and persisted response code: PASS')
  const scheduledDeadline = Date.now() + 90000
  let scheduledRun
  do {
    assert.equal(agent.exitCode, null, 'Agent exited unexpectedly')
    await delay(1000)
    const job = await request('/api/jobs/' + scheduledJob.id)
    scheduledRun = job.runs.find(run => run.status === 'SUCCESS')
    if (scheduledRun) break
  } while (Date.now() < scheduledDeadline)
  assert.ok(scheduledRun, 'Expected a real scheduled run')
  assert.match(scheduledRun.stdout, /scheduled-output/)
  assert.equal(scheduledRun.trigger, 'SCHEDULED')
  console.log('Cron scheduled execution: PASS')
} finally {
  if (agent) agent.kill()
  if (receiver) receiver.close()
}
