# Grants eventflow_app its privileges. Run as the owner after EVERY migration (idempotent).
#   $env:EVENTFLOW_MIGRATIONS_URL must hold the OWNER connection URL (direct endpoint) for this session.
#   ./scripts/db/db-grant.ps1
[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot 'DbCommon.ps1')

Invoke-PsqlFile -SqlFile 'grant-app-privileges.sql'
Write-Host 'Privileges granted to eventflow_app.' -ForegroundColor Green
