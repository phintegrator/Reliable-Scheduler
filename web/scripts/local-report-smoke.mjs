import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { spawn } from 'node:child_process'
import { createServer } from 'node:http'
import { mkdtemp, rm, writeFile } from 'node:fs/promises'
import { connect } from 'node:net'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { DatabaseSync } from 'node:sqlite'
import { setTimeout as delay } from 'node:timers/promises'

const base = process.env.CADENCE_URL || 'http://127.0.0.1:3189'
const binary = resolve(process.argv[2] || '../agent/target/release/reliable-scheduler-agent.exe')
assert.equal(process.platform, 'win32', 'This smoke test exercises Windows IPC and execution')
const directory = await mkdtemp(join(tmpdir(), 'scheduler-local-report-'))
const state = join(directory, 'state')
const database = join(state, 'local-scheduler.db')
const config = join(directory, 'agent.json')
const pipe = 'ReliableSchedulerReportSmoke-' + randomUUID()
let worker
let cookie
let key
let online = false
let lostAck = false
let submissions = 0
let submittedReport

async function request(path, method = 'GET', body, expected = 200) {
  const response = await fetch(base + path, {
    method,
    headers: { ...(cookie ? { cookie } : {}), 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal: AbortSignal.timeout(15000),
  })
  assert.equal(response.status, expected, path)
  const session = response.headers.get('set-cookie')
  if (session) cookie = session.split(';')[0]
  return response.json()
}

// This proxy initially simulates an unavailable control plane. After reconnect,
// it deliberately loses the first local-report response after the real server commits.
const proxy = createServer(async (req, res) => {
  try {
    const chunks = []
    for await (const chunk of req) chunks.push(chunk)
    if (!online) {
      res.writeHead(503, { 'content-type': 'application/json' }).end('{}')
      return
    }
    const body = Buffer.concat(chunks)
    const response = await fetch(base + req.url, {
      method: req.method,
      headers: { 'x-api-key': req.headers['x-api-key'] || '', 'content-type': 'application/json' },
      body: body.length ? body : undefined,
      signal: AbortSignal.timeout(15000),
    })
    const responseBody = await response.arrayBuffer()
    if (req.url === '/api/agent/local-report' && response.ok) {
      submissions++
      const report = JSON.parse(body)
      if (!lostAck) {
        submittedReport = report
        lostAck = true
        res.destroy()
        return
      }
      assert.deepEqual(report, submittedReport, 'Worker must replay the same report identity and contents')
    }
    res.writeHead(response.status, { 'content-type': 'application/json' }).end(Buffer.from(responseBody))
  } catch (error) {
    console.error('Proxy error:', error.message)
    res.destroy()
  }
})

function ipc(command, payload = null) {
  return new Promise((resolve, reject) => {
    const id = randomUUID()
    const socket = connect('\\\\.\\pipe\\' + pipe)
    let received = ''
    socket.setTimeout(5000, () => socket.destroy(new Error('IPC timeout')))
    socket.on('error', reject)
    socket.on('connect', () => socket.write(JSON.stringify({ id, command, payload }) + '\n'))
    socket.on('data', chunk => {
      received += chunk.toString()
      const newline = received.indexOf('\n')
      if (newline < 0) return
      try {
        const response = JSON.parse(received.slice(0, newline))
        assert.equal(response.id, id)
        assert.ok(response.ok, response.error)
        resolve(response.data)
      } catch (error) { reject(error) }
      finally { socket.end() }
    })
  })
}

function readLocal(sql, ...parameters) {
  const db = new DatabaseSync(database, { readOnly: true })
  try { return db.prepare(sql).get(...parameters) }
  finally { db.close() }
}

async function until(predicate, label, milliseconds = 40000) {
  const deadline = Date.now() + milliseconds
  while (Date.now() < deadline) {
    if (worker && (worker.exitCode !== null || worker.signalCode !== null)) throw new Error('Worker exited unexpectedly: ' + label)
    try {
      const result = await predicate()
      if (result) return result
    } catch (error) {
      if (!['ENOENT', 'SQLITE_ERROR', 'ERR_SQLITE_ERROR', 'ECONNREFUSED', 'EBUSY'].includes(error.code) && !String(error.message).includes('Scheduler heartbeat')) throw error
    }
    await delay(200)
  }
  throw new Error('Timed out: ' + label)
}

function start(args, env = process.env) {
  worker = spawn(binary, args, { env, windowsHide: true, stdio: 'inherit' })
  return new Promise((resolve, reject) => {
    worker.once('spawn', resolve)
    worker.once('error', reject)
  })
}

async function stop(kill = true) {
  if (!worker || worker.exitCode !== null || worker.signalCode !== null) return
  const exited = new Promise(resolve => worker.once('exit', resolve))
  if (kill) worker.kill()
  await Promise.race([exited, delay(15000, undefined, { ref: false }).then(() => { throw new Error('Worker stop timed out') })])
  worker = undefined
}

try {
  await new Promise(resolve => proxy.listen(0, '127.0.0.1', resolve))
  const identity = randomUUID()
  await request('/api/auth/register', 'POST', {
    name: 'Local reporting smoke', email: identity + '@example.invalid',
    password: randomUUID(), workspaceName: 'Local reporting ' + identity,
  })
  key = await request('/api/keys', 'POST', { name: 'Local report smoke', scopes: 'agent:execute' })
  await writeFile(config, JSON.stringify({ url: 'http://127.0.0.1:' + proxy.address().port, key: key.secret, localOnly: false }))
  await start(['--local', '--state-dir', state], { ...process.env, RELIABLE_SCHEDULER_PIPE: pipe })
  await until(() => ipc('ping'), 'standalone worker IPC')
  const jobId = randomUUID()
  const neverRunId = randomUUID()
  const due = new Date(Date.now() + 12000).toISOString()
  await ipc('save-job', {
    id: jobId, name: 'Offline local reporting smoke', enabled: true,
    schedule: { $type: 'once', atUtc: due },
    exePath: join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'WindowsPowerShell', 'v1.0', 'powershell.exe'),
    arguments: '-NoProfile -Command "Start-Sleep -Seconds 2; Write-Output local-offline-output"',
    workingDirectory: directory, timeoutSeconds: 20, retryAttempts: 0,
    retryDelaySeconds: 0, catchUp: 0, interruptedRun: 0,
  })
  await ipc('save-job', {
    id: neverRunId, name: 'Disabled inventory-only job', enabled: false,
    schedule: { $type: 'once', atUtc: due },
    exePath: join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'cmd.exe'),
    arguments: '/D /C echo inventory-only', workingDirectory: directory,
    timeoutSeconds: 20, retryAttempts: 0, retryDelaySeconds: 0, catchUp: 0, interruptedRun: 0,
  })
  // Wait for the standalone process to exit normally after accepting stop.
  const exited = new Promise(resolve => worker.once('exit', resolve))
  await ipc('stop-worker')
  await Promise.race([exited, delay(15000, undefined, { ref: false }).then(() => { throw new Error('Standalone stop timed out') })])
  worker = undefined
  await start(['--config', config])
  const run = await until(() => {
    const result = readLocal('SELECT id,status,attempts,stdout FROM local_runs WHERE job_id=?', jobId)
    return result?.status === 'SUCCESS' ? result : null
  }, 'scheduled local run while Cadence is offline')
  assert.equal(run.attempts, 1)
  assert.match(run.stdout, /local-offline-output/)
  assert.equal((await request('/api/runs')).total, 0)
  console.log('PASS: configured Rust worker executes a scheduled local job during a real HTTP outage.')

  online = true
  await until(() => lostAck, 'server commit followed by deliberately lost response')
  const clientId = readLocal("SELECT value FROM local_state WHERE key='client_id'").value
  const prefix = 'local_' + key.workspaceId + '_' + clientId + '_'
  const mirroredJob = prefix + jobId
  const mirroredRun = prefix + run.id
  const inventoryOnly = await request('/api/jobs/' + prefix + neverRunId)
  assert.equal(inventoryOnly.enabled, false)
  assert.equal(inventoryOnly.stats.total, 0)
  assert.equal(inventoryOnly.name, 'Disabled inventory-only job')
  console.log('PASS: disabled job with no run history appears in Cadence inventory.')
  const accepted = await request('/api/runs/' + mirroredRun)
  assert.equal(accepted.status, 'SUCCESS')
  assert.match(accepted.stdout, /local-offline-output/)
  const usageBefore = (await request('/api/billing')).usage.computeMs
  assert.ok(usageBefore > 0, 'Expected measurable execution duration')
  assert.equal(readLocal('SELECT acknowledged FROM local_reports WHERE run_id=?', run.id).acknowledged, 0)
  await stop()
  await start(['--config', config])
  await until(() => readLocal('SELECT acknowledged FROM local_reports WHERE run_id=?', run.id)?.acknowledged === 1, 'durable replay acknowledgement')
  assert.ok(submissions >= 2)
  const listing = await request('/api/runs')
  assert.equal(listing.total, 1)
  const job = await request('/api/jobs/' + mirroredJob)
  assert.equal(job.enabled, true)
  assert.match(job.schedule, /Once/)
  assert.equal(job.command, 'ingested-run')
  assert.equal(job.stats.total, 1)
  assert.equal((await request('/api/billing')).usage.computeMs, usageBefore)
  await request('/api/jobs/' + mirroredJob, 'PATCH', { enabled: true }, 400)
  await request('/api/jobs/' + mirroredJob + '/trigger', 'POST', {}, 400)
  await request('/api/jobs/' + mirroredJob, 'DELETE', undefined, 400)
  const overview = await request('/api/overview')
  assert.equal(overview.agents.find(agent => agent.id === key.id).connected, true)
  const confirmedKey = (await request('/api/keys')).find(agent => agent.id === key.id)
  assert.ok(confirmedKey.inventorySyncedAt)
  assert.equal(confirmedKey.inventoryJobCount, 2)
  assert.ok(confirmedKey.inventoryHost)
  console.log('PASS: local result replay survives worker restart and lost acknowledgement, creates one mirrored run, and preserves usage and local ownership.')
} finally {
  await stop()
  if (key) {
    try { await request('/api/keys/' + key.id, 'DELETE') }
    catch (error) { console.error('Test key cleanup:', error.message) }
  }
  proxy.closeAllConnections()
  await new Promise(resolve => proxy.close(resolve))
  await rm(directory, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 })
}
