#requires -Version 7
<#
.SYNOPSIS
Writes tests/fixtures/values/ from a Godot 4.7 binary.

.DESCRIPTION
Runs generate.gd headless over this folder's project, which writes Godot's own text for the value
cases in cases.gd, the loose inputs in inputs.txt and the float corpora.
Exits with Godot's exit code, or 1 when it exits 0 after printing a Fatal error line, a script error in a script it
loads or without saying it wrote its files.

.PARAMETER Godot
Path to a Godot 4.7 binary (the console build on Windows). Falls back to
$env:GODOT_PATH, then $env:GODOT_BIN.

.PARAMETER OutDir
Folder the fixtures are written to. Defaults to the repo's tests/fixtures/values/ folder.

.EXAMPLE
pwsh -NoProfile -File tools/value-fixtures/generate.ps1 -Godot F:/Godot/Godot_console.exe
#>
[CmdletBinding()]
param(
    [string]$Godot,
    [string]$OutDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..' '..')).Path
Import-Module (Join-Path $repo 'godot' 'Harness.psm1') -Force
if (-not $Godot) { $Godot = $env:GODOT_PATH }
if (-not $Godot) { $Godot = $env:GODOT_BIN }
if (-not $Godot) { throw 'generate.ps1: pass -Godot <path to a Godot 4.7 binary> or set GODOT_PATH or GODOT_BIN' }
if (-not $OutDir) { $OutDir = Join-Path $repo 'tests' 'fixtures' 'values' }
$OutDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
$null = New-Item -ItemType Directory -Force -Path $OutDir

$godotArgs = @('--headless', '--path', (Join-Path $repo 'tools' 'value-fixtures'), '--script', 'res://generate.gd', '--', '--out-dir', $OutDir)
exit (Invoke-GodotScript -Godot $Godot -Name 'value-fixtures' -Arguments $godotArgs -DoneLine '^value-fixtures: wrote \d+ files$')
