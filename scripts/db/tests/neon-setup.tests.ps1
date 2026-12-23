<#
.SYNOPSIS
    Script-level tests for scripts/db/neon-setup.ps1 that need NO Neon and no real secrets: parameter validation, the production
    refusal paths and the selection of the user-secrets store. Run:  powershell -ExecutionPolicy Bypass -File scripts/db/tests/neon-setup.tests.ps1

.DESCRIPTION
    Every test starts the wizard as a child process in its test mode (-TestInputsFromEnvironment -AllowLocalTestHosts) with throwaway
    user-secrets stores (random ids, fake hosts and passwords, cleared at the end). The real development store is never written.
    The last test needs Docker (the wizard runs psql in a container) and is skipped when Docker is not running.
    Exit code 0 = all passed.
#>
$ErrorActionPreference = 'Stop'
$wizard = Join-Path $PSScriptRoot '..\neon-setup.ps1'
$ps = (Get-Process -Id $PID).Path
$apiDevId = '18dac172-d5ce-4b79-b323-f185b2a68002'
$run = [guid]::NewGuid().ToString('N').Substring(0, 8)
$devId = "eventflow-test-dev-$run"
$prodId = "eventflow-test-prod-$run"
$failures = New-Object System.Collections.Generic.List[string]
$passed = 0

function Invoke-Wizard([string[]]$Arguments, [hashtable]$Environment = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ps
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$wizard`"") + $Arguments) -join ' '
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    foreach ($k in $Environment.Keys) { $psi.EnvironmentVariables[$k] = [string]$Environment[$k] }
    $p = [System.Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit(240000)) { $p.Kill(); throw 'the wizard did not finish in 4 minutes' }
    @{ ExitCode = $p.ExitCode; Text = ($out.Result + "`n" + $err.Result) }
}

function Get-StoreKeys([string]$Id) {
    $o = & dotnet user-secrets list --id $Id 2>&1 | Out-String
    @([regex]::Matches($o, '(?m)^([^=\r\n]+?) = ') | ForEach-Object { $_.Groups[1].Value.Trim() })
}
function Set-Store([string]$Id, [string]$Key, [string]$Value) { $Value | Out-Null; & dotnet user-secrets set $Key $Value --id $Id | Out-Null }
function Clear-Store([string]$Id) { & dotnet user-secrets clear --id $Id 2>&1 | Out-Null }

function Test-Case([string]$Name, [scriptblock]$Body) {
    try { & $Body; $script:passed++; Write-Host "  ok   $Name" -ForegroundColor Green }
    catch { $script:failures.Add($Name); Write-Host "  FAIL $Name`n       $($_.Exception.Message)" -ForegroundColor Red }
}
function Assert([bool]$Condition, [string]$Message) { if (-not $Condition) { throw $Message } }

$testMode = @('-TestInputsFromEnvironment', '-AllowLocalTestHosts', '-TestSkipPreChecks')
$fakePw = [guid]::NewGuid().ToString('N')
function Urls([string]$HostName, [string]$Port = '5432') {
    @{ EVENTFLOW_TEST_DIRECT_URL = "postgresql://neondb_owner:$fakePw@$HostName`:$Port/eventflow"
       EVENTFLOW_TEST_POOLED_URL = "postgresql://neondb_owner:$fakePw@$HostName`:$Port/eventflow" }
}

try {
    Clear-Store $devId; Clear-Store $prodId
    Write-Host "neon-setup.ps1 tests (throwaway stores $devId, $prodId)"

    Test-Case '-Production without -SecretsId is refused before anything is asked' {
        $r = Invoke-Wizard (@('-Production') + $testMode)
        Assert ($r.ExitCode -ne 0) 'expected a failure'
        Assert ($r.Text -match 'requires -SecretsId') "message missing: $($r.Text)"
        Assert ($r.Text -notmatch 'Asking for your Neon') 'it must stop before asking for URLs'
    }

    Test-Case '-Production with the development project store id is refused' {
        $r = Invoke-Wizard @('-Production', '-SecretsId', $apiDevId)
        Assert ($r.ExitCode -ne 0 -and $r.Text -match 'must not be the development store') "unexpected: $($r.Text)"
    }

    Test-Case '-Production with the id of the store acting as development store is refused' {
        $r = Invoke-Wizard (@('-Production', '-SecretsId', $devId, '-TestDevSecretsId', $devId) + $testMode)
        Assert ($r.ExitCode -ne 0 -and $r.Text -match 'must not be the development store') "unexpected: $($r.Text)"
    }

    Test-Case 'a production host that equals the host in the development store is refused; nothing is written' {
        Set-Store $devId 'ConnectionStrings:DefaultConnection' "Host=ep-cool-dev-123-pooler.eu-central-1.aws.neon.tech;Database=eventflow;Username=eventflow_app;Password=$fakePw"
        $before = (Get-StoreKeys $devId) -join ','
        $r = Invoke-Wizard (@('-Production', '-SecretsId', $prodId, '-TestDevSecretsId', $devId) + $testMode) ((Urls 'ep-cool-dev-123.eu-central-1.aws.neon.tech') + @{ EVENTFLOW_TEST_CONFIRM = 'production' })
        Assert ($r.ExitCode -ne 0 -and $r.Text -match 'same Neon endpoint') "unexpected: $($r.Text)"
        Assert ((Get-StoreKeys $prodId).Count -eq 0) 'the production store must stay empty'
        Assert (((Get-StoreKeys $devId) -join ',') -eq $before) 'the development store must be unchanged'
        Assert ($r.Text -notmatch [regex]::Escape($fakePw)) 'a password was printed'
    }

    Test-Case 'anything but the word production (even y) stops the wizard; nothing is written' {
        foreach ($answer in @('y', 'yes', 'Production', 'prod')) {
            $r = Invoke-Wizard (@('-Production', '-SecretsId', $prodId, '-TestDevSecretsId', $devId) + $testMode) ((Urls 'ep-prod-branch-9.eu-central-1.aws.neon.tech') + @{ EVENTFLOW_TEST_CONFIRM = $answer })
            Assert ($r.ExitCode -ne 0 -and $r.Text -match 'did not type the word production') "answer '$answer': $($r.Text)"
            Assert ((Get-StoreKeys $prodId).Count -eq 0) "answer '$answer' wrote to the production store"
        }
    }

    Test-Case '-VerifyOnly names the chosen store and reads nothing from the development store' {
        $r = Invoke-Wizard (@('-VerifyOnly', '-SecretsId', $prodId, '-Production') + $testMode)
        Assert ($r.ExitCode -ne 0 -and $r.Text -match "store '$prodId'") "unexpected: $($r.Text)"
    }

    $docker = $null -ne (Get-Command docker -ErrorAction SilentlyContinue)
    if ($docker) {
        $saved = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        & docker info 2>&1 | Out-Null; $docker = ($LASTEXITCODE -eq 0)
        $ErrorActionPreference = $saved
    }
    if ($docker) {
        Test-Case 'the word production is accepted; secrets go to the chosen store (old -TestUserSecretsId alias) and never to the development store' {
            $devBefore = (Get-StoreKeys $devId) -join ','
            # 127.0.0.1:1 refuses connections at once: the wizard saves the owner connection string (step 3) and fails at step 4.
            $r = Invoke-Wizard (@('-Production', '-TestUserSecretsId', $prodId, '-TestDevSecretsId', $devId, '-TestSkipPreChecks', '-TestInputsFromEnvironment', '-AllowLocalTestHosts', '-SslMode', 'Disable') ) ((Urls '127.0.0.1' '1') + @{ EVENTFLOW_TEST_CONFIRM = 'production' })
            Assert ($r.Text -match 'Confirmed: production branch') "not confirmed: $($r.Text)"
            Assert ((Get-StoreKeys $prodId) -contains 'ConnectionStrings:MigrationsConnection') 'the owner string must be in the production store'
            Assert (((Get-StoreKeys $devId) -join ',') -eq $devBefore) 'the development store must be unchanged'
            Assert ($r.Text -notmatch [regex]::Escape($fakePw)) 'a password was printed'
            Assert ($r.Text -match '-SecretsId' -and $r.Text -match '-Production') 'the resume command must keep -SecretsId and -Production'
        }
    }
    else { Write-Host '  skip the store-selection test with a reachable-host step: Docker is not running' -ForegroundColor Yellow }
}
finally {
    Clear-Store $devId; Clear-Store $prodId
}

Write-Host ''
if ($failures.Count -eq 0) { Write-Host "All $passed tests passed." -ForegroundColor Green; exit 0 }
Write-Host "$($failures.Count) failed: $($failures -join '; ')" -ForegroundColor Red; exit 1
