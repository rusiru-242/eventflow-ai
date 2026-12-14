# Start the local EventFlow stack.
#   ./scripts/dev-up.ps1           -> API + AI service in Docker (docker compose)
#   ./scripts/dev-up.ps1 -Native   -> API, AI service and web app in separate windows, without Docker
[CmdletBinding()]
param([switch]$Native)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $root

if (-not $Native) {
    docker compose up --build -d
    if ($LASTEXITCODE -ne 0) { throw 'docker compose up failed' }
    Write-Host ''
    Write-Host 'API:        http://localhost:5000  (swagger: /swagger, health: /health)'
    Write-Host 'AI service: http://localhost:8000/health/ready'
    Write-Host 'Web:        cd frontend; npm run dev   -> http://localhost:5173'
    Write-Host 'Stop:       docker compose down'
    return
}

$uvicorn = Join-Path $root 'ai-service\.venv\Scripts\uvicorn.exe'
if (-not (Test-Path $uvicorn)) { throw 'ai-service\.venv not found - see ai-service\README.md' }
if (-not $env:VITE_API_BASE_URL) { $env:VITE_API_BASE_URL = 'http://localhost:5000' }

Start-Process powershell -ArgumentList '-NoExit', '-Command', "dotnet run --project '$root\backend\src\EventFlow.Api' --launch-profile http"
Start-Process powershell -WorkingDirectory "$root\ai-service" -ArgumentList '-NoExit', '-Command', "& '$uvicorn' app.main:app --port 8000 --reload"
Start-Process powershell -WorkingDirectory "$root\frontend" -ArgumentList '-NoExit', '-Command', 'npm run dev'

Write-Host 'API http://localhost:5000 | AI http://localhost:8000 | Web http://localhost:5173 (close the windows to stop)'
