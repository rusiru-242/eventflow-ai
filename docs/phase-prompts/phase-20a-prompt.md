# EventFlow AI — Phase 20A: Release preparation (everything that does NOT need a deployed host)

(Reconstructed from the owner's Phase 20A prompt as received; wording condensed, scope and rules preserved.)

## Git
Branch `phase/20a-release-prep` from updated main; never commit to main; push at the end. The human opens the PR, waits for CI, merges with "Create a merge commit" and tags `phase-20a`. Phase 20B deploys, runs QA on the deployed URL, fixes, and tags v1.0.0.

## Hard rules
Never connect to Neon; never read or print secrets or user-secrets; no secrets in files, logs, chat or reports. Do not run neon-setup.ps1, set-gemini-key.ps1, set-dev-secrets.ps1 or run-ai-service.ps1. Stop only processes you started; check C: free space (stop under 5 GB); delete only your own scratch files and containers. Do not weaken any test or threshold. Do not create the v1.0.0 tag or bump to a final release state beyond preparing it. Report honestly what is unverified.

## Scope
1. Leftovers: stale ExecuteProposal OpenAPI summary; first-load 401 console error with console-clean Playwright assertions; dark-theme axe sweep; mobile items checkable without a device (and a list of what only a device can verify).
2. `neon-setup.ps1`: `-SecretsId` and `-Production` (requires `-SecretsId`, typed word `production`, refuses the dev store host, never writes the dev store, asks before starting the local API), tests, corrected DEPLOYMENT.md and NEON_SETUP.md.
3. Dependency review in this branch (Dependabot PRs are not merged or closed): minor and patch groups first, each major in its own commit with full tests, audits and licence checks, deferred majors listed with reasons.
4. QA automation for a deployed host (`scripts/qa`, `frontend/e2e/qa`): host allow-list, read-only by default, writes behind `QA_ALLOW_WRITES=1`, disposable QA users with random passwords outside the repo, flows for every role including the two-approval high-value case, gateway checks, a secret-free report; proved locally with writes enabled; `docs/QA_STAGING.md`.
5. Human checklists: short ordered `QA_MANUAL_CHECKLIST.md` and `ai-service/live-checks.md`, plus a one-page "what to send back" template.
6. Release docs: README, role guides, `ADMIN_GUIDE.md`, `CHANGELOG.md`, `KNOWN_LIMITATIONS.md`, `ROADMAP_V1_1.md`, refreshed API documentation, final security review, PROJECT_PROGRESS, this prompt; 1.0.0 version numbers prepared as one documented step (not applied, not tagged).

## Acceptance
All suites green and repeated (backend unit and integration three times, frontend Vitest and Playwright including cross-browser, AI service, mobile tests, real-API script), actionlint clean, leak scans clean, QA suite proved locally in read-only and write modes, dependency majors done with green tests or deferred with reasons, PR CI green.
