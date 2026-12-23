import { assertAllowedTarget, loadCredentials, writesAllowed } from './qa-config.ts'

/** Runs before anything else: refuses a target that is not on the allow-list and a missing credentials file. Prints no secret. */
export default function globalSetup(): void {
  const url = assertAllowedTarget()
  const credentials = loadCredentials()
  console.log(
    `QA target ${url.origin} (allowed); run ${credentials.runId}; writes ${writesAllowed() ? 'ENABLED' : 'disabled (read-only smoke)'}`,
  )
}
