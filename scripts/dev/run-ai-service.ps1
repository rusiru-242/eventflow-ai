<#
.SYNOPSIS
    Starts the AI service for local development with the service secret of the API's user-secrets.

.DESCRIPTION
    Reads AiService:SharedSecret from the EventFlow.Api user-secrets (create it with set-dev-secrets.ps1), passes it to
    the service as the SERVICE_SHARED_SECRET environment variable of this process only, and runs uvicorn from
    ai-service/.venv. The secret is never printed or written to a file. The model is the built-in Fake one unless
    AI_PROVIDER is set.

        powershell -ExecutionPolicy Bypass -File scripts/dev/run-ai-service.ps1
#>
[CmdletBinding()]
param(
    [int]$Port = 8000,
    [string]$BackendBaseUrl = 'http://localhost:5000'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$ServiceDir = Join-Path $RepoRoot 'ai-service'
$Python = Join-Path $ServiceDir '.venv\Scripts\python.exe'
if (-not (Test-Path $Python)) { $Python = Join-Path $ServiceDir '.venv/bin/python' }
if (-not (Test-Path $Python)) { throw "No virtual environment in ai-service/.venv. See ai-service/README.md." }

# Only the one value is kept; the listing is never printed (it contains secrets).
$listing = & dotnet user-secrets list --json --project (Join-Path $RepoRoot 'backend\src\EventFlow.Api')
if ($LASTEXITCODE -ne 0) { throw 'Could not read the user-secrets store.' }
$match = [regex]::Match(($listing -join "`n"), '(?s)//BEGIN\s*(.*?)\s*//END')
$secret = $null
if ($match.Success -and $match.Groups[1].Value.Trim()) {
    $property = ($match.Groups[1].Value | ConvertFrom-Json).PSObject.Properties['AiService:SharedSecret']
    if ($property) { $secret = [string]$property.Value }
}
$listing = $null
$match = $null
if (-not $secret) { throw 'AiService:SharedSecret is not set. Run scripts/dev/set-dev-secrets.ps1 first.' }

$previous = @{ SERVICE_SHARED_SECRET = $env:SERVICE_SHARED_SECRET; BACKEND_BASE_URL = $env:BACKEND_BASE_URL }
try {
    $env:SERVICE_SHARED_SECRET = $secret
    $env:BACKEND_BASE_URL = $BackendBaseUrl
    $secret = $null
    Push-Location $ServiceDir
    try { & $Python -m uvicorn app.main:app --host 127.0.0.1 --port $Port }
    finally { Pop-Location }
}
finally {
    $env:SERVICE_SHARED_SECRET = $previous.SERVICE_SHARED_SECRET
    $env:BACKEND_BASE_URL = $previous.BACKEND_BASE_URL
}
