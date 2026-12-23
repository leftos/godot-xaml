#requires -Version 7
<#
.SYNOPSIS
Tests that the fixture generators fail when Godot reports a script error in a script it loads while exiting 0, or
when Godot exits 0 without reporting what it wrote.

.DESCRIPTION
Runs each wrapper (tools/scene-fixtures/generate.ps1, tools/value-fixtures/generate.ps1 and tools/metadata-dump/dump.ps1)
in a child pwsh against a stub Godot script kept in a temp folder under the repo's .tmp/. The stub answers
--dump-extension-api with an empty extension_api.json in its working directory; for every other call it prints what
$env:GX_STUB_MODE names, printing the done line $env:GX_STUB_DONE where the mode calls for it:

- good: the done line, exit 0.
- parse-error: SCRIPT ERROR: Parse Error: Expected end of statement., exit 0.
- script-error-then-done: SCRIPT ERROR: Invalid call., then the done line, exit 0.
- fatal-then-done: Fatal error. 0xC0000005, then the done line, exit 0.
- silent: nothing, exit 0.
- plain-error: ERROR: something, then the done line, exit 0.
- godot-fails: nothing, exit 3.
- extension-api-fatal (metadata-dump only): Fatal error. 0xC0000005 on --dump-extension-api, and the done line on any
  other call, both exit 0.

A wrapper must pass Godot's non-zero exit status through, and exit 1 when Godot exited 0 after printing a Fatal error
line, after a SCRIPT ERROR line from a script it loads, or without printing its done line; a plain ERROR line must not
fail it. The test prints one CASE <name>/<mode> PASS|FAIL <detail> line per wrapper and mode, continues after a failing
case, removes its temp folder at the end, and exits 0 only when every case passed.

.EXAMPLE
pwsh -NoProfile -File tools/gate.ps1 run --log .tmp/test-generators.log --timeout 300 --slot light --
  pwsh -NoProfile -File tools/test-generators.ps1
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# A wrapper's non-zero status is the case's result, not a throw.
$PSNativeCommandUseErrorActionPreference = $false

$repo = Split-Path $PSScriptRoot -Parent

# Writes the stub Godot script the wrappers call with -Godot.
function New-StubGodot {
    param([Parameter(Mandatory)][string] $Path)
    $body = @'
param()
if ($args -contains '--dump-extension-api') {
    Set-Content -LiteralPath (Join-Path (Get-Location).ProviderPath 'extension_api.json') -Value '{}' -NoNewline
    if ($env:GX_STUB_MODE -eq 'extension-api-fatal') { Write-Output 'Fatal error. 0xC0000005' }
    exit 0
}
$done = $env:GX_STUB_DONE
switch ($env:GX_STUB_MODE) {
    'good' { Write-Output $done; exit 0 }
    'parse-error' { Write-Output 'SCRIPT ERROR: Parse Error: Expected end of statement.'; exit 0 }
    'script-error-then-done' {
        Write-Output 'SCRIPT ERROR: Invalid call.'
        Write-Output $done
        exit 0
    }
    'fatal-then-done' {
        Write-Output 'Fatal error. 0xC0000005'
        Write-Output $done
        exit 0
    }
    'silent' { exit 0 }
    'plain-error' { Write-Output 'ERROR: something'; Write-Output $done; exit 0 }
    'godot-fails' { exit 3 }
    'extension-api-fatal' { Write-Output $done; exit 0 }
}
exit 2
'@
    Set-Content -LiteralPath $Path -Value $body
}

# Runs one wrapper against the stub in the mode the child names through its environment; returns the child's lines and
# exit status.
function Invoke-Wrapper {
    param(
        [Parameter(Mandatory)][string] $Wrapper,
        [Parameter(Mandatory)][string] $Stub,
        [Parameter(Mandatory)][string] $OutDir,
        [Parameter(Mandatory)][string] $Mode,
        [Parameter(Mandatory)][string] $Done
    )
    $env:GX_STUB_MODE = $Mode
    $env:GX_STUB_DONE = $Done
    $lines = @(& pwsh -NoProfile -File $Wrapper -Godot $Stub -OutDir $OutDir 2>&1 | ForEach-Object { "$_" })
    return [pscustomobject]@{ Lines = $lines; Exit = $LASTEXITCODE }
}

# Lists how a wrapper run differs from the mode's expected exit status and output.
function Get-RunFailures {
    param(
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)][int] $ExpectExit,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Hold
    )
    $failures = @()
    if ($Run.Exit -ne $ExpectExit) {
        $failures += "exited $($Run.Exit), expected $ExpectExit"
    }
    if ($Hold -and -not (($Run.Lines -join "`n").Contains($Hold))) {
        $failures += "output lacks '$Hold'"
    }
    return $failures
}

# Runs one wrapper in one mode and prints its CASE line; an exception fails only this case so the later ones still run.
function Invoke-Case {
    param(
        [Parameter(Mandatory)][string] $Repo,
        [Parameter(Mandatory)][string] $Stub,
        [Parameter(Mandatory)][string] $OutDir,
        [Parameter(Mandatory)] $Wrapper,
        [Parameter(Mandatory)] $Mode
    )
    $label = "$($Wrapper.Name)/$($Mode.Mode)"
    try {
        $hold = $Mode.Hold.Replace('{done}', $Wrapper.Done).Replace('{name}', $Wrapper.Name)
        $run = Invoke-Wrapper -Wrapper (Join-Path $Repo $Wrapper.Path) -Stub $Stub -OutDir $OutDir `
            -Mode $Mode.Mode -Done $Wrapper.Done
        $failures = @(Get-RunFailures -Run $run -ExpectExit $Mode.Exit -Hold $hold)
    } catch {
        [Console]::Out.WriteLine("CASE $label FAIL $($_.Exception.Message)")
        return $false
    }
    if ($failures.Count -gt 0) {
        [Console]::Out.WriteLine("CASE $label FAIL $($failures -join '; ')")
        return $false
    }
    $detail = if ($hold) { "exit $($run.Exit), output holds '$hold'" } else { "exit $($run.Exit)" }
    [Console]::Out.WriteLine("CASE $label PASS $detail")
    return $true
}

# Removes the test's temp folder; a failure is a warning so it cannot hide the cases' results.
function Remove-TempRoot {
    param([Parameter(Mandatory)][string] $Path)
    if (-not (Test-Path -LiteralPath $Path)) { return }
    try {
        Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction Stop
    } catch {
        [Console]::Error.WriteLine("test-generators.ps1: could not remove ${Path}: $($_.Exception.Message)")
    }
}

$wrappers = @(
    @{ Name = 'scene-fixtures'; Path = 'tools/scene-fixtures/generate.ps1'; Done = 'scene-fixtures: wrote 41 files' }
    @{ Name = 'value-fixtures'; Path = 'tools/value-fixtures/generate.ps1'; Done = 'value-fixtures: wrote 41 files' }
    @{ Name = 'metadata-dump'; Path = 'tools/metadata-dump/dump.ps1'; Done = 'dump.gd: wrote F:/x/godot-4.7.json' }
)
$modes = @(
    @{ Mode = 'good'; Exit = 0; Hold = '{done}' }
    @{ Mode = 'parse-error'; Exit = 1; Hold = 'FAILED {name} SCRIPT ERROR: Parse Error' }
    @{ Mode = 'script-error-then-done'; Exit = 1; Hold = 'FAILED {name} SCRIPT ERROR: Invalid call.' }
    @{ Mode = 'fatal-then-done'; Exit = 1; Hold = 'FATAL {name}' }
    @{ Mode = 'silent'; Exit = 1; Hold = 'without printing a line that matches' }
    @{ Mode = 'plain-error'; Exit = 0; Hold = '{done}' }
    @{ Mode = 'godot-fails'; Exit = 3; Hold = '' }
    @{ Mode = 'extension-api-fatal'; Exit = 1; Hold = 'FATAL extension-api'; Only = 'metadata-dump' }
)

$tempRoot = Join-Path (Join-Path $repo '.tmp') "test-generators-$PID"
$stub = Join-Path $tempRoot 'godot-stub.ps1'
$outDir = Join-Path $tempRoot 'out'
$failed = 0
try {
    Remove-TempRoot -Path $tempRoot
    $null = New-Item -ItemType Directory -Force -Path $tempRoot
    New-StubGodot -Path $stub
    foreach ($wrapper in $wrappers) {
        foreach ($mode in $modes) {
            if ($mode.ContainsKey('Only') -and $mode.Only -ne $wrapper.Name) { continue }
            if (-not (Invoke-Case -Repo $repo -Stub $stub -OutDir $outDir -Wrapper $wrapper -Mode $mode)) {
                $failed++
            }
        }
    }
} finally {
    $env:GX_STUB_MODE = $null
    $env:GX_STUB_DONE = $null
    Remove-TempRoot -Path $tempRoot
}
exit ([int]($failed -gt 0))
