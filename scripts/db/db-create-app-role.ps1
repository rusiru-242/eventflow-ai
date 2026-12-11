# Creates (or rotates the password of) the runtime role eventflow_app. Run once per database/Neon branch.
#   $env:EVENTFLOW_MIGRATIONS_URL must hold the OWNER connection URL (direct endpoint) for this session.
#
#   ./scripts/db/db-create-app-role.ps1                     # prompts for the password twice (hidden input)
#   ./scripts/db/db-create-app-role.ps1 -GeneratePassword   # generates a strong password and shows it ONCE
#
# If $env:EVENTFLOW_APP_DB_PASSWORD is already set in this session, it is used and nothing is prompted.
[CmdletBinding()]
param([switch]$GeneratePassword)

. (Join-Path $PSScriptRoot 'DbCommon.ps1')

Assert-OwnerUrl
$setHere = $false
try {
    if ([string]::IsNullOrEmpty($env:EVENTFLOW_APP_DB_PASSWORD)) {
        if ($GeneratePassword) {
            $plain = New-StrongPassword
            Write-Host ''
            Write-Host 'Generated password for eventflow_app (shown ONCE - store it now in your password manager,' -ForegroundColor Yellow
            Write-Host 'then put the pooled connection string in user-secrets as ConnectionStrings:DefaultConnection):' -ForegroundColor Yellow
            Write-Host "  $plain"
            Write-Host ''
            [void](Read-Host 'Press Enter once it is stored safely')
            Clear-Host
        }
        else {
            $first = Read-Host 'New password for eventflow_app' -AsSecureString
            $second = Read-Host 'Repeat the password' -AsSecureString
            $plain = ConvertFrom-SecureStringPlain $first
            if ($plain -ne (ConvertFrom-SecureStringPlain $second)) { throw 'The passwords do not match. Nothing was changed.' }
            if ($plain.Length -lt 16) { throw 'Use at least 16 characters (Neon rejects weak passwords). Nothing was changed.' }
        }
        $env:EVENTFLOW_APP_DB_PASSWORD = $plain
        $plain = $null
        $setHere = $true
    }

    Invoke-PsqlFile -SqlFile 'create-app-role.sql' -PassEnv @('EVENTFLOW_APP_DB_PASSWORD')
}
finally {
    if ($setHere) { Remove-Item Env:EVENTFLOW_APP_DB_PASSWORD -ErrorAction SilentlyContinue }
}
