<#
.SYNOPSIS
    Stores your Google AI Studio (Gemini) API key in the EventFlow.Api user-secrets. Run by you, never by Claude Code.

.DESCRIPTION
    Asks for the key with a hidden prompt (Read-Host -AsSecureString), then sends it to `dotnet user-secrets` as JSON
    on standard input, so it never appears on a command line, in a file or on the screen. It only writes to the
    user-secrets store that set-dev-secrets.ps1 already created (it stops if that store is empty). Nothing is
    printed except whether the key is stored.

    -Remove deletes the key from the store.

        powershell -ExecutionPolicy Bypass -File scripts/dev/set-gemini-key.ps1
        powershell -ExecutionPolicy Bypass -File scripts/dev/set-gemini-key.ps1 -Remove

    The model name is not stored here and has no default: pass it to run-ai-service.ps1 with -Model.
#>
[CmdletBinding()]
param(
    [switch]$Remove,
    # Test-only: use a throwaway user-secrets id instead of the EventFlow.Api one.
    [Parameter(DontShow)][string]$TestUserSecretsId
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$ApiProjectDir = Join-Path $RepoRoot 'backend\src\EventFlow.Api'
$KeyName = 'Gemini:ApiKey'

function Get-Target {
    if ($TestUserSecretsId) { return @('--id', $TestUserSecretsId) }
    return @('--project', [string]$ApiProjectDir)
}

# Runs `dotnet user-secrets`, optionally writing UTF-8 (no BOM) to its standard input. Output is returned, not printed.
function Invoke-UserSecrets([string[]]$Arguments, [string]$StdinText) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'dotnet'
    $all = @('user-secrets') + $Arguments + (Get-Target)
    $psi.Arguments = ($all | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.WorkingDirectory = [string]$RepoRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $noBom = New-Object System.Text.UTF8Encoding($false)
    if ($psi.PSObject.Properties['StandardInputEncoding']) { $psi.StandardInputEncoding = $noBom }
    $p = [System.Diagnostics.Process]::Start($psi)
    try {
        $out = $p.StandardOutput.ReadToEndAsync()
        $err = $p.StandardError.ReadToEndAsync()
        if ($StdinText) {
            $bytes = $noBom.GetBytes($StdinText)
            $p.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
            $p.StandardInput.BaseStream.Flush()
            [Array]::Clear($bytes, 0, $bytes.Length)
        }
        $p.StandardInput.Close()
        $p.WaitForExit()
        [pscustomobject]@{ ExitCode = $p.ExitCode; Output = $out.Result }
    }
    finally { $p.Dispose() }
}

function Get-StoreKeys {
    $r = Invoke-UserSecrets @('list', '--json')
    if ($r.ExitCode -ne 0) { throw 'Could not read the user-secrets store.' }
    $m = [regex]::Match($r.Output, '(?s)//BEGIN\s*(.*?)\s*//END')
    if (-not ($m.Success -and $m.Groups[1].Value.Trim())) { return @() }
    # Only the names are kept; the values are dropped at once.
    return @(($m.Groups[1].Value | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $_.Name })
}

$keys = Get-StoreKeys
if ($keys.Count -eq 0) { throw 'The EventFlow.Api user-secrets store is empty. Run scripts/dev/set-dev-secrets.ps1 first.' }

if ($Remove) {
    if ($keys -contains $KeyName) {
        $r = Invoke-UserSecrets @('remove', $KeyName)
        if ($r.ExitCode -ne 0) { throw 'Could not remove the key.' }
    }
    Write-Host 'The Gemini API key is not stored.'
    return
}

$secure = Read-Host -Prompt 'Paste your Google AI Studio API key (input is hidden)' -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    if ([string]::IsNullOrWhiteSpace($plain) -or $plain.Trim().Length -lt 20 -or $plain.Trim() -match '\s') {
        throw 'That does not look like an API key (empty, very short or containing spaces). Nothing was stored.'
    }
    $json = ConvertTo-Json -InputObject @{ $KeyName = $plain.Trim() } -Compress
    $r = Invoke-UserSecrets @('set') $json
    $json = $null
    if ($r.ExitCode -ne 0) { throw 'dotnet user-secrets could not store the key.' }
}
finally {
    $plain = $null
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    $secure.Dispose()
}
Write-Host 'The Gemini API key is stored in the EventFlow.Api user-secrets.'
Write-Host 'Start the AI service with scripts/dev/run-ai-service.ps1 -Provider gemini -Model <model name from AI Studio> -AllowUnpaidTierData'
