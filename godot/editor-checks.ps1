#requires -Version 7
<#
.SYNOPSIS
Runs the addon's editor checks in a windowed Godot 4.7 or 4.8 editor.

.DESCRIPTION
Recreates <repo>/.tmp/editor-checks, copies godot/ (without the headless checks in checks/ and compare.ps1's copies), src/
and metadata/ into its run/ folder, overlays the editor_checks plugin and the fixtures of tools/editor-checks, and enables
the plugin in the copy, so the tracked files stay untouched and nothing
needs restoring. It then builds the copy as a full rebuild (--no-incremental), waits, printing a WAIT line, until no other
harness run on the machine has Godot (a turn it holds to its end), imports the copy headless twice, and starts the
editor twice with the plugin's user arguments: once with --xscn-editor-checks=run, and once with
--xscn-editor-checks=reopen, for the check that needs a fresh editor.

The plugin writes its CHECK, NOTE and DONE lines to results/results.txt under that folder, with a screenshot per check and
copies of the saved scenes. The script echoes results.txt and prints EDITOR-CHECKS passed <p>, failed <f>, expected <n>.

Each editor's error output is echoed as it arrives and scanned: a line starting with ERROR, SCRIPT ERROR or SHADER ERROR
followed by a colon and a space, or a .NET crash's line starting with "Fatal error.", fails the run, and the script lists
each one as ENGINE-ERROR editor-<mode> <kind> <line> after that editor exits, where <kind> is ERROR, SCRIPT-ERROR,
SHADER-ERROR or FATAL (Get-EngineErrorKind in Harness.psm1). Warnings stay informational. The exit errors come after the
plugin's DONE, so only the script sees them. An import or reimport whose output has a Fatal error. line fails the run too.

An editor start that exits with 0xC06D007F having printed nothing on its error stream and leaving results.txt at the
length it had before the start died in Godot's own Windows start-up, before any project code ran: the script prints
STARTUP-CRASH editor-<mode> 0xC06D007F and starts that editor once more with its own full deadline, and a second such
start prints STARTUP-CRASH editor-<mode> 0xC06D007F saying it died twice and fails the run. The editor's standard
output is inherited and cannot be counted, so the untouched results file stands in for it; a killed or timed-out run
is never rerun. The verdict and the line come from Test-GodotStartupCrash and Write-GodotStartupCrash in Harness.psm1.

Godot is $env:GODOT_PATH, else $env:GODOT_BIN. The script opens editor windows, so it runs through the gate,
which routes it to a builder's hidden desktop. It exits 0 only when every step exited 0, no import or reimport printed a
Fatal error. line, neither editor printed an ERROR, SCRIPT ERROR, SHADER ERROR or Fatal error. line, no check failed
and every expected check passed.

.EXAMPLE
pwsh -NoProfile -File tools/gate.ps1 run --no-markers --log .tmp/editor-checks.log --slot heavy --timeout 1200 --
  pwsh -NoProfile -File godot/editor-checks.ps1
#>
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# A step's non-zero status is this script's to report, not a throw.
$PSNativeCommandUseErrorActionPreference = $false

Import-Module (Join-Path $PSScriptRoot 'Harness.psm1') -Force

$godot = if ($env:GODOT_PATH) { $env:GODOT_PATH } elseif ($env:GODOT_BIN) { $env:GODOT_BIN } else {
    throw 'editor-checks.ps1: GODOT_PATH or GODOT_BIN must name a Godot 4.7 or 4.8 .NET console binary'
}

$project = $PSScriptRoot
$repo = Split-Path $project -Parent
$root = Join-Path $repo '.tmp/editor-checks'
$run = Join-Path $root 'run'
$results = Join-Path $root 'results'
$resultsFile = Join-Path $results 'results.txt'
$runProject = Join-Path $run 'godot'
$outArg = '--out=' + $results.Replace('\', '/') + '/'
$sources = Join-Path $repo 'tools/editor-checks'
$expectedChecks = 24
$editorCeilingSeconds = @{ run = 600; reopen = 420 }

function Copy-Tree {
    param(
        [Parameter(Mandatory)][string] $Source,
        [Parameter(Mandatory)][string] $Destination,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Skip,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $TopSkip
    )
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $Source -Force) {
        if ($Skip -contains $item.Name -or $TopSkip -contains $item.Name) {
            continue
        }
        $target = Join-Path $Destination $item.Name
        if ($item.PSIsContainer) {
            Copy-Tree $item.FullName $target $Skip @()
        }
        else {
            Copy-Item -LiteralPath $item.FullName -Destination $target
        }
    }
}

function Set-RunProjectSettings {
    param([Parameter(Mandatory)][string] $Path)
    $text = [IO.File]::ReadAllText($Path)
    $enabledLine = '(?m)^enabled=PackedStringArray\((.*?)\)(\r?)$'
    if ($text -notmatch $enabledLine) {
        throw "editor-checks.ps1: $Path has no editor_plugins/enabled line"
    }
    $text = $text -replace $enabledLine, 'enabled=PackedStringArray($1, "res://addons/editor_checks/plugin.cfg")$2'
    [IO.File]::WriteAllText($Path, $text)
}

function Read-EditorErrors {
    param(
        [Parameter(Mandatory)][Diagnostics.Process] $Process,
        [Parameter(Mandatory)][DateTime] $Deadline
    )
    $errors = [System.Collections.Generic.List[object]]::new()
    $printed = 0
    $read = $Process.StandardError.ReadLineAsync()
    $emptySliceAfterExit = $false
    while ($true) {
        $left = [int][Math]::Max(0, ($Deadline - [DateTime]::UtcNow).TotalMilliseconds)
        if (-not $read.Wait([Math]::Min($left, 1000))) {
            if (-not $Process.HasExited) {
                $emptySliceAfterExit = $false
                if ($left -eq 0) {
                    return [pscustomobject]@{ Errors = $errors; TimedOut = $true; PrintedLines = $printed }
                }
                continue
            }
            # A line printed before the editor's exit completes the read within a slice, so two empty slices after
            # the exit mean nothing more of its output is coming, even when another process holds the pipe open.
            if ($emptySliceAfterExit) {
                return [pscustomobject]@{ Errors = $errors; TimedOut = $false; PrintedLines = $printed }
            }
            $emptySliceAfterExit = $true
            continue
        }
        $line = $read.Result
        if ($null -eq $line) {
            return [pscustomobject]@{ Errors = $errors; TimedOut = $false; PrintedLines = $printed }
        }
        $printed++
        $emptySliceAfterExit = $false
        [Console]::Error.WriteLine($line)
        # Get-EngineErrorKind (Harness.psm1) names the lines that fail the run.
        $kind = Get-EngineErrorKind -Line $line
        if ($null -ne $kind) {
            $errors.Add([pscustomobject]@{ Kind = $kind; Line = $line })
        }
        $read = $Process.StandardError.ReadLineAsync()
    }
}

# The length of results.txt, 0 when the file does not exist yet.
function Get-ResultsLength {
    if (-not (Test-Path -LiteralPath $resultsFile)) {
        return 0
    }
    return (Get-Item -LiteralPath $resultsFile).Length
}

# Runs one editor start: prints STEP editor-<mode>, starts Godot, pumps its error stream, reports its exit or hang,
# prints its engine errors, and returns whether it passed, its exit code, how many error-stream lines it printed and
# whether the hang guard killed it.
function Invoke-EditorStart {
    param([Parameter(Mandatory)][string] $Mode)
    $ceiling = $editorCeilingSeconds[$Mode]
    [Console]::Out.WriteLine("STEP editor-$Mode")
    $info = [Diagnostics.ProcessStartInfo]::new($godot)
    $info.UseShellExecute = $false
    # Standard output stays inherited; the error stream is captured so the engine's error lines can fail the run.
    $info.RedirectStandardError = $true
    # Godot writes UTF-8; naming it keeps text off the console code page.
    $info.StandardErrorEncoding = [System.Text.UTF8Encoding]::new($false)
    foreach ($argument in @('--path', $runProject, '--editor', '--', "--xscn-editor-checks=$Mode", $outArg)) {
        $info.ArgumentList.Add($argument)
    }
    $deadline = [DateTime]::UtcNow.AddSeconds($ceiling)
    $process = [Diagnostics.Process]::Start($info)
    try {
        $pumped = Read-EditorErrors -Process $process -Deadline $deadline
        if ($pumped.TimedOut) {
            $process.Kill($true)
            $process.WaitForExit()
            [Console]::Out.WriteLine("STEP editor-$Mode killed: still running after the $ceiling s hang guard")
        }
        else {
            $process.WaitForExit()
            [Console]::Out.WriteLine("STEP editor-$Mode exit $($process.ExitCode)")
        }
        $exitCode = $process.ExitCode
        $engineErrors = $pumped.Errors
        if ($engineErrors.Count -gt 0) {
            [Console]::Out.WriteLine("STEP editor-$Mode engine errors: $($engineErrors.Count)")
            foreach ($engineError in $engineErrors) {
                [Console]::Out.WriteLine("ENGINE-ERROR editor-$Mode $($engineError.Kind) $($engineError.Line)")
            }
        }
        $passed = (-not $pumped.TimedOut) -and $engineErrors.Count -eq 0 -and $exitCode -eq 0
        return [pscustomobject]@{
            Passed = $passed; ExitCode = $exitCode; PrintedLines = $pumped.PrintedLines; TimedOut = $pumped.TimedOut
        }
    }
    finally {
        $process.Dispose()
    }
}

# Whether an editor start is a silent start-up crash: the hang guard did not kill it, results.txt is the length it had
# before the start, and Test-GodotStartupCrash holds. The editor's standard output is inherited and cannot be counted,
# so the untouched results file stands in for having printed nothing.
function Test-SilentEditorStart {
    param(
        [Parameter(Mandatory)] $Start,
        [Parameter(Mandatory)][long] $ResultsLength
    )
    if ($Start.TimedOut -or (Get-ResultsLength) -ne $ResultsLength) {
        return $false
    }
    return Test-GodotStartupCrash -ExitCode $Start.ExitCode -PrintedLines $Start.PrintedLines
}

# Runs one editor start and, when it died in Godot's own Windows start-up before printing anything, starts it once
# more with its own full deadline; a second such start prints the twice line and fails the run. The editor's standard
# output is inherited and cannot be counted, so the untouched results file stands in for it.
function Invoke-Editor {
    param([Parameter(Mandatory)][string] $Mode)
    $before = Get-ResultsLength
    $start = Invoke-EditorStart -Mode $Mode
    if (-not (Test-SilentEditorStart -Start $start -ResultsLength $before)) {
        return $start.Passed
    }
    Write-GodotStartupCrash -Name "editor-$Mode"
    $start = Invoke-EditorStart -Mode $Mode
    if (Test-SilentEditorStart -Start $start -ResultsLength $before) {
        Write-GodotStartupCrash -Name "editor-$Mode" -Twice
    }
    return $start.Passed
}

if (Test-Path -LiteralPath $root) {
    Remove-Item -LiteralPath $root -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $run, $results | Out-Null

# Left out at the project's top only: compare.ps1's gitignored copies (cases/ and the helper scripts), and the headless
# checks in checks/, which the editor never runs; a name skipped at every depth would also drop deeper folders so named.
$godotTopSkip = @('cases', 'checks', 'holder.gd', 'holder.gd.uid', 'quoted.gd', 'quoted.gd.uid', 'tagged.gd', 'tagged.gd.uid')
Copy-Tree $project $runProject @('.godot', 'bin', 'obj') $godotTopSkip
Copy-Tree (Join-Path $repo 'src') (Join-Path $run 'src') @('bin', 'obj') @()
Copy-Tree (Join-Path $repo 'metadata') (Join-Path $run 'metadata') @() @()
Copy-Tree (Join-Path $sources 'addons/editor_checks') (Join-Path $runProject 'addons/editor_checks') @() @()
Copy-Tree (Join-Path $sources 'fixtures') (Join-Path $runProject 'fixtures') @() @()
Set-RunProjectSettings (Join-Path $runProject 'project.godot')

$built = Invoke-EngineBuild -Godot $godot -Csproj (Join-Path $runProject 'GodotXaml.Addon.csproj')
try {
    if ($built) {
        Enter-HarnessTurn
    }

    # The first scan of a fresh project runs before the C# global classes register, so .xscn and .xres files get no uid
    # (docs/DECISIONS.md, "The addon registers from C#, as global classes"); the second scan has the classes.
    $prepared = $built -and
        (Invoke-GodotStep -Godot $godot -Name import -Arguments @('--headless', '--path', $runProject, '--import')) -and
        (Invoke-GodotStep -Godot $godot -Name reimport -Arguments @('--headless', '--path', $runProject, '--import'))

    $editorsPassed = $false
    if ($prepared) {
        $ran = Invoke-Editor 'run'
        $reopened = Invoke-Editor 'reopen'
        $editorsPassed = $ran -and $reopened
    }

    $lines = if (Test-Path -LiteralPath $resultsFile) { @(Get-Content -LiteralPath $resultsFile) } else { @() }
    [Console]::Out.WriteLine('--- results.txt')
    $lines | ForEach-Object { [Console]::Out.WriteLine($_) }
    $passes = @($lines | Where-Object { $_ -match '^CHECK \S+ PASS$' }).Count
    $fails = @($lines | Where-Object { $_ -match '^CHECK \S+ FAIL' }).Count
    $allPassed = $editorsPassed -and $fails -eq 0 -and $passes -eq $expectedChecks
    [Console]::Out.WriteLine("EDITOR-CHECKS passed $passes, failed $fails, expected $expectedChecks")
    exit $(if ($allPassed) { 0 } else { 1 })
} finally {
    Exit-HarnessTurn
}
