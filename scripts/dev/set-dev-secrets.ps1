<#
.SYNOPSIS
    Stores the signing keys and JWT settings the EventFlow API needs for local development in its user-secrets.

.DESCRIPTION
    The API refuses to start without Jwt:Issuer, Jwt:Audience, a Jwt:SigningKey of at least 32 bytes and a
    Qr:SigningKey (ticket QR codes) of at least 32 bytes. AI planning runs also need AiService:SharedSecret,
    which signs the tokens between the API and the AI service. This script:
      - generates a random 64-byte key (base64) for Jwt:SigningKey, Qr:SigningKey and AiService:SharedSecret,
        unless one is already stored (use -Rotate to replace them, -Only to pick one);
      - sets Jwt:Issuer and Jwt:Audience to local-development values if they are missing.

    The key is created in memory, sent to `dotnet user-secrets` as JSON on standard input (never as a
    command-line argument), and never printed or written to a file. User-secrets live in your user profile,
    outside the repository. Running the script again changes nothing (idempotent).

    Works in Windows PowerShell 5.1 and PowerShell 7, from any folder:
        powershell -ExecutionPolicy Bypass -File scripts/dev/set-dev-secrets.ps1
        pwsh scripts/dev/set-dev-secrets.ps1 -Rotate

.PARAMETER Rotate
    Replace the existing signing keys (all, or the one named by -Only).
    Jwt: every access token issued with the old key stops working; signed-in users get a new one from the
    refresh cookie on their next request (refresh tokens are not signed with it).
    Qr: every ticket QR code shown so far stops scanning; attendees fetch a new one from GET /tickets/{id}/qr.
    Ai: restart the API and the AI service together (scripts/dev/run-ai-service.ps1 reads the new value).

.PARAMETER Only
    With -Rotate: rotate only the Jwt, Qr or Ai key. Missing keys are always created.
#>
[CmdletBinding()]
param(
    [switch]$Rotate,

    [ValidateSet('All', 'Jwt', 'Qr', 'Ai')][string]$Only = 'All',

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
Write-Host "EventFlow AI: signing keys and JWT settings for local development ($target)" -ForegroundColor Cyan

$keyNames = [ordered]@{ 'Jwt' = 'Jwt:SigningKey'; 'Qr' = 'Qr:SigningKey'; 'Ai' = 'AiService:SharedSecret' }
$stored = Get-StoredValues @('Jwt:SigningKey', 'Jwt:Issuer', 'Jwt:Audience', 'Qr:SigningKey', 'AiService:SharedSecret')
$updates = [ordered]@{}
$messages = New-Object System.Collections.Generic.List[string]

$keyNotes = @{
    'Jwt' = 'Access tokens signed with the old key no longer work.'
    'Qr'  = 'Ticket QR codes issued with the old key no longer scan.'
    'Ai'  = 'Restart the API and the AI service.'
}
foreach ($kind in @($keyNames.Keys)) {
    $name = $keyNames[$kind]
    $existingKeyBytes = Get-KeyByteCount $stored[$name]
    $rotateThis = $Rotate -and ($Only -eq 'All' -or $Only -eq $kind)
    if ($existingKeyBytes -eq 0) {
        $updates[$name] = New-SigningKey
        $messages.Add("$name  created ($KeyBytes random bytes, base64; not shown)")
    }
    elseif ($rotateThis) {
        $updates[$name] = New-SigningKey
        $messages.Add("$name  rotated ($KeyBytes random bytes, base64; not shown). $($keyNotes[$kind])")
    }
    elseif ($existingKeyBytes -lt $MinKeyBytes) {
        Write-Host "  ! $name is stored but shorter than $MinKeyBytes bytes; the API will refuse it." -ForegroundColor Yellow
        Write-Host "    Run again with -Rotate -Only $kind to replace it." -ForegroundColor Yellow
        $messages.Add("$name  kept (too short: use -Rotate -Only $kind)")
    }
    else {
        $messages.Add("$name  already set; kept (use -Rotate -Only $kind to replace it)")
    }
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
