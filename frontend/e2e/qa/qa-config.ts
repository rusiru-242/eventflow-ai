import { existsSync, readFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve, dirname, parse } from 'node:path'

/**
 * Safety rails of the staging QA suite (docs/QA_STAGING.md). Nothing here prints or returns a password except `loadCredentials`, whose result
 * only the API helper uses.
 */
export type QaSlot = 'attendee' | 'organizer' | 'approver1' | 'approver2' | 'venue' | 'resource' | 'admin'

export interface QaAccount {
  slot: QaSlot
  role: string
  email: string
  password: string
  id: string
}

export interface QaCredentials {
  runId: string
  databaseHost: string
  accounts: QaAccount[]
}

export function baseUrl(): URL {
  const raw = process.env.QA_BASE_URL
  if (!raw) throw new Error('QA_BASE_URL is not set (the web app or gateway URL to test).')
  return new URL(raw)
}

/** The suite only runs against hosts you listed in QA_ALLOWED_HOSTS (comma-separated `host` or `host:port`), so it can never hit production by accident. */
export function assertAllowedTarget(): URL {
  const url = baseUrl()
  const allowed = (process.env.QA_ALLOWED_HOSTS ?? '')
    .split(',')
    .map((h) => h.trim().toLowerCase())
    .filter(Boolean)
  if (allowed.length === 0) {
    throw new Error(
      'QA_ALLOWED_HOSTS is not set: list the exact host(s) this run may test, e.g. QA_ALLOWED_HOSTS=staging.example.org',
    )
  }
  const host = url.hostname.toLowerCase()
  const hostPort = url.port ? `${host}:${url.port}` : host
  if (!allowed.includes(host) && !allowed.includes(hostPort)) {
    throw new Error(`Refusing to run: ${hostPort} is not in QA_ALLOWED_HOSTS. Nothing was requested.`)
  }
  return url
}

export function writesAllowed(): boolean {
  return process.env.QA_ALLOW_WRITES === '1'
}

export function defaultCredentialsFile(): string {
  return join(tmpdir(), 'eventflow-qa', 'credentials.json')
}

function insideGitWorkTree(path: string): boolean {
  for (let dir = resolve(dirname(path)); ; dir = dirname(dir)) {
    if (existsSync(join(dir, '.git'))) return true
    if (dir === parse(dir).root) return false
  }
}

let cached: QaCredentials | undefined

/** Reads the credentials the `qa-users create` command wrote (outside the repository). The suite has no other source of passwords. */
export function loadCredentials(): QaCredentials {
  if (cached) return cached
  const file = process.env.QA_CREDENTIALS_FILE ?? defaultCredentialsFile()
  if (insideGitWorkTree(file)) throw new Error('The credentials file must be outside the repository.')
  if (!existsSync(file))
    throw new Error(`No credentials file (${file}). Create the QA users first: docs/QA_STAGING.md step 2.`)
  const parsed = JSON.parse(readFileSync(file, 'utf8')) as {
    runId: string
    databaseHost: string
    accounts: QaAccount[]
  }
  cached = { runId: parsed.runId, databaseHost: parsed.databaseHost, accounts: parsed.accounts }
  return cached
}

export function account(slot: QaSlot): QaAccount {
  const found = loadCredentials().accounts.find((a) => a.slot === slot)
  if (!found) throw new Error(`The credentials file has no ${slot} account.`)
  return found
}

/** Every secret-looking value this run knows, for redacting reports. */
export function secretsToRedact(): string[] {
  try {
    return loadCredentials().accounts.map((a) => a.password)
  } catch {
    return []
  }
}
