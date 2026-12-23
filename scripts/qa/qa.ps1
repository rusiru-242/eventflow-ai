# QA suite for a deployed (or locally simulated) EventFlow host. See docs/QA_STAGING.md.
#   .\scripts\qa\qa.ps1 users-create | run | cleanup | users-disable
# Environment: QA_BASE_URL, QA_ALLOWED_HOSTS; for users-*/cleanup also ConnectionStrings__MigrationsConnection (this shell only) and QA_DB_HOST.
# Optional: QA_ALLOW_WRITES=1, QA_CREDENTIALS_FILE, QA_REPORT_DIR, QA_API_DLL.
param([Parameter(Mandatory)][ValidateSet('users-create', 'users-disable', 'run', 'cleanup')][string]$Command)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
function Need([string]$name) { if (-not [Environment]::GetEnvironmentVariable($name)) { throw "$name is required (see docs/QA_STAGING.md)" } }
$dll = if ($env:QA_API_DLL) { $env:QA_API_DLL } else { Join-Path $root 'backend\src\EventFlow.Api\bin\Release\net10.0\EventFlow.Api.dll' }
function Invoke-Cli([string]$verb) {
  Need 'ConnectionStrings__MigrationsConnection'; Need 'QA_DB_HOST'
  if (-not (Test-Path $dll)) { Push-Location (Join-Path $root 'backend'); dotnet build src/EventFlow.Api -c Release | Out-Null; Pop-Location }
  $a = @($dll, 'qa-users', $verb, '--confirm-host', $env:QA_DB_HOST)
  if ($env:QA_CREDENTIALS_FILE) { $a += @('--file', $env:QA_CREDENTIALS_FILE) }
  dotnet @a
  if ($LASTEXITCODE -ne 0) { throw "qa-users $verb failed ($LASTEXITCODE)" }
}
function Invoke-Suite([string[]]$projects) {
  Push-Location (Join-Path $root 'frontend')
  try { node node_modules/@playwright/test/cli.js test -c playwright.qa.config.ts @($projects | ForEach-Object { "--project=$_" }) } finally { Pop-Location }
}
switch ($Command) {
  'users-create' { Invoke-Cli 'create' }
  'users-disable' { Invoke-Cli 'disable' }
  'run' { Need 'QA_BASE_URL'; Need 'QA_ALLOWED_HOSTS'; Invoke-Suite @('qa-smoke', 'qa-flows') }
  'cleanup' { Need 'QA_BASE_URL'; Need 'QA_ALLOWED_HOSTS'; Need 'QA_ALLOW_WRITES'; Invoke-Suite @('qa-cleanup'); Invoke-Cli 'disable' }
}
