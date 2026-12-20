// Dependency-free HTTP load test: node scripts/perf/load-test.mjs --base http://localhost:5090 --password-env REAL_API_PASSWORD
//   --concurrency 20 --seconds 30 [--scenario read|mixed]
// Signs in as the demo users (e-mail prefixes from the seed), then drives each scenario request with N workers for the given
// time and prints p50/p95/p99/max, throughput and error counts per request name as a Markdown table. No secret is printed.
const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => (v.startsWith('--') ? [...a, [v.slice(2), all[i + 1]]] : a), []))
const base = args.base ?? 'http://localhost:5090'
const concurrency = Number(args.concurrency ?? 20)
const seconds = Number(args.seconds ?? 30)
const password = process.env[args['password-env'] ?? 'REAL_API_PASSWORD']
if (!password) throw new Error('set the demo password in the environment variable named by --password-env')

async function login(email) {
  const response = await fetch(`${base}/api/v1/auth/login`, {
    method: 'POST',
    headers: { 'content-type': 'application/json', 'x-client': 'mobile' },
    body: JSON.stringify({ email, password }),
  })
  if (!response.ok) throw new Error(`login ${email}: ${response.status}`)
  return (await response.json()).accessToken
}

const tokens = {}
for (const [role, email] of Object.entries({
  admin: 'admin@eventflow.test', organizer: 'organizer@eventflow.test', approver: 'approver@eventflow.test', attendee: 'attendee@eventflow.test',
})) tokens[role] = await login(args[`${role}-email`] ?? email)

const get = (name, path, role) => ({ name, path, role })
const scenario = [
  get('public events list', '/api/v1/events/public?pageSize=20', null),
  get('public events search', '/api/v1/events/public?q=event%2015330&pageSize=20', null),
  get('my events (organizer)', '/api/v1/events/mine?pageSize=20', 'organizer'),
  get('events list (staff)', '/api/v1/events?pageSize=20&sort=startsAt:desc', 'approver'),
  get('budgets list (staff)', '/api/v1/budgets?pageSize=20', 'approver'),
  get('budgets over limit', '/api/v1/budgets?overLimit=true&pageSize=20', 'approver'),
  get('audit log page', '/api/v1/audit-logs?pageSize=50', 'admin'),
  get('notifications', '/api/v1/notifications?pageSize=20', 'attendee'),
  get('unread count', '/api/v1/notifications/unread-count', 'attendee'),
  get('my registrations', '/api/v1/me/registrations?pageSize=20', 'attendee'),
  get('me', '/api/v1/me', 'attendee'),
]
const stats = new Map(scenario.map((s) => [s.name, { times: [], errors: 0, statuses: {} }]))
const end = Date.now() + seconds * 1000
let i = 0
async function worker() {
  while (Date.now() < end) {
    const s = scenario[i++ % scenario.length]
    const started = performance.now()
    let status = 0
    try {
      const response = await fetch(base + s.path, { headers: s.role ? { authorization: `Bearer ${tokens[s.role]}` } : {} })
      await response.arrayBuffer()
      status = response.status
    } catch {
      status = -1
    }
    const entry = stats.get(s.name)
    entry.times.push(performance.now() - started)
    entry.statuses[status] = (entry.statuses[status] ?? 0) + 1
    if (status !== 200) entry.errors++
  }
}
const started = Date.now()
await Promise.all(Array.from({ length: concurrency }, worker))
const elapsed = (Date.now() - started) / 1000
const q = (sorted, p) => sorted[Math.min(sorted.length - 1, Math.floor((p / 100) * sorted.length))]
console.log(`concurrency ${concurrency}, ${seconds}s, ${base}\n`)
console.log('| request | n | req/s | p50 ms | p95 ms | p99 ms | max ms | non-200 |')
console.log('|---|---:|---:|---:|---:|---:|---:|---|')
let total = 0
for (const [name, e] of stats) {
  const t = e.times.sort((a, b) => a - b)
  total += t.length
  const other = Object.entries(e.statuses).filter(([s]) => s !== '200').map(([s, n]) => `${s}×${n}`).join(' ') || '0'
  console.log(`| ${name} | ${t.length} | ${(t.length / elapsed).toFixed(1)} | ${q(t, 50).toFixed(0)} | ${q(t, 95).toFixed(0)} | ${q(t, 99).toFixed(0)} | ${t.at(-1).toFixed(0)} | ${other} |`)
}
console.log(`\ntotal ${total} requests, ${(total / elapsed).toFixed(1)} req/s`)
