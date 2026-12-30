# Runs the built Windows executables against the SQLite that Windows ships, with a stray
# `sqlite3.dll` first on PATH. Windows has no library of that name, so a build that asks for it
# takes whatever another program installed: on a CI runner that one crashes the process, and on a
# clean machine there is none and the KyberDash engine never starts.
#
# Usage, from the repository root:
#   scripts/smoke-windows-sqlite.ps1 -Dashboard <folder with kyberdash*.exe> -KyberWeave <kyber-weave.exe>
param(
    [Parameter(Mandatory)][string]$Dashboard,
    [Parameter(Mandatory)][string]$KyberWeave
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$node = (Get-Command node).Source
$git = Split-Path (Get-Command git).Source
$kyberdash = (Resolve-Path (Join-Path $Dashboard 'kyberdash.exe')).Path
$kyberWeaveExe = (Resolve-Path $KyberWeave).Path

# A file that is not a library: loading it fails, so only a build that never asks for it passes.
$decoy = New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) "kyber-sqlite-decoy-$([guid]::NewGuid().ToString('N'))")
$path = $env:PATH
try {
    Set-Content (Join-Path $decoy 'sqlite3.dll') 'not a library'
    $env:PATH = @($decoy.FullName, "$env:SystemRoot\System32", $env:SystemRoot, $git) -join ';'

    function Assert-Succeeded([string]$what) {
        if ($LASTEXITCODE -ne 0) { throw "$what exited $LASTEXITCODE" }
    }

    # The engine opens its database before it announces that it is listening.
    & $node dash/scripts/sea-web-smoke.mjs $kyberdash
    Assert-Succeeded 'the dashboard smoke test'

    & $node dash/scripts/sea-mcp-smoke.mjs $kyberdash
    Assert-Succeeded 'the MCP smoke test'

    # A kyber-weave that cannot open SQLite carries on without its analysis cache and still exits 0,
    # so the cache file is the evidence.
    $cache = Join-Path $PWD '.kyber-weave/cache/docs-analysis.sqlite3'
    if (Test-Path $cache) { Remove-Item $cache }
    & $kyberWeaveExe docs integrity-check . | Out-Null
    Assert-Succeeded 'kyber-weave docs integrity-check'
    if (-not (Test-Path $cache)) { throw "kyber-weave wrote no analysis cache at ${cache}: it could not open SQLite" }
}
finally {
    $env:PATH = $path
    Remove-Item -Recurse -Force $decoy
}
Write-Host 'Windows SQLite smoke test passed'
