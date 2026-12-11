# Shared helpers for scripts/db/*.ps1. Dot-source it; do not run it directly.
#
# Secrets policy: connection strings and passwords come ONLY from environment variables of the current
# PowerShell session or from Read-Host -AsSecureString. They are passed to Docker as `-e NAME` (Docker copies the
# value from this process's environment), so they never appear on a command line, in console output or on disk.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:SqlDir = Join-Path $script:RepoRoot 'scripts\sql'
$script:PsqlImage = 'postgres:17'

function Assert-OwnerUrl {
    if ([string]::IsNullOrWhiteSpace($env:EVENTFLOW_MIGRATIONS_URL)) {
        throw @'
EVENTFLOW_MIGRATIONS_URL is not set. Set it for this PowerShell session only (owner role, DIRECT endpoint), e.g.:
  $s = Read-Host 'Owner URL (postgresql://...)' -AsSecureString
  $env:EVENTFLOW_MIGRATIONS_URL = [Net.NetworkCredential]::new('', $s).Password; Remove-Variable s
See docs/NEON_SETUP.md.
'@
    }
}

function Assert-Docker {
    docker info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Docker is not running. Start Docker Desktop and try again.' }
}

# Runs a file from scripts/sql with psql from the postgres:17 image, as the owner role.
# -PassEnv lists extra environment variable NAMES to forward (values are never on the command line).
function Invoke-PsqlFile {
    param(
        [Parameter(Mandatory)][string]$SqlFile,
        [string[]]$PassEnv = @()
    )
    Assert-OwnerUrl
    Assert-Docker

    # No '-i': psql reads the mounted file, not stdin. Attaching the console's input made Docker echo stray
    # terminal replies (such as '1q') into the output.
    $dockerArgs = @('run', '--rm', '-e', 'EVENTFLOW_MIGRATIONS_URL')
    foreach ($name in $PassEnv) { $dockerArgs += @('-e', $name) }
    $dockerArgs += @(
        '-v', "$($script:SqlDir):/sql:ro",
        $script:PsqlImage,
        # No embedded quotes (Windows PowerShell 5.1 mangles them). The URL is percent-encoded and has no spaces;
        # `set -f` turns off globbing so characters such as '?' are passed through literally.
        'sh', '-c', ('set -f; exec psql -X -q -v ON_ERROR_STOP=1 -d $EVENTFLOW_MIGRATIONS_URL -f /sql/' + $SqlFile))

    Write-Host "Running scripts/sql/$SqlFile with psql ($($script:PsqlImage))..."
    & docker @dockerArgs
    if ($LASTEXITCODE -ne 0) { throw "psql failed with exit code $LASTEXITCODE (scripts/sql/$SqlFile)." }
}

# Converts a SecureString to plain text for the shortest possible time.
function ConvertFrom-SecureStringPlain([Security.SecureString]$Secure) {
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

# Generates a strong random password in memory (used by db-create-app-role.ps1 and neon-setup.ps1).
function New-StrongPassword([int]$Length = 40) {
    # Letters and digits only, so the password needs no escaping in connection strings or URLs (~238 bits).
    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'.ToCharArray()
    $limit = 256 - (256 % $alphabet.Length)   # rejection sampling: no modulo bias
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $buffer = New-Object byte[] 1
    $chars = New-Object System.Collections.Generic.List[char]
    try {
        while ($chars.Count -lt $Length) {
            $rng.GetBytes($buffer)
            if ($buffer[0] -lt $limit) { $chars.Add($alphabet[$buffer[0] % $alphabet.Length]) }
        }
    }
    finally { $rng.Dispose() }
    -join $chars
}
