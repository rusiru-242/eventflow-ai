// SignalR fan-out: N connections of the demo organizer, one attendee registration that notifies the organizer, time until every connection has it.
//   node scripts/perf/signalr-fanout.mjs --base http://localhost:5091 --connections 300 --password-env REAL_API_PASSWORD
// Delivery is outbox -> dispatcher -> hub; start the API with Jobs__OutboxDispatcher__Interval=00:00:02 to measure the hub, not the poll.
import { createRequire } from 'node:module'
const require = createRequire(new URL('../../frontend/package.json', import.meta.url))
const signalR = require('@microsoft/signalr')
const args = Object.fromEntries(process.argv.slice(2).reduce((a, v, i, all) => (v.startsWith('--') ? [...a, [v.slice(2), all[i + 1]]] : a), []))
const base = args.base ?? 'http://localhost:5091'
const n = Number(args.connections ?? 300)
const password = process.env[args['password-env'] ?? 'REAL_API_PASSWORD']
if (!password) throw new Error('set the demo password in the environment variable named by --password-env')
const json = (r) => r.json()
const login = await fetch(`${base}/api/v1/auth/login`, { method: 'POST', headers: { 'content-type': 'application/json', 'x-client': 'mobile' }, body: JSON.stringify({ email: 'organizer@eventflow.test', password }) }).then(json)
const token = login.accessToken
const attendee = await fetch(`${base}/api/v1/auth/login`, { method: 'POST', headers: { 'content-type': 'application/json', 'x-client': 'mobile' }, body: JSON.stringify({ email: `attendee${args.attendee ?? 3}@eventflow.test`, password }) }).then(json)
const auth = { authorization: `Bearer ${attendee.accessToken}`, 'content-type': 'application/json' }

const received = new Array(n).fill(0)
const firstAt = new Array(n).fill(0)
const connections = []
const t0 = performance.now()
for (let i = 0; i < n; i++) {
  const c = new signalR.HubConnectionBuilder().withUrl(`${base}/hubs/notifications`, { accessTokenFactory: () => token, transport: signalR.HttpTransportType.WebSockets, skipNegotiation: true }).configureLogging(signalR.LogLevel.None).build()
  c.on('notificationCreated', () => { received[i]++; firstAt[i] ||= performance.now() })
  connections.push(c)
}
let opened = 0
const batch = 25
for (let i = 0; i < n; i += batch) await Promise.all(connections.slice(i, i + batch).map((c) => c.start().then(() => opened++).catch(() => {})))
console.log(`opened ${opened}/${n} connections in ${((performance.now() - t0) / 1000).toFixed(1)} s`)

// Trigger: an attendee registers for the organizer's published demo event.
let sent = 0
let triggered = 0
const detail = await fetch(`${base}/api/v1/events/public/demo-published-music-evening`).then(json)
const ticket = detail?.ticketTypes?.[0]
if (ticket) {
  // Free the seat first if this attendee still holds one from an earlier run (cancel, then register again).
  const mine = await fetch(`${base}/api/v1/me/registrations?pageSize=100`, { headers: auth }).then(json)
  for (const reg of mine.items ?? []) if (reg.event?.id === detail.id && reg.status === 'Registered') await fetch(`${base}/api/v1/registrations/${reg.id}`, { method: 'DELETE', headers: auth })
  await new Promise((r) => setTimeout(r, 3000)) // let the cancellation's own notification arrive first
  received.fill(0); firstAt.fill(0)
  const r = await fetch(`${base}/api/v1/events/${detail.id}/registrations`, { method: 'POST', headers: { ...auth, 'idempotency-key': crypto.randomUUID() }, body: JSON.stringify({ ticketTypeId: ticket.id }) })
  console.log(`registration answered ${r.status}`)
  if (r.status === 201) { sent = performance.now(); triggered = 1 }
}
if (!triggered) { console.log('could not trigger a registration (no suitable event); connections only'); }
else {
  const deadline = performance.now() + 15000
  while (performance.now() < deadline && received.filter((x) => x > 0).length < opened) await new Promise((r) => setTimeout(r, 100))
  const got = firstAt.filter(Boolean).map((t) => t - sent).sort((a, b) => a - b)
  if (got.length === 0) console.log('no notification reached the organizer: a registration creates no outbox notification (only cancellations and promotions do), so there is nothing to time. Connection capacity is what this run measures.')
  else {
  const q = (p) => got[Math.min(got.length - 1, Math.floor((p / 100) * got.length))]
  console.log(`delivered to ${got.length}/${opened} connections; latency after the registration response: p50 ${q(50).toFixed(0)} ms, p95 ${q(95).toFixed(0)} ms, max ${got.at(-1).toFixed(0)} ms (includes the dispatcher poll)`)
  }
}
console.log(`heap ${(process.memoryUsage().heapUsed / 1048576).toFixed(0)} MB (client)`)
await Promise.all(connections.map((c) => c.stop().catch(() => {})))
