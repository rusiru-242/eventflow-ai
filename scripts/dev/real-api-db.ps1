<#
.SYNOPSIS
    Creates, removes or resets the THROWAWAY Postgres the real-API Playwright specs run against.

.DESCRIPTION
    The real-API specs (frontend/e2e/real-api-*.spec.ts) hold equipment, reserve venues and confirm bookings, so a second
    run on the same database meets the first run's holds. Reset gives every run a fresh, demo-seeded database:
      Up     docker run postgres:17 as the container named by -Name (default ef-realapi-verify) on -Port (default 55433),
             create the database, apply every migration and seed the demo data.
      Down   remove ONLY that container.
      Reset  Down, then Up.
    The connection string is written to $env:TEMP\eventflow-realapi\connection.txt (never printed) for you to export as
    ConnectionStrings__DefaultConnection when you start the API. It only ever points at localhost. It never touches Neon,
    user-secrets or .env. The demo password comes from -DemoPassword (or $env:REAL_API_PASSWORD); it is not stored.

        powershell -ExecutionPolicy Bypass -File scripts/dev/real-api-db.ps1 -Action Reset -DemoPassword <password>
#>
[CmdletBinding()]
param(
    [ValidateSet('Up', 'Down', 'Reset')] [string] $Action = 'Reset',
    [string] $Name = 'ef-realapi-verify',
    [int] $Port = 55433,
    [string] $DemoPassword = $env:REAL_API_PASSWORD
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$state = Join-Path $env:TEMP 'eventflow-realapi'

function Remove-Db {
    docker rm -f $Name 2>$null | Out-Null
    Write-Host "Removed container $Name (if it existed)."
}

function New-Db {
    if (-not $DemoPassword) { throw 'Give -DemoPassword or set REAL_API_PASSWORD (the demo users password).' }
    New-Item -ItemType Directory -Force $state | Out-Null
    $bytes = New-Object byte[] 18
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $pg = [Convert]::ToBase64String($bytes) -replace '[^A-Za-z0-9]', 'x'
    docker run -d --name $Name -e "POSTGRES_PASSWORD=$pg" -p "127.0.0.1:${Port}:5432" postgres:17 | Out-Null
    for ($i = 0; $i -lt 30; $i++) {
        docker exec $Name pg_isready -U postgres 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { break }
        Start-Sleep -Seconds 1
    }
    docker exec $Name psql -U postgres -c 'CREATE DATABASE eventflow' | Out-Null
    $conn = "Host=localhost;Port=$Port;Database=eventflow;Username=postgres;Password=$pg"
    Set-Content -Path (Join-Path $state 'connection.txt') -Value $conn -NoNewline
    $env:ConnectionStrings__DefaultConnection = $conn
    $env:ConnectionStrings__MigrationsConnection = $conn
    $env:Seed__DemoUserPassword = $DemoPassword
    Push-Location (Join-Path $root 'backend')
    try {
        dotnet ef database update --project src/EventFlow.Infrastructure --startup-project src/EventFlow.Infrastructure --configuration Release | Out-Null
        Push-Location src/EventFlow.Api
        try { dotnet bin/Release/net10.0/EventFlow.Api.dll seed --demo | Out-Null } finally { Pop-Location }
    } finally { Pop-Location }
    Write-Host "Fresh demo database ready on localhost:$Port (connection string in $state\connection.txt)."
}

switch ($Action) {
    'Down' { Remove-Db }
    'Up' { New-Db }
    'Reset' { Remove-Db; New-Db }
}
