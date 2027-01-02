#Requires -Version 7.0
<#
Claude Code status line (Windows / PowerShell 7+). Renders one full-width bar:
  user@host | …/dir | git:branch [~2 +1 ?3] | model:X | output:Y | ctx:41%

Width note: Claude Code captures stdout instead of attaching it to the
terminal, so console width detection cannot see the real size. Claude Code
exports COLUMNS/LINES before running this script (v2.1.153+); when COLUMNS
is absent the bar is emitted unpadded rather than truncated to a guessed width.
#>

$ErrorActionPreference = 'SilentlyContinue'

[Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
$rawInput = [Console]::In.ReadToEnd()

$curDir = ''
$modelName = ''
$outputStyle = ''
$ctxPct = 'N/A'

if (-not [string]::IsNullOrWhiteSpace($rawInput)) {
    try {
        $payload = $rawInput | ConvertFrom-Json -ErrorAction Stop
        if ($null -ne $payload) {
            if ($null -ne $payload.workspace -and -not [string]::IsNullOrEmpty($payload.workspace.current_dir)) {
                $curDir = [string]$payload.workspace.current_dir
            }
            elseif (-not [string]::IsNullOrEmpty($payload.cwd)) {
                $curDir = [string]$payload.cwd
            }

            if ($null -ne $payload.model -and -not [string]::IsNullOrEmpty($payload.model.display_name)) {
                $modelName = [string]$payload.model.display_name
            }

            if ($null -ne $payload.output_style -and -not [string]::IsNullOrEmpty($payload.output_style.name)) {
                $outputStyle = [string]$payload.output_style.name
            }

            $cw = $payload.context_window
            if ($null -ne $cw) {
                if ($null -ne $cw.used_percentage) {
                    $p = $cw.used_percentage
                    if (-not ($p -is [bool]) -and ($p -is [ValueType] -or $p -is [double] -or $p -is [int] -or $p -is [long] -or $p -is [decimal])) {
                        $ctxPct = '{0}%' -f [int][Math]::Floor([double]$p)
                    }
                    elseif (-not ($p -is [bool])) {
                        $ctxPct = '{0}%' -f [string]$p
                    }
                }
                elseif ($null -ne $cw.context_window_size -and [double]$cw.context_window_size -gt 0) {
                    $usage = $cw.current_usage
                    $inTok = if ($null -ne $usage -and $null -ne $usage.input_tokens) { [double]$usage.input_tokens } else { 0.0 }
                    $ccTok = if ($null -ne $usage -and $null -ne $usage.cache_creation_input_tokens) { [double]$usage.cache_creation_input_tokens } else { 0.0 }
                    $crTok = if ($null -ne $usage -and $null -ne $usage.cache_read_input_tokens) { [double]$usage.cache_read_input_tokens } else { 0.0 }
                    $pct = (($inTok + $ccTok + $crTok) * 100.0) / [double]$cw.context_window_size
                    $ctxPct = '{0}%' -f [int][Math]::Floor($pct)
                }
            }
        }
    }
    catch {
        # Malformed JSON falls back to empty fields and ctx:N/A, exiting 0.
    }
}

# --- git ---------------------------------------------------------------
$gitInfo = ''
if (-not [string]::IsNullOrEmpty($curDir)) {
    try {
        $branchLines = @(& git -C $curDir rev-parse --abbrev-ref HEAD 2>$null)
        if ($LASTEXITCODE -eq 0 -and $branchLines.Count -gt 0) {
            $branch = [string]$branchLines[0]
            if (-not [string]::IsNullOrWhiteSpace($branch)) {
                $branch = $branch.Trim()
                $porcelain = @(& git -C $curDir status --porcelain 2>$null)
                if ($LASTEXITCODE -eq 0 -and $porcelain.Count -gt 0) {
                    $m = 0; $a = 0; $d = 0; $u = 0
                    foreach ($entry in $porcelain) {
                        $lineText = [string]$entry
                        if ([string]::IsNullOrEmpty($lineText)) { continue }
                        if ($lineText -match '^\?\?') { $u++; continue }
                        if ($lineText -match '^.?M') { $m++ }
                        if ($lineText -match '^.?A') { $a++ }
                        if ($lineText -match '^.?D') { $d++ }
                    }

                    $parts = [System.Collections.Generic.List[string]]::new()
                    if ($m -gt 0) { $parts.Add("~$m") }
                    if ($a -gt 0) { $parts.Add("+$a") }
                    if ($d -gt 0) { $parts.Add("-$d") }
                    if ($u -gt 0) { $parts.Add("?$u") }
                    $state = $parts -join ' '
                    if (-not [string]::IsNullOrEmpty($state)) {
                        $gitInfo = " | git:$branch [$state]"
                    }
                    else {
                        $gitInfo = " | git:$branch [clean]"
                    }
                }
                else {
                    $gitInfo = " | git:$branch [clean]"
                }
            }
        }
    }
    catch {
        # Missing git or non-repo directory leaves git segment omitted.
    }
}

# --- shorten path: last two segments when there is a real parent ---------
$shortDir = $curDir
if (-not [string]::IsNullOrEmpty($curDir)) {
    $sepCount = ([regex]::Matches($curDir, '[/\\]')).Count
    $segments = @($curDir.TrimEnd('/', '\') -split '[/\\]' | Where-Object { $_ -ne '' })
    if ($sepCount -ge 3 -and $segments.Count -ge 2) {
        $shortDir = "…/$($segments[-2])/$($segments[-1])"
    }
    elseif ($sepCount -ge 2 -and $segments.Count -ge 1) {
        $shortDir = "…/$($segments[-1])"
    }
}

# --- assemble ----------------------------------------------------------
$user = if (-not [string]::IsNullOrEmpty($env:USER)) {
    $env:USER
}
elseif (-not [string]::IsNullOrEmpty($env:USERNAME)) {
    $env:USERNAME
}
else {
    [Environment]::UserName
}

$hostName = if (-not [string]::IsNullOrEmpty($env:HOSTNAME)) {
    $env:HOSTNAME
}
elseif (-not [string]::IsNullOrEmpty($env:COMPUTERNAME)) {
    $env:COMPUTERNAME
}
else {
    try { ([System.Net.Dns]::GetHostName() -split '\.')[0] } catch { [Environment]::MachineName }
}

$line = "$user@$hostName | $shortDir$gitInfo"
if (-not [string]::IsNullOrEmpty($modelName)) { $line += " | model:$modelName" }
if (-not [string]::IsNullOrEmpty($outputStyle)) { $line += " | output:$outputStyle" }
$line += " | ctx:$ctxPct"

$width = 0
if (-not [string]::IsNullOrEmpty($env:COLUMNS)) {
    [void][int]::TryParse($env:COLUMNS, [ref]$width)
}

$esc = [char]27
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
if ($width -gt 0) {
    if ($line.Length -gt $width) {
        $line = $line.Substring(0, $width)
    }
    $padding = ' ' * ($width - $line.Length)
    [Console]::Out.WriteLine("$esc[48;2;13;71;161m$esc[97m$line$padding$esc[0m")
}
else {
    [Console]::Out.WriteLine("$esc[48;2;13;71;161m$esc[97m$line$esc[0m")
}
