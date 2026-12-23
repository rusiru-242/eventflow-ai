<#
.SYNOPSIS
    Interactive wizard that sets up the EventFlow AI database on a Neon branch (development by default, production with -Production).

.DESCRIPTION
    Runs the whole docs/NEON_SETUP.md runbook in 9 steps: pre-checks, Neon URLs, owner connection string,
    migrations, the eventflow_app role, grants, the runtime connection string, seeding, and verification.

    Run it in a normal PowerShell window (Windows PowerShell 5.1 or PowerShell 7), from any folder:
        powershell -ExecutionPolicy Bypass -File scripts/db/neon-setup.ps1

    Have ready, from the Neon console (Connect dialog, branch "dev", database "eventflow"):
      - the DIRECT connection URL   (Connection pooling OFF, host WITHOUT "-pooler")
      - the POOLED connection URL   (Connection pooling ON,  host WITH "-pooler")

    Secrets are only ever typed into hidden prompts, held in memory, passed to child processes through their
    environment or standard input, and stored in the EventFlow.Api user-secrets (outside the repository).
    They are never shown, never passed as command-line arguments and never written to files.

.PARAMETER SecretsId
    Name of a SEPARATE user-secrets store (dotnet user-secrets --id <name>) for everything the wizard saves and reads. Without it the
    wizard uses the EventFlow.Api project's store, i.e. the one your local development API reads. Alias: -TestUserSecretsId.

.PARAMETER Production
    For the Neon PRODUCTION branch. Requires -SecretsId, so your development settings are never changed. Production wording in the
    prompts; you must type the word "production" instead of y; refuses a host that is also in your development store; never seeds demo
    data (-SkipDemo is implied); asks before starting a local Development API against production in step 9. The generated
    eventflow_app password exists only in the -SecretsId store: copy the runtime connection string into the host dashboard, then clear the store.

.PARAMETER SkipDemo
    Seed reference data only (no demo users, venues, equipment or events).

.PARAMETER VerifyOnly
    Run only step 9 (verification) with the connection strings already stored in user-secrets.

.PARAMETER SslMode
    VerifyFull (default) checks the server certificate. Use Require only if VerifyFull fails with a certificate
    error on your machine: the connection is still encrypted, but the certificate is not validated.
#>
[CmdletBinding()]
param(
    [switch]$SkipDemo,
    [switch]$VerifyOnly,
    [Alias('TestUserSecretsId')]
    [string]$SecretsId,
    [switch]$Production,
    [ValidateSet('VerifyFull', 'Require', 'Disable')]
    [string]$SslMode = 'VerifyFull',

    # ---- Test-only switches (local Docker PostgreSQL). Never use them against Neon. ----
    # Relaxes the "-pooler" and endpoint-id checks and allows -SslMode Disable.
    [Parameter(DontShow)][switch]$AllowLocalTestHosts,
    # Reads the inputs from EVENTFLOW_TEST_DIRECT_URL, EVENTFLOW_TEST_POOLED_URL, EVENTFLOW_TEST_DEMO_PASSWORD
    # and EVENTFLOW_TEST_CONFIRM instead of prompting.
    [Parameter(DontShow)][switch]$TestInputsFromEnvironment,
    # Tests only: the id of the store that plays "the development store" (default: the EventFlow.Api project's), and no tool pre-checks.
    [Parameter(DontShow)][string]$TestDevSecretsId,
    [Parameter(DontShow)][switch]$TestSkipPreChecks
)

. (Join-Path $PSScriptRoot 'DbCommon.ps1')   # $script:RepoRoot, Assert-Docker, Invoke-PsqlFile, New-StrongPassword, ...

# ---------------------------------------------------------------------------------------------------------------
# Constants
# ---------------------------------------------------------------------------------------------------------------
$TotalSteps = 9
$DatabaseName = 'eventflow'
$AppRole = 'eventflow_app'
$MinTableCount = 53            # Phase 02: 52 tables + __EFMigrationsHistory (54 with migration 10, which adds data_protection_keys)
$KeyTriggers = @('tg_ai_proposals_immutable', 'tg_venue_blocks_reservation_overlap', 'tg_venue_reservations_block_overlap')
$DevSecretsIdOfApi = '18dac172-d5ce-4b79-b323-f185b2a68002'   # <UserSecretsId> in EventFlow.Api.csproj: the development store
$BackendDir = Join-Path $script:RepoRoot 'backend'
$ApiProjectDir = Join-Path $BackendDir 'src\EventFlow.Api'
$MigrationsDir = Join-Path $BackendDir 'src\EventFlow.Infrastructure\Persistence\Migrations'

$Check = [string][char]0x2713   # check mark
$Cross = [string][char]0x2717   # ballot x
$Dash = [string][char]0x2014    # em dash

# ---------------------------------------------------------------------------------------------------------------
# State (everything secret is cleared in the final 'finally' block)
# ---------------------------------------------------------------------------------------------------------------
$script:SecretValues = New-Object System.Collections.Generic.List[string]
$script:CurrentStep = 0
$script:CurrentTitle = ''
$script:ApiProcess = $null
$script:SavedEnv = @{}

# ---------------------------------------------------------------------------------------------------------------
# Output helpers
# ---------------------------------------------------------------------------------------------------------------
function Write-StepBanner([int]$Number, [string]$Title) {
    $script:CurrentStep = $Number
    $script:CurrentTitle = $Title
    Write-Host ''
    Write-Host "Step $Number/$TotalSteps $Dash $Title" -ForegroundColor Cyan
}
function Write-Ok([string]$Message) { Write-Host "  $Check $Message" -ForegroundColor Green }
function Write-Info([string]$Message) { Write-Host "    $Message" -ForegroundColor Gray }
function Write-Warn([string]$Message) { Write-Host "  ! $Message" -ForegroundColor Yellow }
function Write-Bad([string]$Message) { Write-Host "  $Cross $Message" -ForegroundColor Red }

# Remembers a secret so that it can be masked in any error text.
function Register-Secret([string]$Value) {
    if ([string]::IsNullOrEmpty($Value) -or $Value.Length -lt 4) { return }
    foreach ($v in @($Value, [Uri]::EscapeDataString($Value))) {
        if (-not $script:SecretValues.Contains($v)) { $script:SecretValues.Add($v) }
    }
}

# Masks registered secrets, Password=... fragments and passwords inside URLs.
function Hide-Secret([string]$Text) {
    if ([string]::IsNullOrEmpty($Text)) { return $Text }
    foreach ($s in ($script:SecretValues | Sort-Object Length -Descending)) {
        $Text = $Text.Replace($s, '****')
    }
    $Text = [regex]::Replace($Text, '(?i)(password\s*=\s*)("[^"]*"|''[^'']*''|[^;\s]*)', '$1****')
    $Text = [regex]::Replace($Text, '(?i)(postgres(?:ql)?://[^:/@\s]+:)[^@\s]*@', '$1****@')
    return $Text
}

function Get-LastLines([string]$Text, [int]$Count = 15) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    $lines = $Text -split "`r?`n" | Where-Object { $_.Trim() -ne '' }
    (@($lines) | Select-Object -Last $Count) -join [Environment]::NewLine
}

# ---------------------------------------------------------------------------------------------------------------
# Process helpers. Secrets go to child processes only through their environment block or standard input.
# ---------------------------------------------------------------------------------------------------------------
function ConvertTo-ArgumentString([string[]]$Arguments) {
    $quoted = foreach ($a in $Arguments) {
        if ($a -eq '') { '""' }
        elseif ($a -notmatch '[\s"]') { $a }
        else { '"' + (($a -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1') + '"' }
    }
    $quoted -join ' '
}

function New-StartInfo([string]$FilePath, [string[]]$ArgumentList, [hashtable]$Environment, [string]$WorkingDirectory) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = ConvertTo-ArgumentString $ArgumentList
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    if ($Environment) {
        foreach ($key in $Environment.Keys) { $psi.EnvironmentVariables[$key] = [string]$Environment[$key] }
    }
    $psi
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

# Runs a program, optionally writing UTF-8 text (no BOM) to its standard input, and captures its output.
function Invoke-Captured {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [string[]]$ArgumentList = @(),
        [string]$StdinText,
        [hashtable]$Environment,
        [string]$WorkingDirectory = $script:RepoRoot
    )
    $psi = New-StartInfo $FilePath $ArgumentList $Environment $WorkingDirectory
    $p = Start-ProcessWithoutBom $psi
    try {
        $out = $p.StandardOutput.ReadToEndAsync()
        $err = $p.StandardError.ReadToEndAsync()
        if (-not [string]::IsNullOrEmpty($StdinText)) {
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

# Sets environment variables of THIS process for a reused child script, remembering the previous values.
function Set-TempEnv([hashtable]$Values) {
    foreach ($name in $Values.Keys) {
        if (-not $script:SavedEnv.ContainsKey($name)) {
            $script:SavedEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        }
        [Environment]::SetEnvironmentVariable($name, [string]$Values[$name], 'Process')
    }
}
function Restore-TempEnv {
    foreach ($name in @($script:SavedEnv.Keys)) {
        [Environment]::SetEnvironmentVariable($name, $script:SavedEnv[$name], 'Process')   # $null removes it
        $script:SavedEnv.Remove($name)
    }
}

# Runs one of the existing scripts/db/*.ps1 wrappers with secrets in temporary environment variables.
function Invoke-DbScript([string]$Script, [hashtable]$Parameters = @{}, [hashtable]$Environment = @{}) {
    Set-TempEnv $Environment
    # Out-Host: the wrappers' output (psql, dotnet) is shown, never mixed into a function's return value.
    try { & (Join-Path $PSScriptRoot $Script) @Parameters | Out-Host }
    finally { Restore-TempEnv }
}

# ---------------------------------------------------------------------------------------------------------------
# User-secrets (EventFlow.Api). Values are sent as JSON on standard input, never as arguments.
# ---------------------------------------------------------------------------------------------------------------
function Get-UserSecretsTarget {
    if ($SecretsId) { return @('--id', $SecretsId) }
    return @('--project', $ApiProjectDir)
}

# The development store, read-only: used only to refuse a production host that is also a development host.
function Get-DevStoreTarget {
    if ($TestDevSecretsId) { return @('--id', $TestDevSecretsId) }
    return @('--project', $ApiProjectDir)
}

function Get-DevStoreEndpoints {
    $r = Invoke-Captured -FilePath 'dotnet' -ArgumentList (@('user-secrets', 'list', '--json') + (Get-DevStoreTarget))
    $endpoints = New-Object System.Collections.Generic.List[string]
    if ($r.ExitCode -ne 0) { return @() }
    $m = [regex]::Match($r.Output, '(?s)//BEGIN\s*(.*?)\s*//END')
    if ($m.Success -and $m.Groups[1].Value.Trim()) {
        $json = $m.Groups[1].Value | ConvertFrom-Json
        foreach ($prop in $json.PSObject.Properties) {
            Register-Secret ([string]$prop.Value)
            if ($prop.Name -in @('ConnectionStrings:DefaultConnection', 'ConnectionStrings:MigrationsConnection')) {
                try { $endpoints.Add((Get-EndpointId (ConvertFrom-NpgsqlConnectionString ([string]$prop.Value) $prop.Name).Host)) } catch { }
            }
        }
    }
    $r = $null
    return @($endpoints | Select-Object -Unique)
}

# Production safety rules that need no network: checked before anything is asked or written.
function Assert-ProductionParameters {
    if (-not $Production) { return }
    if (-not $SecretsId) {
        throw '-Production requires -SecretsId <name> (for example -SecretsId eventflow-production): production secrets go into their own store so your development settings stay untouched.'
    }
    if ($SecretsId -eq $DevSecretsIdOfApi -or ($TestDevSecretsId -and $SecretsId -eq $TestDevSecretsId)) {
        throw "-SecretsId must not be the development store ($SecretsId). Choose a different name, for example eventflow-production."
    }
    $script:SkipDemo = $true   # never any demo data in production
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

function Get-StoredSecrets {
    $r = Invoke-Captured -FilePath 'dotnet' -ArgumentList (@('user-secrets', 'list', '--json') + (Get-UserSecretsTarget))
    if ($r.ExitCode -ne 0) { throw "Could not read the user-secrets store: $(Get-LastLines $r.Output 3) $(Get-LastLines $r.Error 3)" }
    $result = @{}
    $m = [regex]::Match($r.Output, '(?s)//BEGIN\s*(.*?)\s*//END')
    if ($m.Success -and $m.Groups[1].Value.Trim()) {
        $json = $m.Groups[1].Value | ConvertFrom-Json
        foreach ($prop in $json.PSObject.Properties) {
            $result[$prop.Name] = [string]$prop.Value
            Register-Secret ([string]$prop.Value)
        }
    }
    $r = $null
    return $result
}

# Stores a secret. Returns $true if it was written, $false if the same value was already stored.
function Set-StoredSecret([string]$Key, [string]$Value, [hashtable]$Current) {
    if ($Current -and $Current.ContainsKey($Key) -and $Current[$Key] -ceq $Value) { return $false }
    $json = '{' + (ConvertTo-JsonText $Key) + ':' + (ConvertTo-JsonText $Value) + '}'
    try {
        $r = Invoke-Captured -FilePath 'dotnet' -ArgumentList (@('user-secrets', 'set') + (Get-UserSecretsTarget)) -StdinText $json
    }
    finally { $json = $null }
    if ($r.ExitCode -ne 0) { throw "Could not store $Key in user-secrets: $(Get-LastLines $r.Error 3) $(Get-LastLines $r.Output 3)" }
    if ($Current) { $Current[$Key] = $Value }
    return $true
}

# ---------------------------------------------------------------------------------------------------------------
# Connection details
# ---------------------------------------------------------------------------------------------------------------
# Parses postgresql://user:password@host[:port]/database[?options]. Error messages never contain the URL.
function ConvertFrom-PostgresUrl([string]$Url, [string]$Label) {
    $Url = $Url.Trim()
    if ($Url -notmatch '^(?i)postgres(ql)?://') {
        throw "The $Label URL must start with postgresql:// (copy it from the Neon Connect dialog)."
    }
    $m = [regex]::Match($Url, '^(?i)postgres(?:ql)?://(?<user>[^:@/]+):(?<pw>.*)@(?<host>[^@:/?]+)(?::(?<port>\d+))?/(?<db>[^?/]+)(?:\?(?<q>.*))?$')
    if (-not $m.Success) {
        throw "The $Label URL is not complete. It must look like postgresql://<user>:<password>@<host>/<database>?sslmode=require"
    }
    $info = @{
        Host     = $m.Groups['host'].Value.ToLowerInvariant()
        Port     = if ($m.Groups['port'].Success) { [int]$m.Groups['port'].Value } else { 5432 }
        Database = [Uri]::UnescapeDataString($m.Groups['db'].Value)
        Username = [Uri]::UnescapeDataString($m.Groups['user'].Value)
        Password = [Uri]::UnescapeDataString($m.Groups['pw'].Value)
    }
    Register-Secret $info.Password
    if ([string]::IsNullOrEmpty($info.Password)) { throw "The $Label URL has no password. Copy the full URL from the Neon Connect dialog." }
    return $info
}

function Get-EndpointId([string]$HostName) {
    $first = ($HostName -split '\.')[0]
    if ($first.EndsWith('-pooler')) { $first = $first.Substring(0, $first.Length - '-pooler'.Length) }
    $rest = $HostName.Substring($HostName.IndexOf('.') + 1)
    return "$first.$rest"   # endpoint id plus region/domain, which must match too
}

function Test-NeonUrls($Direct, $Pooled) {
    foreach ($pair in @(@('direct', $Direct), @('pooled', $Pooled))) {
        if ($pair[1].Database -ne $DatabaseName) {
            throw "The $($pair[0]) URL points to the database '$($pair[1].Database)', but it must be '$DatabaseName'. In the Neon Connect dialog, choose the database '$DatabaseName'."
        }
    }
    if ($AllowLocalTestHosts) { return }
    if ($Direct.Host -like '*-pooler*') {
        throw 'The first URL is the POOLED one (its host contains -pooler). Enter the DIRECT URL first: in the Neon Connect dialog, turn Connection pooling OFF.'
    }
    if ($Pooled.Host -notlike '*-pooler.*') {
        throw 'The second URL is not the POOLED one (its host has no -pooler). In the Neon Connect dialog, turn Connection pooling ON and copy that URL.'
    }
    if ((Get-EndpointId $Direct.Host) -ne (Get-EndpointId $Pooled.Host)) {
        throw 'The two URLs belong to different Neon endpoints (branches). Copy both from the Connect dialog of the SAME branch.'
    }
}

function New-NpgsqlConnectionString([string]$HostName, [int]$Port, [string]$Username, [string]$Password, [string]$Mode) {
    $b = New-Object System.Data.Common.DbConnectionStringBuilder
    $b['Host'] = $HostName
    if ($Port -ne 5432) { $b['Port'] = $Port }
    $b['Database'] = $DatabaseName
    $b['Username'] = $Username
    $b['Password'] = $Password
    $b['SSL Mode'] = $Mode
    if ($Mode -ne 'Disable') { $b['Channel Binding'] = 'Require' }
    $cs = $b.get_ConnectionString()   # explicit accessor: PowerShell treats the builder as a dictionary
    $b.Clear()
    Register-Secret $cs
    return $cs
}

# Reads an Npgsql connection string into the parts psql needs.
function ConvertFrom-NpgsqlConnectionString([string]$ConnectionString, [string]$Key) {
    $b = New-Object System.Data.Common.DbConnectionStringBuilder
    try { $b.set_ConnectionString($ConnectionString) } catch { throw "ConnectionStrings:$Key in user-secrets is not a valid connection string." }
    function Get-Part([string[]]$Names) { foreach ($n in $Names) { if ($b.ContainsKey($n)) { return [string]$b[$n] } }; return '' }
    $info = @{
        Host           = Get-Part @('Host', 'Server')
        Port           = if (Get-Part @('Port')) { [int](Get-Part @('Port')) } else { 5432 }
        Database       = Get-Part @('Database', 'Db')
        Username       = Get-Part @('Username', 'User Id', 'User', 'UserId')
        Password       = Get-Part @('Password', 'Pwd')
        SslMode        = Get-Part @('SSL Mode', 'SslMode')
        ChannelBinding = Get-Part @('Channel Binding', 'ChannelBinding')
    }
    $b.Clear()
    Register-Secret $info.Password
    if (-not $info.Host -or -not $info.Username -or -not $info.Password) {
        throw "ConnectionStrings:$Key in user-secrets is incomplete (host, username or password missing)."
    }
    return $info
}

# Runs SQL with psql (postgres:17 in Docker). Connection details go in PG* environment variables, the SQL on stdin.
# The postgres image has no CA bundle, so psql uses sslmode=require; channel binding (SCRAM) still protects the
# login against a man in the middle. The API and EF Core use SSL Mode=VerifyFull.
function Invoke-PsqlQuery($Conn, [string]$Sql) {
    $sslMode = if ($Conn.SslMode -and $Conn.SslMode -ieq 'Disable') { 'disable' } else { 'require' }
    $envVars = @{
        PGHOST = $Conn.Host; PGPORT = [string]$Conn.Port; PGDATABASE = $Conn.Database
        PGUSER = $Conn.Username; PGPASSWORD = $Conn.Password; PGSSLMODE = $sslMode
        PGCONNECT_TIMEOUT = '30'; PGAPPNAME = 'eventflow-neon-setup'
    }
    $dockerArgs = @('run', '--rm', '-i')
    foreach ($k in $envVars.Keys) { $dockerArgs += @('-e', $k) }
    if ($sslMode -ne 'disable' -and $Conn.ChannelBinding -ieq 'Require') {
        $envVars['PGCHANNELBINDING'] = 'require'; $dockerArgs += @('-e', 'PGCHANNELBINDING')
    }
    $dockerArgs += @($script:PsqlImage, 'psql', '-X', '-q', '-A', '-t', '-F', '|', '-v', 'ON_ERROR_STOP=1', '-f', '-')
    $r = Invoke-Captured -FilePath 'docker' -ArgumentList $dockerArgs -Environment $envVars -StdinText $Sql
    $envVars.Clear()
    return $r
}

# Runs a query that returns "key|value" rows and returns them as a hashtable.
function Get-PsqlValues($Conn, [string]$Sql, [string]$What) {
    $r = Invoke-PsqlQuery $Conn $Sql
    if ($r.ExitCode -ne 0) { throw "$What failed: $(Hide-Secret (Get-LastLines $r.Error 5))" }
    $values = @{}
    foreach ($line in ($r.Output -split "`r?`n")) {
        $i = $line.IndexOf('|')
        if ($i -gt 0) { $values[$line.Substring(0, $i)] = $line.Substring($i + 1).Trim() }
    }
    return $values
}

# ---------------------------------------------------------------------------------------------------------------
# Input helpers
# ---------------------------------------------------------------------------------------------------------------
function Read-SecretText([string]$Prompt, [string]$TestEnvName) {
    if ($TestInputsFromEnvironment) {
        $v = [Environment]::GetEnvironmentVariable($TestEnvName, 'Process')
        if ([string]::IsNullOrEmpty($v)) { throw "Test mode: the environment variable $TestEnvName is not set." }
        Register-Secret $v
        return $v
    }
    $secure = Read-Host $Prompt -AsSecureString
    try { $plain = ConvertFrom-SecureStringPlain $secure } finally { $secure.Dispose() }
    Register-Secret $plain
    return $plain
}

function Read-YesNo([string]$Prompt) {
    if ($TestInputsFromEnvironment) {
        $answer = [Environment]::GetEnvironmentVariable('EVENTFLOW_TEST_CONFIRM', 'Process')
        if (-not $answer) { $answer = 'y' }
        Write-Host "$Prompt $answer (test mode)"
        return $answer -match '^(?i)y'
    }
    while ($true) {
        $answer = (Read-Host $Prompt).Trim()
        if ($answer -match '^(?i)y(es)?$') { return $true }
        if ($answer -match '^(?i)no?$') { return $false }
        Write-Host '  Please answer y or n.'
    }
}

# Production confirmation: the exact word, not y.
function Read-Word([string]$Prompt, [string]$Expected) {
    if ($TestInputsFromEnvironment) {
        $answer = [Environment]::GetEnvironmentVariable('EVENTFLOW_TEST_CONFIRM', 'Process')
        Write-Host "$Prompt $answer (test mode)"
        return $answer -ceq $Expected
    }
    return ((Read-Host $Prompt).Trim() -ceq $Expected)
}

function Get-ResumeCommand([switch]$Verify) {
    $parts = @('powershell -ExecutionPolicy Bypass -File scripts/db/neon-setup.ps1')
    if ($Verify -or $VerifyOnly) { $parts += '-VerifyOnly' }
    if ($SkipDemo) { $parts += '-SkipDemo' }
    if ($SslMode -ne 'VerifyFull') { $parts += "-SslMode $SslMode" }
    if ($AllowLocalTestHosts) { $parts += '-AllowLocalTestHosts' }
    if ($TestInputsFromEnvironment) { $parts += '-TestInputsFromEnvironment' }
    if ($SecretsId) { $parts += "-SecretsId $SecretsId" }
    if ($Production) { $parts += '-Production' }
    if ($TestSkipPreChecks) { $parts += '-TestSkipPreChecks' }
    if ($TestDevSecretsId) { $parts += "-TestDevSecretsId $TestDevSecretsId" }
    $parts -join ' '
}

# ---------------------------------------------------------------------------------------------------------------
# Steps
# ---------------------------------------------------------------------------------------------------------------
function Invoke-PreChecks {
    Write-StepBanner 1 'Checking your tools (Docker, .NET SDK, git, API build)...'

    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
        throw 'Docker is not installed. Install Docker Desktop, start it, and run this wizard again.'
    }
    try { Assert-Docker } catch { throw 'Docker is not running. Start Docker Desktop, wait until it says "Engine running", and run this wizard again.' }
    Write-Ok 'Docker is running'
    $img = Invoke-Captured -FilePath 'docker' -ArgumentList @('image', 'inspect', '--format', '{{.Id}}', $script:PsqlImage)
    if ($img.ExitCode -ne 0) {
        Write-Info "Downloading the $($script:PsqlImage) image (used only for its psql client; one-time, may take a minute)..."
        $pull = Invoke-Captured -FilePath 'docker' -ArgumentList @('pull', '-q', $script:PsqlImage)
        if ($pull.ExitCode -ne 0) { throw "Could not download $($script:PsqlImage): $(Get-LastLines $pull.Error 3)" }
    }
    Write-Ok "psql client image $($script:PsqlImage) is available"

    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw 'The .NET SDK is not installed. Install the .NET 10 SDK from https://dotnet.microsoft.com/download and run this wizard again.'
    }
    $sdks = Invoke-Captured -FilePath 'dotnet' -ArgumentList @('--list-sdks')
    if ($sdks.Output -notmatch '(?m)^10\.') { throw 'The .NET 10 SDK is missing. Install it from https://dotnet.microsoft.com/download and run this wizard again.' }
    Write-Ok '.NET 10 SDK found'

    $restore = Invoke-Captured -FilePath 'dotnet' -ArgumentList @('tool', 'restore') -WorkingDirectory $BackendDir
    if ($restore.ExitCode -ne 0) { throw "dotnet tool restore failed (check your internet connection):`n$(Get-LastLines $restore.Output 5)" }
    Write-Ok 'dotnet tools restored (dotnet-ef)'

    if (Get-Command git -ErrorAction SilentlyContinue) {
        $branch = Invoke-Captured -FilePath 'git' -ArgumentList @('branch', '--show-current')
        Write-Ok "Git branch: $($branch.Output.Trim())"
    }
    else { Write-Warn 'git not found; skipping the branch check' }

    Write-Info 'Building the API (this can take a minute the first time)...'
    $build = Invoke-Captured -FilePath 'dotnet' -ArgumentList @('build', 'src/EventFlow.Api', '-nologo', '-v', 'q') -WorkingDirectory $BackendDir
    if ($build.ExitCode -ne 0) {
        throw "The API does not build. Fix the errors below (or pull the latest code) and run the wizard again:`n$(Get-LastLines $build.Output 15)"
    }
    Write-Ok 'API project builds'
}

function Read-NeonUrls {
    Write-StepBanner 2 'Asking for your Neon connection URLs...'
    $branchName = if ($Production) { 'production' } else { 'dev' }
    Write-Host "  Open the Neon console > your project > Connect. Choose branch `"$branchName`" and database `"eventflow`"."
    if ($Production) { Write-Host '  PRODUCTION MODE: secrets are saved only in the store named' $SecretsId '(your development settings are not changed).' -ForegroundColor Yellow }
    Write-Host '  Copy the URL with Connection pooling OFF first, then with Connection pooling ON.'
    Write-Host '  What you paste stays hidden (you will see only * characters).'
    if ($TestInputsFromEnvironment) { Write-Warn 'Test mode: reading the inputs from environment variables.' }

    $directUrl = Read-SecretText 'Neon DIRECT URL (pooling OFF, host without -pooler)' 'EVENTFLOW_TEST_DIRECT_URL'
    $pooledUrl = Read-SecretText 'Neon POOLED URL (pooling ON, host with -pooler)' 'EVENTFLOW_TEST_POOLED_URL'

    $direct = ConvertFrom-PostgresUrl $directUrl 'direct'
    $pooled = ConvertFrom-PostgresUrl $pooledUrl 'pooled'
    Test-NeonUrls $direct $pooled
    if ($AllowLocalTestHosts) { Write-Warn 'Test mode: the -pooler and endpoint checks are relaxed.' }
    Write-Ok 'Both URLs look right'

    Write-Host ''
    Write-Host "    Direct host:  $($direct.Host)"
    Write-Host "    Pooled host:  $($pooled.Host)"
    Write-Host "    Database:     $($direct.Database)"
    Write-Host ''
    if ($Production) {
        $devEndpoints = @(Get-DevStoreEndpoints)
        foreach ($h in @($direct.Host, $pooled.Host)) {
            if ($devEndpoints -contains (Get-EndpointId $h)) {
                throw "The host $h is the same Neon endpoint your development settings use. That is not the production branch. Nothing was changed. Copy the URLs of the production branch and run the wizard again."
            }
        }
        Write-Warn 'This will create tables, a database role and reference data on the PRODUCTION branch.'
        if (-not (Read-Word '  Is this the PRODUCTION branch? Type the word production to continue' 'production')) {
            throw 'Stopped: you did not type the word production. Nothing was changed.'
        }
        Write-Ok 'Confirmed: production branch'
        return @{ DirectUrl = $directUrl; Direct = $direct; Pooled = $pooled }
    }
    if (-not (Read-YesNo '  Is this your dev branch? (y/n)')) {
        throw 'Stopped at your request. Nothing was changed. Copy the URLs from the dev branch and run the wizard again.'
    }
    Write-Ok 'Confirmed: dev branch'
    return @{ DirectUrl = $directUrl; Direct = $direct; Pooled = $pooled }
}

function Save-MigrationsConnection($Inputs, [hashtable]$Stored) {
    Write-StepBanner 3 'Saving the owner connection string (MigrationsConnection) in user-secrets...'
    $d = $Inputs.Direct
    $cs = New-NpgsqlConnectionString $d.Host $d.Port $d.Username $d.Password $SslMode
    if (Set-StoredSecret 'ConnectionStrings:MigrationsConnection' $cs $Stored) {
        Write-Ok "Stored ConnectionStrings:MigrationsConnection (direct host, SSL Mode=$SslMode)"
    }
    else { Write-Ok 'Already done: the same MigrationsConnection is already stored' }
    Write-Info 'Stored outside the repository, in your user profile (dotnet user-secrets).'
    return $cs
}

function Get-AppliedMigrations($OwnerConn) {
    $sql = @'
SELECT 'exists|' || (to_regclass('public."__EFMigrationsHistory"') IS NOT NULL)::text;
'@
    $v = Get-PsqlValues $OwnerConn $sql 'Connecting to Neon as the owner'
    if ($v['exists'] -ne 'true') { return @() }
    $r = Invoke-PsqlQuery $OwnerConn 'SELECT migration_id FROM "__EFMigrationsHistory" ORDER BY 1;'
    if ($r.ExitCode -ne 0) { throw "Reading the migration history failed: $(Hide-Secret (Get-LastLines $r.Error 5))" }
    return @($r.Output -split "`r?`n" | Where-Object { $_.Trim() } | ForEach-Object { $_.Trim() })
}

function Invoke-Migrations($OwnerConn, [string]$MigrationsCs) {
    Write-StepBanner 4 'Applying the database migrations (EF Core, owner role, direct host)...'
    Write-Info 'Connecting to Neon (the first connection can take a few seconds while the branch wakes up)...'
    $before = @(Get-AppliedMigrations $OwnerConn)
    Write-Ok "Connected as the owner. $($before.Count) migration(s) already applied."

    Invoke-DbScript 'db-migrate.ps1' @{} @{ 'ConnectionStrings__MigrationsConnection' = $MigrationsCs }

    $after = @(Get-AppliedMigrations $OwnerConn)
    $new = $after.Count - $before.Count
    if ($new -le 0) { Write-Ok "Already done: the database was up to date ($($after.Count) migrations)" }
    else { Write-Ok "Applied $new new migration(s); $($after.Count) in total" }
}

function New-AppRole($Inputs, $OwnerConn) {
    Write-StepBanner 5 "Creating the app role $AppRole..."
    $v = Get-PsqlValues $OwnerConn "SELECT 'exists|' || EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '$AppRole')::text;" 'Checking the app role'
    if ($v['exists'] -eq 'true') {
        Write-Info "$AppRole already exists. A NEW password is generated on every run (the old one stops working);"
        Write-Info 'step 7 stores the matching connection string, so nothing else needs to change.'
    }
    $password = New-StrongPassword 40
    Register-Secret $password
    Invoke-DbScript 'db-create-app-role.ps1' @{} @{
        'EVENTFLOW_MIGRATIONS_URL'  = $Inputs.DirectUrl
        'EVENTFLOW_APP_DB_PASSWORD' = $password
    }
    if ($v['exists'] -eq 'true') { Write-Ok "$AppRole already existed: password rotated (40 random characters, never shown)" }
    else { Write-Ok "$AppRole created with a 40-character random password (never shown)" }
    return $password
}

function Grant-AppPrivileges($Inputs) {
    Write-StepBanner 6 "Granting privileges to $AppRole..."
    Invoke-DbScript 'db-grant.ps1' @{} @{ 'EVENTFLOW_MIGRATIONS_URL' = $Inputs.DirectUrl }
    Write-Ok 'Privileges granted (safe to repeat; no delete on audit/financial tables, no changes to audit_logs)'
}

function Save-DefaultConnection($Inputs, [string]$AppPassword, [hashtable]$Stored) {
    Write-StepBanner 7 'Saving the runtime connection string (DefaultConnection) in user-secrets...'
    $p = $Inputs.Pooled
    $cs = New-NpgsqlConnectionString $p.Host $p.Port $AppRole $AppPassword $SslMode
    if (Set-StoredSecret 'ConnectionStrings:DefaultConnection' $cs $Stored) {
        Write-Ok "Stored ConnectionStrings:DefaultConnection ($AppRole, pooled host, SSL Mode=$SslMode)"
    }
    else { Write-Ok 'Already done: the same DefaultConnection is already stored' }
    return $cs
}

function Invoke-Seeding([string]$MigrationsCs, [hashtable]$Stored) {
    Write-StepBanner 8 'Seeding reference data and demo data...'
    $demoPassword = $null
    try {
        if ($SkipDemo) {
            Write-Info '-SkipDemo: only reference data is seeded.'
        }
        elseif ($Stored.ContainsKey('Seed:DemoUserPassword') -and $Stored['Seed:DemoUserPassword'].Length -ge 12) {
            $demoPassword = $Stored['Seed:DemoUserPassword']
            Write-Ok 'Already done: a demo user password is stored; keeping it (existing demo users use it)'
        }
        else {
            Write-Host '  Choose a password for the demo users (*@eventflow.test). At least 12 characters. Hidden input.'
            while ($true) {
                $first = Read-SecretText 'Demo user password' 'EVENTFLOW_TEST_DEMO_PASSWORD'
                $second = Read-SecretText 'Repeat the demo user password' 'EVENTFLOW_TEST_DEMO_PASSWORD'
                if ($first -cne $second) { Write-Warn 'The two passwords do not match. Try again.'; continue }
                if ($first.Length -lt 12) {
                    if ($TestInputsFromEnvironment) { throw 'Test mode: EVENTFLOW_TEST_DEMO_PASSWORD is shorter than 12 characters.' }
                    Write-Warn 'Use at least 12 characters. Try again.'; continue
                }
                break
            }
            $demoPassword = $first
            $first = $null; $second = $null
            [void](Set-StoredSecret 'Seed:DemoUserPassword' $demoPassword $Stored)
            Write-Ok 'Stored Seed:DemoUserPassword in user-secrets'
        }

        Write-Info 'Reference data (roles, permissions, settings, ...):'
        Invoke-DbScript 'db-seed.ps1' @{} @{ 'ConnectionStrings__MigrationsConnection' = $MigrationsCs }
        Write-Ok 'Reference data seeded (rows that already exist are skipped)'

        if (-not $SkipDemo) {
            Write-Info 'Demo data (Development only):'
            Invoke-DbScript 'db-seed.ps1' @{ Demo = $true } @{
                'ConnectionStrings__MigrationsConnection' = $MigrationsCs
                'Seed__DemoUserPassword'                  = $demoPassword
                'ASPNETCORE_ENVIRONMENT'                  = 'Development'
            }
            Write-Ok 'Demo data seeded (rows that already exist are skipped)'
        }
    }
    finally { $demoPassword = $null }
}

function Get-FreeTcpPort {
    $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port } finally { $listener.Stop() }
}

function Stop-ApiProcess {
    $p = $script:ApiProcess
    if (-not $p) { return }
    try {
        if (-not $p.HasExited) {
            # Kill the whole tree: 'dotnet run' starts the API as a child process.
            $taskkill = Join-Path $env:SystemRoot 'System32\taskkill.exe'
            if (Test-Path $taskkill) { [void](Invoke-Captured -FilePath $taskkill -ArgumentList @('/PID', [string]$p.Id, '/T', '/F')) }
            else { $p.Kill() }
            [void]$p.WaitForExit(10000)
        }
    }
    catch { }
    finally { $p.Dispose(); $script:ApiProcess = $null }
}

# Starts the API on a free port (Development), waits up to 60 s for /health/ready, then stops it.
function Test-ApiReadiness([string]$DefaultCs) {
    $port = Get-FreeTcpPort
    # The API refuses to start without JWT settings (Phase 03). This check only needs /health/ready, so the child
    # process gets throwaway values in its environment block; the user's own Jwt:* user-secrets are not needed or read.
    $keyBytes = New-Object byte[] 64
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($keyBytes) } finally { $rng.Dispose() }
    $throwawayKey = [Convert]::ToBase64String($keyBytes)
    [Array]::Clear($keyBytes, 0, $keyBytes.Length)
    Register-Secret $throwawayKey
    $envVars = @{
        'ASPNETCORE_ENVIRONMENT'                = 'Development'
        'ASPNETCORE_URLS'                       = "http://127.0.0.1:$port"
        'ConnectionStrings__DefaultConnection'  = $DefaultCs
        'Jwt__Issuer'                           = 'eventflow-readiness-check'
        'Jwt__Audience'                         = 'eventflow-readiness-check'
        'Jwt__SigningKey'                       = $throwawayKey
    }
    $throwawayKey = $null
    $psi = New-StartInfo 'dotnet' @('run', '--project', 'src/EventFlow.Api', '--no-launch-profile') $envVars $BackendDir
    $envVars.Clear()
    $script:ApiProcess = [System.Diagnostics.Process]::Start($psi)
    $psi.EnvironmentVariables.Clear()
    $stdout = $script:ApiProcess.StandardOutput.ReadToEndAsync()   # drained in the background
    $stderr = $script:ApiProcess.StandardError.ReadToEndAsync()
    $script:ApiProcess.StandardInput.Close()

    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    $client.Timeout = [TimeSpan]::FromSeconds(15)
    $deadline = (Get-Date).AddSeconds(60)
    $status = $null; $body = ''
    try {
        while ((Get-Date) -lt $deadline) {
            if ($script:ApiProcess.HasExited) { break }
            try {
                $resp = $client.GetAsync("http://127.0.0.1:$port/health/ready").GetAwaiter().GetResult()
                $status = [int]$resp.StatusCode
                $body = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                $resp.Dispose()
                if ($status -eq 200) { break }
            }
            catch { }   # not listening yet
            Start-Sleep -Milliseconds 1000
        }
    }
    finally {
        $client.Dispose()
        Stop-ApiProcess
    }
    $log = ''
    try { $log = Hide-Secret (Get-LastLines ($stdout.Result + "`n" + $stderr.Result) 12) } catch { }
    return @{ Port = $port; Status = $status; Body = $body; Log = $log }
}

function Get-ExpectedMigrations {
    @(Get-ChildItem -Path $MigrationsDir -Filter '*.cs' |
        Where-Object { $_.Name -match '^\d{14}_[^.]+\.cs$' } |
        ForEach-Object { $_.BaseName } | Sort-Object)
}

function Invoke-Verification {
    Write-StepBanner 9 'Verifying the database, the app role, the seed data and the API...'
    $stored = Get-StoredSecrets
    foreach ($key in @('ConnectionStrings:MigrationsConnection', 'ConnectionStrings:DefaultConnection')) {
        if (-not $stored.ContainsKey($key)) {
            $where = if ($SecretsId) { "the store '$SecretsId'" } else { 'user-secrets' }
            throw "$key is not in $where yet. Run the full wizard first (without -VerifyOnly)."
        }
    }
    if ($VerifyOnly) {
        try { Assert-Docker } catch { throw 'Docker is not running. Start Docker Desktop and run the wizard again.' }
    }
    $owner = ConvertFrom-NpgsqlConnectionString $stored['ConnectionStrings:MigrationsConnection'] 'MigrationsConnection'
    $app = ConvertFrom-NpgsqlConnectionString $stored['ConnectionStrings:DefaultConnection'] 'DefaultConnection'
    $defaultCs = $stored['ConnectionStrings:DefaultConnection']
    $stored.Clear()
    $problems = New-Object System.Collections.Generic.List[string]

    # --- Schema and seed data, as the owner ---
    $triggerList = ($KeyTriggers | ForEach-Object { "'$_'" }) -join ', '
    $sql = @"
SELECT 'tables|' || count(*) FROM pg_tables WHERE schemaname = 'public';
SELECT 'migrations|' || coalesce(string_agg(migration_id, ',' ORDER BY migration_id), '') FROM "__EFMigrationsHistory";
SELECT 'btree_gist|' || count(*) FROM pg_extension WHERE extname = 'btree_gist';
SELECT 'triggers|' || coalesce(string_agg(tgname, ',' ORDER BY tgname), '') FROM pg_trigger WHERE NOT tgisinternal AND tgname IN ($triggerList);
SELECT 'roles|' || count(*) FROM roles;
SELECT 'permissions|' || count(*) FROM permissions;
SELECT 'demo_users|' || count(*) FROM users WHERE email LIKE '%@eventflow.test';
SELECT 'venues|' || count(*) FROM venues;
SELECT 'equipment|' || count(*) FROM equipment;
SELECT 'events|' || count(*) FROM events;
"@
    $v = Get-PsqlValues $owner $sql 'Reading the schema as the owner'
    Write-Ok "Connected as the owner ($($owner.Host))"

    $tables = [int]$v['tables']
    if ($tables -ge $MinTableCount) {
        $detail = if ($tables -eq $MinTableCount) { ' (52 + __EFMigrationsHistory)' } else { ' (53 data tables + __EFMigrationsHistory after migration 10)' }
        Write-Ok "$tables tables in the public schema$detail"
    }
    else { Write-Bad "$tables tables in the public schema (expected at least $MinTableCount)"; $problems.Add('Missing tables: run the full wizard again.') }

    $applied = @($v['migrations'] -split ',' | Where-Object { $_ })
    $missing = @(Get-ExpectedMigrations | Where-Object { $applied -notcontains $_ })
    if ($missing.Count -eq 0) { Write-Ok "Migrations applied: $($applied -join ', ')" }
    else { Write-Bad "Migrations NOT applied: $($missing -join ', ')"; $problems.Add('Pending migrations: run the full wizard again.') }

    if ([int]$v['btree_gist'] -ge 1) { Write-Ok 'Extension btree_gist is installed' }
    else { Write-Bad 'Extension btree_gist is missing'; $problems.Add('btree_gist is missing.') }

    $foundTriggers = @($v['triggers'] -split ',' | Where-Object { $_ })
    $missingTriggers = @($KeyTriggers | Where-Object { $foundTriggers -notcontains $_ })
    if ($missingTriggers.Count -eq 0) { Write-Ok "Key triggers exist: $($KeyTriggers -join ', ')" }
    else { Write-Bad "Triggers missing: $($missingTriggers -join ', ')"; $problems.Add('Key triggers are missing.') }

    $counts = "$($v['roles']) roles, $($v['permissions']) permissions, $($v['demo_users']) demo users, $($v['venues']) venues, $($v['equipment']) equipment items, $($v['events']) events"
    if ([int]$v['roles'] -gt 0 -and [int]$v['permissions'] -gt 0) { Write-Ok "Seed data: $counts" }
    else { Write-Bad "Seed data: $counts"; $problems.Add('Reference data is missing: run the full wizard again.') }
    if ([int]$v['demo_users'] -eq 0) { Write-Info 'No demo data (run the wizard without -SkipDemo to add it).' }

    # --- The runtime role, on the pooled host ---
    $appSql = @'
SELECT 'user|' || current_user;
SELECT 'venues|' || count(*) FROM venues;
\set ON_ERROR_STOP 0
BEGIN;
UPDATE audit_logs SET action = action WHERE false;
ROLLBACK;
'@
    $r = Invoke-PsqlQuery $app $appSql
    if ($r.ExitCode -eq 0 -and $r.Output -match "(?m)^user\|$AppRole\s*$" -and $r.Output -match '(?m)^venues\|\d+') {
        Write-Ok "$AppRole can connect ($($app.Host)) and read data"
        if ($r.Error -match 'permission denied for table audit_logs') {
            Write-Ok "$AppRole is NOT allowed to UPDATE audit_logs (tested in a transaction that was rolled back)"
        }
        else {
            Write-Bad "$AppRole was able to UPDATE audit_logs (no 'permission denied')"
            $problems.Add('Grants are wrong: run the full wizard again (step 6 re-applies them).')
        }
    }
    else {
        Write-Bad "$AppRole could not connect or read data: $(Hide-Secret (Get-LastLines ($r.Error + $r.Output) 4))"
        $problems.Add("The app role cannot connect: run the full wizard again (it resets the $AppRole password).")
    }
    $r = $null

    # --- The API itself ---
    $startApi = $true
    if ($Production) {
        Write-Warn 'The next check starts the API on THIS machine, in Development mode, connected to PRODUCTION (up to 60 seconds). Its background jobs may run once against production data.'
        $startApi = Read-YesNo '  Start it? (y/n)'
    }
    if (-not $startApi) {
        $defaultCs = $null
        Write-Warn 'Skipped the local API check. After the first deploy, GET /health/ready on the hosted API shows the same thing.'
        $h = @{ Status = 200; Body = '(skipped)'; Port = 0; Log = '' }
    }
    else {
    Write-Info 'Starting the API in the background (Development) to call /health/ready (up to 60 seconds)...'
    $h = Test-ApiReadiness $defaultCs
    $defaultCs = $null
    }
    if ($startApi -and $h.Status -eq 200) { Write-Ok "API /health/ready answered 200 $($h.Body) (port $($h.Port)); API stopped again" }
    else {
        $shown = if ($h.Status) { "$($h.Status) $($h.Body)" } else { 'no answer within 60 seconds' }
        Write-Bad "API /health/ready: $shown"
        if ($h.Log) { Write-Info 'Last API log lines:'; $h.Log -split "`r?`n" | ForEach-Object { Write-Info "  $_" } }
        $problems.Add('The API is not ready. Check the log lines above.')
    }

    if ($problems.Count -gt 0) {
        throw ("Verification found $($problems.Count) problem(s):`n" + (($problems | ForEach-Object { "  - $_" }) -join "`n"))
    }
    return $owner.Host
}

# ---------------------------------------------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------------------------------------------
$exitCode = 0
$inputs = $null; $stored = $null; $migrationsCs = $null; $appPassword = $null; $defaultCs = $null; $ownerConn = $null
try {
    if ($SslMode -eq 'Disable' -and -not $AllowLocalTestHosts) {
        throw '-SslMode Disable is only for local tests. Use VerifyFull (default) or Require for Neon.'
    }
    Assert-ProductionParameters
    Write-Host ''
    Write-Host 'EventFlow AI - Neon database setup wizard' -ForegroundColor White
    Write-Host 'Nothing secret is shown or saved in the repository. Press Ctrl+C at any time to stop.'

    if ($VerifyOnly) {
        $hostName = Invoke-Verification
    }
    else {
        if (-not $TestSkipPreChecks) { Invoke-PreChecks }
        $inputs = Read-NeonUrls
        $stored = Get-StoredSecrets
        $migrationsCs = Save-MigrationsConnection $inputs $stored
        $d = $inputs.Direct
        $ownerConn = @{ Host = $d.Host; Port = $d.Port; Database = $d.Database; Username = $d.Username; Password = $d.Password
            SslMode = $SslMode; ChannelBinding = $(if ($SslMode -eq 'Disable') { '' } else { 'Require' }) }
        Invoke-Migrations $ownerConn $migrationsCs
        $appPassword = New-AppRole $inputs $ownerConn
        Grant-AppPrivileges $inputs
        $defaultCs = Save-DefaultConnection $inputs $appPassword $stored
        $appPassword = $null
        Invoke-Seeding $migrationsCs $stored
        $hostName = Invoke-Verification
    }
    Write-Host ''
    Write-Host "$Check Phase 02 Neon setup complete for $hostName" -ForegroundColor Green
    if ($Production) {
        Write-Host ''
        Write-Host 'NEXT (production):' -ForegroundColor Yellow
        Write-Host "  1. The runtime connection string (role $AppRole) exists ONLY in the store '$SecretsId'. Copy ConnectionStrings:DefaultConnection into the host dashboard"
        Write-Host '     (ConnectionStrings__DefaultConnection) and nowhere else. Never paste the output of `dotnet user-secrets list` into chat, a ticket or a file.'
        Write-Host '  2. Keep ConnectionStrings:MigrationsConnection (the owner) until the first administrator exists (create-admin needs it), then clear the store:'
        Write-Host "       dotnet user-secrets clear --id $SecretsId"
        Write-Host '  3. Your development settings were not changed.'
    }
}
catch {
    $exitCode = 1
    $message = Hide-Secret ($_.Exception.Message)
    Write-Host ''
    if ($script:CurrentStep -gt 0) {
        Write-Host "$Cross Step $($script:CurrentStep)/$TotalSteps failed: $($script:CurrentTitle)" -ForegroundColor Red
    }
    else { Write-Host "$Cross The wizard could not start." -ForegroundColor Red }
    Write-Host ''
    Write-Host 'What went wrong:' -ForegroundColor Yellow
    $message -split "`r?`n" | ForEach-Object { Write-Host "  $_" }
    if ($script:CurrentStep -ge 3) {
        Write-Host ''
        Write-Host '  Messages from psql, EF Core or the seeder (printed above) usually explain the cause.'
        if ($SslMode -eq 'VerifyFull') {
            Write-Host '  If they mention a certificate (SSL/TLS), retry with -SslMode Require: the connection stays encrypted,'
            Write-Host '  only the certificate check is skipped.'
        }
    }
    Write-Host ''
    Write-Host 'Fix the problem, then resume with (steps that are already done are detected and repeated safely):' -ForegroundColor Yellow
    $resumeVerify = ($script:CurrentStep -eq 9)
    Write-Host "  $(Get-ResumeCommand -Verify:$resumeVerify)"
}
finally {
    Stop-ApiProcess
    Restore-TempEnv
    if ($stored) { $stored.Clear() }
    if ($inputs) { $inputs.Direct.Clear(); $inputs.Pooled.Clear(); $inputs.Clear() }
    if ($ownerConn) { $ownerConn.Clear() }
    $inputs = $null; $stored = $null; $migrationsCs = $null; $appPassword = $null; $defaultCs = $null; $ownerConn = $null
    $script:SecretValues.Clear()
    [GC]::Collect()
}
exit $exitCode
