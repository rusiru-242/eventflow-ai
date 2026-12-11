<#
.SYNOPSIS
    Stores the JWT settings the EventFlow API needs for local development in its user-secrets.

.DESCRIPTION
    The API refuses to start without Jwt:Issuer, Jwt:Audience and a Jwt:SigningKey of at least 32 bytes.
    This script:
      - generates a random 64-byte signing key (base64) and stores it as Jwt:SigningKey, unless one is
        already stored (use -Rotate to replace it);
      - sets Jwt:Issuer and Jwt:Audience to local-development values if they are missing.

    The key is created in memory, sent to `dotnet user-secrets` as JSON on standard input (never as a
    command-line argument), and never printed or written to a file. User-secrets live in your user profile,
    outside the repository. Running the script again changes nothing (idempotent).

    Works in Windows PowerShell 5.1 and PowerShell 7, from any folder:
        powershell -ExecutionPolicy Bypass -File scripts/dev/set-dev-secrets.ps1
        pwsh scripts/dev/set-dev-secrets.ps1 -Rotate

.PARAMETER Rotate
    Replace an existing signing key. Every access token issued with the old key stops working; signed-in
    users get a new one from the refresh cookie on their next request (refresh tokens are not signed with it).
#>
[CmdletBinding()]
param(
    [switch]$Rotate,

    # Test-only: use a throwaway user-secrets id instead of the EventFlow.Api one.
    [Parameter(DontShow)][string]$TestUserSecretsId
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$ApiProjectDir = Join-Path $RepoRoot 'backend\src\EventFlow.Api'
$KeyBytes = 64
$MinKeyBytes = 32
$DevIssuer = 'eventflow-api-dev'
$DevAudience = 'eventflow-clients-dev'

function Get-UserSecretsTarget {
    if ($TestUserSecretsId) { return @('--id', $TestUserSecretsId) }
    return @('--project', [string]$ApiProjectDir)
}

function ConvertTo-ArgumentString([string[]]$Arguments) {
    $quoted = foreach ($a in $Arguments) {
        if ($a -eq '') { '""' }
        elseif ($a -notmatch '[\s"]') { $a }
        else { '"' + (($a -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1') + '"' }
    }
    $quoted -join ' '
}

# Starts a process whose redirected standard input does not begin with a UTF-8 byte-order mark.
# .NET creates the stdin writer with the console input encoding (PowerShell 7: StandardInputEncoding); when that is
# UTF-8 with a BOM, the BOM is written before our bytes and `dotnet user-secrets set` rejects the JSON.
function Start-ProcessWithoutBom([System.Diagnostics.ProcessStartInfo]$StartInfo) {
    $noBom = New-Object System.Text.UTF8Encoding($false)
    if ($StartInfo.PSObject.Properties['StandardInputEncoding']) {
        $StartInfo.StandardInputEncoding = $noBom
        return [System.Diagnostics.Process]::Start($StartInfo)
    }
    $saved = $null
    try { $saved = [Console]::InputEncoding; [Console]::InputEncoding = $noBom } catch { $saved = $null }
    try { return [System.Diagnostics.Process]::Start($StartInfo) }
    finally { if ($saved) { try { [Console]::InputEncoding = $saved } catch { } } }
}

# Runs `dotnet user-secrets ...`, optionally writing UTF-8 (no BOM) to its standard input.
function Invoke-UserSecrets([string[]]$Arguments, [string]$StdinText) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'dotnet'
    $psi.Arguments = ConvertTo-ArgumentString (@('user-secrets') + $Arguments + (Get-UserSecretsTarget))
    $psi.WorkingDirectory = [string]$RepoRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = Start-ProcessWithoutBom $psi
    try {
        $out = $p.StandardOutput.ReadToEndAsync()
        $err = $p.StandardError.ReadToEndAsync()
        if ($StdinText) {
            $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($StdinText)
            $p.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
            $p.StandardInput.BaseStream.Flush()
            [Array]::Clear($bytes, 0, $bytes.Length)
        }
        $p.StandardInput.Close()
        $p.WaitForExit()
        [pscustomobject]@{ ExitCode = $p.ExitCode; Output = $out.Result; Error = $err.Result }
    }
    finally { $p.Dispose() }
}

function ConvertTo-JsonText([string]$Value) {
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    foreach ($ch in $Value.ToCharArray()) {
        $code = [int]$ch
        if ($ch -eq '"') { [void]$sb.Append('\"') }
        elseif ($ch -eq '\') { [void]$sb.Append('\\') }
        elseif ($code -lt 0x20 -or $code -gt 0x7E) { [void]$sb.Append(('\u{0:x4}' -f $code)) }
        else { [void]$sb.Append($ch) }
    }
    [void]$sb.Append('"')
    $sb.ToString()
}

# Returns the stored values of the given keys only (the rest of the store is ignored and not kept).
function Get-StoredValues([string[]]$Keys) {
    $r = Invoke-UserSecrets @('list', '--json')
    if ($r.ExitCode -ne 0) {
        # Never echo the output: it may contain stored secrets.
        throw "Could not read the user-secrets store (dotnet user-secrets list exited with $($r.ExitCode))."
    }
    $values = @{}
    $m = [regex]::Match($r.Output, '(?s)//BEGIN\s*(.*?)\s*//END')
    if ($m.Success -and $m.Groups[1].Value.Trim()) {
        $json = $m.Groups[1].Value | ConvertFrom-Json
        foreach ($prop in $json.PSObject.Properties) {
            if ($Keys -contains $prop.Name) { $values[$prop.Name] = [string]$prop.Value }
        }
    }
    $r = $null
    return $values
}

function Get-KeyByteCount([string]$Key) {
    if ([string]::IsNullOrEmpty($Key)) { return 0 }
    return [System.Text.Encoding]::UTF8.GetByteCount($Key)
}

function New-SigningKey {
    $bytes = New-Object byte[] $KeyBytes
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    try { return [Convert]::ToBase64String($bytes) }
    finally { [Array]::Clear($bytes, 0, $bytes.Length) }
}

# ---------------------------------------------------------------------------------------------------------------
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK (dotnet) was not found on PATH.'
}

$target = if ($TestUserSecretsId) { "user-secrets id $TestUserSecretsId (test)" } else { 'EventFlow.Api user-secrets' }
Write-Host "EventFlow AI: JWT settings for local development ($target)" -ForegroundColor Cyan

$stored = Get-StoredValues @('Jwt:SigningKey', 'Jwt:Issuer', 'Jwt:Audience')
$updates = [ordered]@{}
$messages = New-Object System.Collections.Generic.List[string]

$existingKeyBytes = Get-KeyByteCount $stored['Jwt:SigningKey']
if ($existingKeyBytes -eq 0) {
    $updates['Jwt:SigningKey'] = New-SigningKey
    $messages.Add("Jwt:SigningKey  created ($KeyBytes random bytes, base64; not shown)")
}
elseif ($Rotate) {
    $updates['Jwt:SigningKey'] = New-SigningKey
    $messages.Add("Jwt:SigningKey  rotated ($KeyBytes random bytes, base64; not shown). Access tokens signed with the old key no longer work.")
}
elseif ($existingKeyBytes -lt $MinKeyBytes) {
    Write-Host "  ! Jwt:SigningKey is stored but shorter than $MinKeyBytes bytes; the API will refuse it." -ForegroundColor Yellow
    Write-Host '    Run again with -Rotate to replace it.' -ForegroundColor Yellow
    $messages.Add('Jwt:SigningKey  kept (too short: use -Rotate)')
}
else {
    $messages.Add('Jwt:SigningKey  already set; kept (use -Rotate to replace it)')
}

foreach ($pair in @(@('Jwt:Issuer', $DevIssuer), @('Jwt:Audience', $DevAudience))) {
    $name = $pair[0]
    if ([string]::IsNullOrWhiteSpace($stored[$name])) {
        $updates[$name] = $pair[1]
        $messages.Add("$name  set to '$($pair[1])'")
    }
    else {
        $messages.Add("$name  already set; kept")
    }
}
$stored = $null

if ($updates.Count -gt 0) {
    $json = '{' + ((@($updates.Keys) | ForEach-Object { (ConvertTo-JsonText $_) + ':' + (ConvertTo-JsonText $updates[$_]) }) -join ',') + '}'
    try {
        $r = Invoke-UserSecrets @('set') $json
    }
    finally {
        $json = $null
        $updates.Clear()
    }
    if ($r.ExitCode -ne 0) {
        throw "Could not write to the user-secrets store (dotnet user-secrets set exited with $($r.ExitCode))."
    }
}

foreach ($m in $messages) { Write-Host "  - $m" }
Write-Host 'Done. Start the API with: dotnet run --project backend/src/EventFlow.Api --launch-profile http' -ForegroundColor Green
