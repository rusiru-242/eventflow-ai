# Run every build, lint and test in the monorepo. Stops on the first failure.
#   ./scripts/check.ps1 [-Targets backend,frontend,mobile,ai]   (default: all)
[CmdletBinding()]
param(
    [ValidateSet('backend', 'frontend', 'mobile', 'ai')]
    [string[]]$Targets = @('backend', 'frontend', 'mobile', 'ai')
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')

function Invoke-CheckStep([string]$Name, [string]$Dir, [scriptblock[]]$Commands) {
    Write-Host ''
    Write-Host "==> $Name" -ForegroundColor Cyan
    Push-Location (Join-Path $root $Dir)
    try {
        foreach ($cmd in $Commands) {
            Write-Host "  > $cmd"
            & $cmd
            if ($LASTEXITCODE -ne 0) { throw "FAILED ($LASTEXITCODE): $cmd" }
        }
    }
    finally { Pop-Location }
}

foreach ($t in $Targets) {
    switch ($t) {
        'backend' {
            Invoke-CheckStep 'backend: build + test' 'backend' @(
                { dotnet build -c Release },
                { dotnet test -c Release --no-build })
        }
        'frontend' {
            Invoke-CheckStep 'frontend: install + lint + test + build' 'frontend' @(
                { npm ci }, { npm run lint }, { npm test }, { npm run build })
        }
        'mobile' {
            Invoke-CheckStep 'mobile: pub get + analyze + test' 'mobile' @(
                { flutter pub get },
                { dart format --output=none --set-exit-if-changed lib test integration_test test_driver },
                { flutter analyze }, { flutter test })
        }
        'ai' {
            $script:bin = Join-Path $root 'ai-service\.venv\Scripts'
            if (-not (Test-Path $script:bin)) { throw 'ai-service\.venv not found - see ai-service\README.md' }
            Invoke-CheckStep 'ai-service: ruff + mypy + pytest' 'ai-service' @(
                { & "$script:bin\ruff.exe" check . },
                { & "$script:bin\ruff.exe" format --check . },
                { & "$script:bin\mypy.exe" app },
                { & "$script:bin\pytest.exe" })
        }
    }
}

Write-Host ''
Write-Host 'All checks passed.' -ForegroundColor Green
