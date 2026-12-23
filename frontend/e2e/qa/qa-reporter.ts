import { copyFileSync, existsSync, mkdirSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs'
import { basename, join } from 'node:path'
import type { FullResult, Reporter, TestCase, TestResult } from '@playwright/test/reporter'
import { secretsToRedact, writesAllowed } from './qa-config.ts'

interface Row {
  title: string
  project: string
  status: string
  ms: number
  error: string
  shots: string[]
}

/** Markdown report with the screenshots the tests attached. Everything is redacted: passwords of the QA accounts, bearer tokens, JWTs. */
export default class QaReporter implements Reporter {
  private readonly rows: Row[] = []
  private readonly dir: string
  private started = new Date()

  constructor(options: { dir?: string } = {}) {
    this.dir = options.dir ?? 'qa-report'
  }

  onBegin(): void {
    this.started = new Date()
    mkdirSync(join(this.dir, 'screenshots'), { recursive: true })
  }

  onTestEnd(test: TestCase, result: TestResult): void {
    const shots: string[] = []
    for (const attachment of result.attachments) {
      if (attachment.contentType !== 'image/png') continue
      let source = attachment.path
      if (!source && attachment.body) {
        source = join(this.dir, 'screenshots', `${String(this.rows.length)}-${basename(attachment.name)}.png`)
        writeFileSync(source, attachment.body)
      }
      if (!source || !existsSync(source)) continue
      const name = `${String(this.rows.length)}-${attachment.name.replace(/[^\w.-]+/g, '_')}.png`
      const target = join(this.dir, 'screenshots', name)
      if (source !== target) copyFileSync(source, target)
      shots.push(`screenshots/${name}`)
    }
    this.rows.push({
      title: test.titlePath().slice(2).join(' › '),
      project: test.parent.project()?.name ?? '',
      status: result.status === 'skipped' ? 'skipped' : result.status === 'passed' ? 'passed' : 'FAILED',
      ms: result.duration,
      error: result.error?.message ? this.redact(result.error.message).split('\n').slice(0, 12).join('\n') : '',
      shots,
    })
  }

  /** Playwright's error-context.md snapshots form fields, including a typed password: scrub every text artifact. */
  private scrubArtifacts(dir: string): void {
    if (!existsSync(dir)) return
    for (const name of readdirSync(dir)) {
      const path = join(dir, name)
      if (statSync(path).isDirectory()) this.scrubArtifacts(path)
      else if (/\.(md|txt|json|log)$/.test(name)) writeFileSync(path, this.redact(readFileSync(path, 'utf8')))
    }
  }

  onEnd(result: FullResult): void {
    this.scrubArtifacts(join(this.dir, 'artifacts'))
    const count = (s: string) => this.rows.filter((r) => r.status === s).length
    const lines = [
      '# EventFlow QA report',
      '',
      `- Target: ${this.redact(process.env.QA_BASE_URL ?? '')}`,
      `- Started: ${this.started.toISOString()}  ·  finished: ${new Date().toISOString()}`,
      `- Mode: ${writesAllowed() ? 'writes ENABLED (role flows ran)' : 'read-only smoke (QA_ALLOW_WRITES not set)'}`,
      `- Result: **${result.status}** — ${String(count('passed'))} passed, ${String(count('FAILED'))} failed, ${String(count('skipped'))} skipped`,
      '',
      '| Status | Area | Check | Time |',
      '|---|---|---|---|',
      ...this.rows.map(
        (r) => `| ${r.status} | ${r.project} | ${r.title.replace(/\|/g, '\\|')} | ${(r.ms / 1000).toFixed(1)} s |`,
      ),
      '',
    ]
    const failed = this.rows.filter((r) => r.status === 'FAILED')
    if (failed.length > 0) {
      lines.push('## Failures', '')
      for (const r of failed) lines.push(`### ${r.title}`, '', '```', r.error || '(no message)', '```', '')
    }
    const withShots = this.rows.filter((r) => r.shots.length > 0)
    if (withShots.length > 0) {
      lines.push('## Screenshots', '')
      for (const r of withShots) for (const s of r.shots) lines.push(`- ${r.title}: ![${basename(s)}](${s})`)
      lines.push('')
    }
    lines.push(
      '_No passwords, tokens or connection strings are written to this report. Screenshots show pages as a user sees them._',
      '',
    )
    writeFileSync(join(this.dir, 'report.md'), lines.join('\n'))
    console.log(`QA report: ${join(this.dir, 'report.md')}`)
  }

  private redact(text: string): string {
    let out = text
    for (const secret of secretsToRedact()) if (secret) out = out.split(secret).join('[redacted]')
    return out
      .replace(/Bearer\s+[\w.-]+/g, 'Bearer [redacted]')
      .replace(/eyJ[\w-]{10,}\.[\w-]{10,}\.[\w-]*/g, '[jwt redacted]')
  }
}
