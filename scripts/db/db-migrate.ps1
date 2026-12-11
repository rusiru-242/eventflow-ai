# Applies EF Core migrations with the OWNER role.
# The connection string is ConnectionStrings:MigrationsConnection, read by the EF design-time factory from
# user-secrets (EventFlow.Api) or from the environment variable ConnectionStrings__MigrationsConnection.
# It is never passed on the command line or printed.
#
#   ./scripts/db/db-migrate.ps1                 # apply all pending migrations
#   ./scripts/db/db-migrate.ps1 -List           # list migrations and whether they are applied
#   ./scripts/db/db-migrate.ps1 -Target <Name>  # migrate up or down to a specific migration
#
# Afterwards run ./scripts/db/db-grant.ps1 (every time).
[CmdletBinding()]
param(
    [switch]$List,
    [string]$Target
)

. (Join-Path $PSScriptRoot 'DbCommon.ps1')

$backend = Join-Path $script:RepoRoot 'backend'
$efArgs = @('--project', 'src/EventFlow.Infrastructure', '--startup-project', 'src/EventFlow.Infrastructure')

Push-Location $backend
try {
    dotnet tool restore | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed.' }

    if ($List) {
        dotnet ef migrations list @efArgs
    }
    elseif ($Target) {
        dotnet ef database update $Target @efArgs
    }
    else {
        dotnet ef database update @efArgs
    }
    if ($LASTEXITCODE -ne 0) { throw "dotnet ef failed with exit code $LASTEXITCODE." }

    if (-not $List) {
        Write-Host 'Migrations applied. Now run ./scripts/db/db-grant.ps1' -ForegroundColor Green
    }
}
finally { Pop-Location }
