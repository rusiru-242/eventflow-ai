# Seeds reference data (and, in Development only, demo data). Idempotent.
# Uses ConnectionStrings:MigrationsConnection (owner role) from user-secrets or the environment variable
# ConnectionStrings__MigrationsConnection, unless -ConnectionName says otherwise. Nothing secret is printed.
#
#   ./scripts/db/db-seed.ps1                       # reference data
#   ./scripts/db/db-seed.ps1 -Demo                 # + demo data; requires $env:ASPNETCORE_ENVIRONMENT = 'Development'
#                                                  #   and Seed:DemoUserPassword in user-secrets
#   ./scripts/db/db-seed.ps1 -ConnectionName X     # use ConnectionStrings:X
#
# The environment is taken from $env:ASPNETCORE_ENVIRONMENT (default: Production). The launch profile is not used,
# so demo data is only seeded when you say explicitly that this is a Development database.
[CmdletBinding()]
param(
    [switch]$Demo,
    [string]$ConnectionName = 'MigrationsConnection'
)

. (Join-Path $PSScriptRoot 'DbCommon.ps1')

$seedArgs = @('seed', '--connection-name', $ConnectionName)
if ($Demo) { $seedArgs += '--demo' }

Push-Location (Join-Path $script:RepoRoot 'backend')
try {
    dotnet run --project src/EventFlow.Api --no-launch-profile -- @seedArgs
    if ($LASTEXITCODE -ne 0) { throw "Seeding failed with exit code $LASTEXITCODE." }
}
finally { Pop-Location }
