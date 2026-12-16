<#
.SYNOPSIS
    Starts the AI service for local development with the service secret of the API's user-secrets.

.DESCRIPTION
    Reads AiService:SharedSecret from the EventFlow.Api user-secrets (create it with set-dev-secrets.ps1), passes it to
    the service as the SERVICE_SHARED_SECRET environment variable of this process only, and runs uvicorn from
    ai-service/.venv. The secret is never printed or written to a file. The model is the built-in Fake one unless
    -Provider gemini is given.

    With -Provider gemini it also reads Gemini:ApiKey (stored by set-gemini-key.ps1) and exports GOOGLE_API_KEY,
    AI_PROVIDER, GEMINI_MODEL, AI_PROVIDER_TIER and AI_ALLOW_UNPAID_TIER_DATA for this process only. There is no
    default model name: -Model is required. The free tier (the default) is for demo data only, and the service
    refuses to start unless you also pass -AllowUnpaidTierData.

        powershell -ExecutionPolicy Bypass -File scripts/dev/run-ai-service.ps1
        powershell -ExecutionPolicy Bypass -File scripts/dev/run-ai-service.ps1 -Provider gemini -Model <name> -AllowUnpaidTierData
#>
[CmdletBinding()]
param(
    [int]$Port = 8000,
    [string]$BackendBaseUrl = 'http://localhost:5000',
    [ValidateSet('fake', 'gemini')][string]$Provider = 'fake',
    # The model name comes from you (see the AI Studio model list); nothing here is a default.
    [string]$Model,
    [ValidateSet('free', 'paid')][string]$Tier = 'free',
    # Free-tier prompts may be used by the provider to improve its products: allow it for demo data only.
    [switch]$AllowUnpaidTierData
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$ServiceDir = Join-Path $RepoRoot 'ai-service'
$Python = Join-Path $ServiceDir '.venv\Scripts\python.exe'
if (-not (Test-Path $Python)) { $Python = Join-Path $ServiceDir '.venv/bin/python' }
if (-not (Test-Path $Python)) { throw "No virtual environment in ai-service/.venv. See ai-service/README.md." }
if ($Provider -eq 'gemini' -and [string]::IsNullOrWhiteSpace($Model)) {
    throw 'Pass -Model <name>: there is no default model name. Pick one in Google AI Studio.'
}

# Only the needed values are kept; the listing is never printed (it contains secrets).
$listing = & dotnet user-secrets list --json --project (Join-Path $RepoRoot 'backend\src\EventFlow.Api')
if ($LASTEXITCODE -ne 0) { throw 'Could not read the user-secrets store.' }
$match = [regex]::Match(($listing -join "`n"), '(?s)//BEGIN\s*(.*?)\s*//END')
$secret = $null
$geminiKey = $null
if ($match.Success -and $match.Groups[1].Value.Trim()) {
    $properties = ($match.Groups[1].Value | ConvertFrom-Json).PSObject.Properties
    $shared = $properties['AiService:SharedSecret']
    if ($shared) { $secret = [string]$shared.Value }
    $gemini = $properties['Gemini:ApiKey']
    if ($gemini) { $geminiKey = [string]$gemini.Value }
}
$listing = $null
$match = $null
if (-not $secret) { throw 'AiService:SharedSecret is not set. Run scripts/dev/set-dev-secrets.ps1 first.' }
if ($Provider -eq 'gemini' -and -not $geminiKey) { throw 'Gemini:ApiKey is not set. Run scripts/dev/set-gemini-key.ps1 first.' }

$names = 'SERVICE_SHARED_SECRET', 'BACKEND_BASE_URL', 'GOOGLE_API_KEY', 'AI_PROVIDER', 'GEMINI_MODEL',
    'AI_PROVIDER_TIER', 'AI_ALLOW_UNPAID_TIER_DATA', 'ENVIRONMENT'
$previous = @{}
foreach ($n in $names) { $previous[$n] = [Environment]::GetEnvironmentVariable($n) }
try {
    $env:SERVICE_SHARED_SECRET = $secret
    $env:BACKEND_BASE_URL = $BackendBaseUrl
    $env:ENVIRONMENT = 'Development'
    $env:AI_PROVIDER = $Provider
    $env:AI_PROVIDER_TIER = $Tier
    $env:AI_ALLOW_UNPAID_TIER_DATA = if ($AllowUnpaidTierData) { 'true' } else { 'false' }
    if ($Provider -eq 'gemini') {
        $env:GOOGLE_API_KEY = $geminiKey
        $env:GEMINI_MODEL = $Model
    }
    $secret = $null
    $geminiKey = $null
    Push-Location $ServiceDir
    try { & $Python -m uvicorn app.main:app --host 127.0.0.1 --port $Port }
    finally { Pop-Location }
}
finally {
    foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $previous[$n]) }
}
