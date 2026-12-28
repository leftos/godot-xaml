#requires -Version 7
<#
.SYNOPSIS
Exports the godot/ project headless and checks that its .xscn and .xres ship as Godot binary.

.DESCRIPTION
Builds the godot/ project as a full rebuild (--no-incremental), imports it headless (which registers the addon's global
classes and enables its editor plugin), then imports it again, then exports each pack preset of godot/export_presets.cfg
to .tmp/export/ and checks it. After the build it waits, printing a WAIT line, until no other harness run on the machine
has Godot, and holds that turn to its end:

  EXPORT all           "Windows Desktop" (all resources): no godot-xaml error. Then PROBE P1..P8 on its pack.
  EXPORT selected      "Windows Selected" (selected scenes, no include filter): the loader-drop error naming the
                       include filter.
  EXPORT exclude       "Windows Exclude" (all resources, exclude filter naming XresFormatLoader.cs): the loader-drop
                       error naming the exclude filter.
  EXPORT resources     "Windows Resources" (selected resources, the loaders' .cs ticked): no godot-xaml error.
  EXPORT broken        "Windows Broken" (selected resources: broken.xscn, notxml.xres): an error naming each file and
                       no loader-drop error. Then PROBE B1..B2: neither file nor its .remap is in the pack.
  EXPORT dependencies  "Windows Dependencies" (selected scenes: parent.xscn, include filter set): no godot-xaml error.
                       Then PROBE D1..D2: parent.xscn and its dependency child.xscn are remapped to binary in the pack.
  EXPORT customized    "Windows Customized" (customized, addons/godot_xaml/ removed): the loader-drop error naming
                       the include filter.

The PROBE lines come from tools/export-probe, a GDScript-only project with no addon, run against the pack.

With -Templated the script exports a real game instead of the packs, after the same build and imports:

  EXPORT templated     "Windows Templated" (all resources) with --export-release to .tmp/export/templated/game.exe: no
                       godot-xaml error. Then GAME P1..P9, printed by the game itself, run headless through its console
                       exe: it boots into checks/exported/game.xscn and loads the same content as PROBE P1..P8.
                       When EXPORT templated fails, the game is not run and every GAME line fails.

-Templated needs the export templates of the engine's own version installed (Editor > Manage Export Templates); without
them Godot exits non-zero and EXPORT templated fails.

A godot-xaml export error is a message, not an exit status: Godot's headless --export-pack exits 0 when an export
plugin adds an error message (editor/editor_node.cpp, the export_defer branch), so an "ERROR: godot-xaml:" line is what
marks an export as failed. Godot's .NET export reports its own errors as "Export .NET Project:" lines (a failed build, a
published assembly it cannot find, a missing solution file) and still exits 0 with a pack, so a line holding
"Export .NET Project:" fails every export's verdict.

Godot's lines are printed as Godot writes them, so the gate's stall watchdog sees the run progress. The documented
command passes --stall 600 because a run starved by outside load can go two minutes without enough CPU to count as
progress.

Godot is $env:GODOT_PATH, else $env:GODOT_BIN, a Godot 4.7 or 4.8 .NET console binary. Prints EXPORT, PROBE and GAME
lines, each <id> PASS|FAIL <detail>, and DONE <passed>/<total>; exits 0 only when every expected line passed.

.PARAMETER Templated
Exports and runs the "Windows Templated" game instead of exporting and probing the packs.

.EXAMPLE
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --stall 600 --log .tmp/godot-export.log --slot heavy --timeout 1800 `
    -- pwsh -NoProfile -File godot/export.ps1

.EXAMPLE
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --stall 600 --log .tmp/godot-export-templated.log --slot heavy `
    --timeout 1800 -- pwsh -NoProfile -File godot/export.ps1 -Templated
#>
[CmdletBinding()]
param([switch] $Templated)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# A step's non-zero status is this script's to report, not a throw.
$PSNativeCommandUseErrorActionPreference = $false

Import-Module (Join-Path $PSScriptRoot 'Harness.psm1') -Force

$godot = if ($env:GODOT_PATH) { $env:GODOT_PATH } elseif ($env:GODOT_BIN) { $env:GODOT_BIN } else {
    throw 'export.ps1: GODOT_PATH or GODOT_BIN must name a Godot 4.7 or 4.8 .NET console binary'
}

$project = $PSScriptRoot
$repo = Split-Path -Parent $project
$probe = Join-Path $repo 'tools/export-probe'
$exportDir = Join-Path $repo '.tmp/export'
$gameDir = Join-Path $exportDir 'templated'
$sceneUid = (Get-Content -LiteralPath (Join-Path $project 'checks/cases/scene.xscn.uid') -TotalCount 1).Trim()
$pluginError = 'ERROR: godot-xaml:'
$exportDotNetError = 'Export .NET Project:'
$dropError = 'the export would drop the godot-xaml loaders'
$includeAdvice = "add addons/godot_xaml/*.cs to the preset's include filter"
$excludeAdvice = "from the preset's exclude filter"

$results = [System.Collections.Generic.List[string]]::new()
$expected = [System.Collections.Generic.List[string]]::new()
function Write-Result {
    param([Parameter(Mandatory)][string] $Id, [Parameter(Mandatory)][string] $Line)
    $expected.Add($Id)
    $results.Add($Line)
    [Console]::Out.WriteLine($Line)
}

# Exports one preset to .tmp/export/<id>.pck.
function Invoke-Export {
    param([Parameter(Mandatory)][string] $Id, [Parameter(Mandatory)][string] $Preset)
    $pack = Join-Path $exportDir "$Id.pck"
    if (Test-Path -LiteralPath $pack) {
        Remove-Item -LiteralPath $pack
    }
    return Invoke-ExportCall -Id $Id -Kind 'pack' -Output $pack -Arguments @('--export-pack', $Preset, $pack)
}

# Exports the game with the engine's export templates to .tmp/export/templated/, emptied first so nothing of an earlier
# run can stand in for a file this one did not write.
function Invoke-TemplatedExport {
    New-Item -ItemType Directory -Force -Path $gameDir | Out-Null
    Get-ChildItem -LiteralPath $gameDir -Force | Remove-Item -Recurse -Force
    $game = Join-Path $gameDir 'game.exe'
    return Invoke-ExportCall -Id 'templated' -Kind 'game' -Output $game -Arguments @(
        '--export-release', 'Windows Templated', $game)
}

# Runs one export call; returns what it should have written (a pack or a game) and its path, the godot-xaml error lines,
# the Fatal error line the call printed if any, the "Export .NET Project:" error lines, and the exit status.
function Invoke-ExportCall {
    param(
        [Parameter(Mandatory)][string] $Id,
        [Parameter(Mandatory)][string] $Kind,
        [Parameter(Mandatory)][string] $Output,
        [Parameter(Mandatory)][string[]] $Arguments
    )
    $run = Invoke-GodotStreaming -Godot $godot -Name "export $Id" -Arguments (@('--headless', '--path', $project) + $Arguments)
    $errors = @($run.Lines | Where-Object { $_.Contains($pluginError) })
    $exportDotNetErrors = @($run.Lines | Where-Object { $_.Contains($exportDotNetError) })
    return [pscustomobject]@{
        Id = $Id; Kind = $Kind; Output = $Output; Errors = $errors; Fatal = $run.Fatal
        ExportDotNetErrors = $exportDotNetErrors; Exit = $run.Exit; Passed = $false
    }
}

# An export expected to succeed: no Fatal error line, no "Export .NET Project:" error line, Godot exits 0, prints no
# godot-xaml error and writes its pack or game. Leaves whether it passed in the export's Passed.
function Test-CleanExport {
    param([Parameter(Mandatory)] $Export)
    $id = "EXPORT $($Export.Id)"
    $line = if ($Export.Fatal) { "$id FAIL $($Export.Fatal)" }
    elseif ($Export.ExportDotNetErrors.Count -gt 0) { "$id FAIL $($Export.ExportDotNetErrors[0])" }
    elseif ($Export.Exit -ne 0) { "$id FAIL godot exited $($Export.Exit)" }
    elseif ($Export.Errors.Count -gt 0) { "$id FAIL $($Export.Errors[0])" }
    elseif (-not (Test-Path -LiteralPath $Export.Output)) { "$id FAIL no $($Export.Kind) at $($Export.Output)" }
    else { "$id PASS" }
    $Export.Passed = $line -ceq "$id PASS"
    Write-Result $id $line
}

# An export expected to report errors: every needle is in some godot-xaml error, and no error holds a forbidden text. A
# Fatal error line or an "Export .NET Project:" error line fails it outright, whatever its errors say.
function Test-FailedExport {
    param([Parameter(Mandatory)] $Export, [Parameter(Mandatory)][string[]] $Needles, [string[]] $Forbidden = @())
    $id = "EXPORT $($Export.Id)"
    $missing = @($Needles | Where-Object { $needle = $_; -not ($Export.Errors | Where-Object { $_.Contains($needle) }) })
    $unwanted = @($Export.Errors | Where-Object { $errorLine = $_; $Forbidden | Where-Object { $errorLine.Contains($_) } })
    $line = if ($Export.Fatal) { "$id FAIL $($Export.Fatal)" }
    elseif ($Export.ExportDotNetErrors.Count -gt 0) { "$id FAIL $($Export.ExportDotNetErrors[0])" }
    elseif ($missing.Count -gt 0) { "$id FAIL no godot-xaml error with: $($missing[0])" }
    elseif ($unwanted.Count -gt 0) { "$id FAIL unexpected error: $($unwanted[0])" }
    else { "$id PASS" }
    Write-Result $id $line
}

# Runs the probe on a pack in one mode and records one line per expected PROBE id.
function Test-Probe {
    param([Parameter(Mandatory)] $Export, [Parameter(Mandatory)][string] $Mode, [Parameter(Mandatory)][string[]] $Ids)
    if (-not (Test-Path -LiteralPath $Export.Output)) {
        $Ids | ForEach-Object { Write-Result "PROBE $_" "PROBE $_ FAIL no pack to probe" }
        return
    }
    # The probe also prints "Failed to add a custom resource loader/saver ... does not inherit" errors; they are
    # expected: the pack's global class list names the addon's C# classes, which a GDScript-only project cannot run.
    $arguments = @('--headless', '--path', $probe, '--script', 'res://probe.gd', '--', $Export.Output, $Mode, $sceneUid)
    $run = Invoke-GodotStreaming -Godot $godot -Name "probe $($Export.Id)" -Arguments $arguments
    foreach ($id in $Ids) {
        # A probe that crashed printed no verdict worth reading, so its Fatal error line fails each id.
        $line = if ($run.Fatal) { "PROBE $id FAIL $($run.Fatal)" }
        else { $run.Lines | Where-Object { $_ -match "^PROBE $id (PASS|FAIL)" } | Select-Object -First 1 }
        Write-Result "PROBE $id" $(if ($line) { $line } else { "PROBE $id FAIL the probe printed no line for it" })
    }
}

# Why a game run's own lines cannot be trusted, which fails every id, or $null when they can: a Fatal error line, an exit
# status the game never gives itself (it exits 0 or 1 by its verdict), or a failing status when every line passed.
function Get-GameRunFailure {
    param([Parameter(Mandatory)] $Run, [Parameter(Mandatory)][string[]] $Ids)
    if ($Run.Fatal) { return $Run.Fatal }
    if ($Run.Exit -notin @(0, 1)) { return "the game exited $($Run.Exit)" }
    $unpassed = @($Ids | Where-Object { $Run.Lines -cnotcontains "GAME $_ PASS" })
    if ($Run.Exit -eq 1 -and $unpassed.Count -eq 0) { return 'the game exited 1 although every check passed' }
    return $null
}

# Runs the exported game headless and records one line per expected GAME id. The console exe is run because it waits for
# the game and passes its output on. After a failed export the game is not started: on Windows a Godot start-up failure
# opens a modal message box even with --headless, so a game with a missing file would hang instead of failing.
function Test-Game {
    param([Parameter(Mandatory)] $Export, [Parameter(Mandatory)][string[]] $Ids)
    if (-not $Export.Passed) {
        $Ids | ForEach-Object { Write-Result "GAME $_" "GAME $_ FAIL the export failed, so the game was not run" }
        return
    }
    $console = Join-Path $gameDir 'game.console.exe'
    if (-not (Test-Path -LiteralPath $console)) {
        $Ids | ForEach-Object { Write-Result "GAME $_" "GAME $_ FAIL no game to run at $console" }
        return
    }
    # The game quits by itself after its checks. The frame count ends one whose main loop runs and never quits, not one
    # that fails at start, which draws no frame; the gate's --stall ends that.
    $arguments = @('--headless', '--quit-after', '100000', '--', $sceneUid)
    $run = Invoke-GodotStreaming -Godot $console -Name 'game' -Arguments $arguments
    $failure = Get-GameRunFailure -Run $run -Ids $Ids
    foreach ($id in $Ids) {
        $line = if ($failure) { "GAME $id FAIL $failure" }
        else { $run.Lines | Where-Object { $_ -match "^GAME $id (PASS|FAIL)" } | Select-Object -First 1 }
        Write-Result "GAME $id" $(if ($line) { $line } else { "GAME $id FAIL the game printed no line for it" })
    }
}

# Prints DONE and returns the script's exit status: 0 only when every expected line passed.
function Complete-Run {
    $passed = @($results | Where-Object { $_ -match '^(EXPORT|PROBE|GAME) \S+ PASS$' }).Count
    [Console]::Out.WriteLine("DONE $passed/$($expected.Count)")
    return $(if ($passed -eq $expected.Count) { 0 } else { 1 })
}

$built = Invoke-EngineBuild -Godot $godot -Csproj (Join-Path $project 'GodotXaml.Addon.csproj')
if (-not $built) {
    exit 1
}

Enter-HarnessTurn
try {
    $imported = Invoke-GodotStep -Godot $godot -Name import -Arguments @('--headless', '--path', $project, '--import')
    if (-not $imported) {
        exit 1
    }

    # The first scan of a fresh project runs before the C# global classes register, so .xscn and .xres files get no uid
    # (docs/DECISIONS.md, "The addon registers from C#, as global classes"); the second scan has the classes.
    $reimported = Invoke-GodotStep -Godot $godot -Name reimport -Arguments @('--headless', '--path', $project, '--import')
    if (-not $reimported) {
        exit 1
    }

    New-Item -ItemType Directory -Force -Path $exportDir | Out-Null

    if ($Templated) {
        $game = Invoke-TemplatedExport
        Test-CleanExport $game
        Test-Game $game @('P1', 'P2', 'P3', 'P4', 'P5', 'P6', 'P7', 'P8', 'P9')
        exit (Complete-Run)
    }

    $all = Invoke-Export 'all' 'Windows Desktop'
    Test-CleanExport $all
    Test-Probe $all 'main' @('P1', 'P2', 'P3', 'P4', 'P5', 'P6', 'P7', 'P8')

    Test-FailedExport (Invoke-Export 'selected' 'Windows Selected') @($dropError, $includeAdvice)
    Test-FailedExport (Invoke-Export 'exclude' 'Windows Exclude') @($dropError, $excludeAdvice, 'XresFormatLoader.cs')
    Test-CleanExport (Invoke-Export 'resources' 'Windows Resources')

    $broken = Invoke-Export 'broken' 'Windows Broken'
    Test-FailedExport $broken @("$pluginError res://checks/broken.xscn:", "$pluginError res://checks/cases/notxml.xres:") @($dropError)
    Test-Probe $broken 'broken' @('B1', 'B2')

    $dependencies = Invoke-Export 'dependencies' 'Windows Dependencies'
    Test-CleanExport $dependencies
    Test-Probe $dependencies 'dependencies' @('D1', 'D2')

    Test-FailedExport (Invoke-Export 'customized' 'Windows Customized') @($dropError, $includeAdvice)

    exit (Complete-Run)
} finally {
    Exit-HarnessTurn
}
