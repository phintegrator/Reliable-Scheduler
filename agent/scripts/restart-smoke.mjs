import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { createServer } from 'node:http'
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'

const binary = resolve(process.argv[2] || 'target/release/reliable-scheduler-agent.exe')
const directory = await mkdtemp(join(tmpdir(), 'scheduler-agent-restart-'))
const config = join(directory, 'agent.json')
const pending = join(directory, 'state', 'pending-run.json')
const pidFile = join(directory, 'job-process-id.txt')
let firstCompletion
let recoveredCompletion
let claimCount = 0
let acceptCompletion = false
let agent

const server = createServer(async (req, res) => {
  const chunks = []
  for await (const chunk of req) chunks.push(chunk)
  const body = chunks.length ? JSON.parse(Buffer.concat(chunks)) : null
  res.setHeader('content-type', 'application/json')
  if (req.headers['x-api-key'] !== 'cd_live_restart_smoke') {
    res.writeHead(403).end('{}')
    return
  }
  if (req.url === '/api/agent/status') {
    res.end(JSON.stringify({ workspaceId: 'restart-smoke-workspace', scope: 'agent:execute' }))
  } else if (req.url === '/api/agent/local-jobs') {
    res.end(JSON.stringify({ accepted: true }))
  } else if (req.url === '/api/agent/claim') {
    claimCount++
    let run = claimCount === 1 ? {
      id: 'restart-smoke',
      job: { command: 'echo durable-output', workingDir: directory, timeoutSec: 10, retries: 0, retryDelaySec: 0 },
    } : null
    if (claimCount === 2 && process.platform === 'win32' && recoveredCompletion) {
      run = {
        id: 'containment-smoke',
        job: {
          command: `powershell.exe -NoProfile -Command "[IO.File]::WriteAllText('${pidFile.replaceAll("'", "''")}', [string]$PID); Start-Sleep -Seconds 30"`,
          workingDir: directory, timeoutSec: 60, retries: 0, retryDelaySec: 0,
        },
      }
    }
    res.end(JSON.stringify({ run }))
  } else if (req.url === '/api/agent/complete') {
    if (acceptCompletion) {
      recoveredCompletion = body
      res.end(JSON.stringify({ status: body.status }))
    } else {
      firstCompletion = body
      res.writeHead(503).end('{}')
    }
  } else if (req.url === '/api/agent/delivery-claim') {
    res.end(JSON.stringify({ delivery: null }))
  } else {
    res.writeHead(404).end('{}')
  }
})

async function waitFor(predicate, label, requireAgent = true) {
  const deadline = Date.now() + 20000
  while (Date.now() < deadline) {
    if (await predicate()) return
    if (requireAgent && agent && (agent.exitCode !== null || agent.signalCode !== null)) throw new Error('Agent unexpectedly exited')
    await delay(100)
  }
  throw new Error('Timed out waiting for ' + label)
}

function start() {
  return spawn(binary, ['--config', config], { stdio: 'inherit', windowsHide: true })
}

async function stop() {
  if (!agent || agent.exitCode !== null || agent.signalCode !== null) return
  const exited = new Promise(resolve => agent.once('exit', resolve))
  agent.kill()
  await exited
}

try {
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve))
  await writeFile(config, JSON.stringify({ url: 'http://127.0.0.1:' + server.address().port, key: 'cd_live_restart_smoke' }))
  agent = start()
  await waitFor(() => firstCompletion, 'first completion')
  const saved = JSON.parse(await readFile(pending, 'utf8'))
  assert.equal(saved.status, 'SUCCESS')
  assert.match(saved.stdout, /durable-output/)
  assert.deepEqual(saved, firstCompletion)
  await stop()
  acceptCompletion = true
  agent = start()
  await waitFor(() => recoveredCompletion, 'replayed completion')
  assert.deepEqual(recoveredCompletion, firstCompletion)
  await waitFor(async () => {
    try { await readFile(pending); return false }
    catch (error) { if (error.code === 'ENOENT') return true; throw error }
  }, 'outbox cleanup')
  console.log('PASS: actual result persisted before report, replayed after restart, and cleared after acknowledgement.')
  if (process.platform === 'win32') {
    let jobPid
    await waitFor(async () => {
      try { jobPid = Number(await readFile(pidFile, 'utf8')); return Number.isInteger(jobPid) && jobPid > 0 }
      catch (error) { if (error.code === 'ENOENT') return false; throw error }
    }, 'contained child process')
    await stop()
    await waitFor(() => {
      try { process.kill(jobPid, 0); return false }
      catch (error) { if (error.code === 'ESRCH') return true; throw error }
    }, 'process tree termination', false)
    console.log('PASS: killing the agent terminates its active Windows child process tree.')
  }
} finally {
  await stop()
  await new Promise(resolve => server.close(resolve))
  assert.equal(resolve(dirname(directory)), resolve(tmpdir()))
  await rm(directory, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
