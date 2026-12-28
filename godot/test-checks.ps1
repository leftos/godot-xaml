#requires -Version 7
<#
.SYNOPSIS
Tests godot/checks.ps1, godot/compare.ps1 and godot/export.ps1 against a stub Godot and a stub dotnet: a line the run
writes reaches the script's own output while Godot is still running, so the gate's stall watchdog sees the run progress,
and an import that prints the crash fails the run.

.DESCRIPTION
The stub Godot answers --version as a Godot 4.7.2 and exits 0 for --import, printing the crash when the case gives it
-FatalOnImport. For checks.ps1's scene run it prints CHECK C1 PASS, for compare.ps1's it prints COMPARE stub1 PASS, and
for export.ps1's exports, of a pack or of the templated game, it prints STUB export started. Each holds until the test writes its release file, then
prints the rest of its run: checks and compare end with a passing verdict, export runs its whole preset list. The test
waits for that first line on the script's stdout, fails at once if the script exits first, and only then releases the
stub. The one bound is a hang guard: a passing run never waits it out. Export's exit code is not asserted, because a
stub that omits the presets' expected errors leaves it exiting 1. A case whose stub Godot prints a Fatal error line
after its verdicts expects the script to fail on it and to print a FATAL line naming the step and the line. A stub export
run whose every export prints an "Export .NET Project:" error line expects every EXPORT line to fail naming it and the run
to exit 1. Two cases run export.ps1 -Templated: a stub that writes no game expects EXPORT templated to fail naming the
missing game, and one that writes it but prints an "Export .NET Project:" line expects EXPORT templated to fail naming that
line and the written game not to be started. A stub that prints the crash on its import and exits 0 expects each script to
stop at the import with a FATAL import line. A stub that ends any scene call carrying --quit-after expects a checks or
compare run whose scene call has no frame budget.
Four cases run compare.ps1 against a stub Godot that answers --version with a given line and runs without holding:
under a 4.8 line the run prints the set line with the 4.8 pair count and the summary line with every pair passed; a
line that does not start with major.minor stops the run before its copy; and under a 4.8 line, a 4.8 source without a
golden or a missing tests/fixtures/tscn48 folder stops the run with the script's message. The last four cases check
Harness.psm1 directly: its line judgement against a table of engine error lines and the lines it must leave alone,
its restore of a project's csproj after an editor run (an import, an export flag or the editor flag) rewrote it and
left a backup, including a run that failed after the rewrite, and its rerun of a Godot start that died in its own
Windows start-up before printing anything, with the table for Test-GodotStartupCrash, and its build of a csproj with
the engine's own Godot.NET.Sdk against a stub dotnet, and the turn that lets one harness run at a time have the machine,
held, waited for and freed by child processes. Each case gets its own temp root
and runs its script on a copy of the
tree that script reads (godot/, tests/fixtures/ and the two tools/ projects, with the Godot cache and build output left
out), then asserts the run left the repo's own godot/cases/, fixture scripts and .tmp/export/ exactly as they were. The
assertion snapshots paths a real run also writes, so a real compare or export run in the same checkout while the test
runs fails a case. A failing case does not stop the later ones; the test prints CASE <name> PASS|FAIL <detail> per case
and exits 0 only when every case passed.

.EXAMPLE
pwsh -NoProfile -File tools/gate.ps1 run --log .tmp/test-checks.log --slot light --timeout 900 --
  pwsh -NoProfile -File godot/test-checks.ps1
#>
[CmdletBinding()]
param([int] $HangGuardSeconds = 300)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent

# Builds the stub Godot: imports exit 0 (with -FatalOnImport, an import prints the crash and still exits 0), -Only ends
# any other kind of call, the run prints its first line and flushes it, holds until the test releases it, runs the
# tail, and then, on every call with -Fatal or only on the calls whose arguments match -FatalWhen, prints the .NET
# finalizer crash Godot leaves on its error output before exiting 0. The hold's bound is past the test's hang guard, so
# only the test ends it. With -RewriteCsprojOnEditorRun, an editor run (an import, an export flag or the editor flag)
# rewrites the --path project's csproj the way Godot's editor tools do, keeping the old file in the .old family, and
# exits with -ImportExitCode.
function New-StubGodot {
    param(
        [Parameter(Mandatory)][string] $FirstLine,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Tail,
        [string] $Only = '',
        [switch] $Fatal,
        [string] $FatalWhen = '',
        [switch] $FatalOnImport,
        [switch] $RewriteCsprojOnEditorRun,
        [int] $ImportExitCode = 0
    )
    $template = @'
param()
$all = $args -join ' '
if ($all -eq '--version') { [Console]::Out.WriteLine('4.7.2.stable.mono.stub'); exit 0 }
__IMPORT__
__ONLY__
[Console]::Out.WriteLine('__FIRST__')
[Console]::Out.Flush()
$release = $env:GX_TEST_RELEASE
$deadline = [DateTime]::UtcNow.AddSeconds([int]$env:GX_TEST_HOLD_SECONDS)
while (-not (Test-Path -LiteralPath $release) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 100 }
__TAIL__
__FATAL__
exit 0
'@
    # The crash reaches the harness on Godot's error output, which each script merges with 2>&1.
    $crashLines = "    [Console]::Error.WriteLine('Fatal error. 0xC0000005')`n" +
        "    [Console]::Error.WriteLine('   at Godot.GodotObject.Finalize()')"
    $importLine = "if (`$all -match '--import') { exit 0 }"
    if ($FatalOnImport) {
        $importLine = "if (`$all -match '--import') {`n" + $crashLines + "`n    exit 0`n}"
    }
    if ($RewriteCsprojOnEditorRun) {
        # The backup goes to the first free name of Godot's .old family, so one the run found survives it.
        $importLine = @'
$editorArguments = @('--import', '--export-release', '--export-debug', '--export-pack', '--export-patch', '-e', '--editor')
if (@($args | Where-Object { $editorArguments -ccontains $_ }).Count -gt 0) {
    $pathIndex = [array]::IndexOf($args, '--path')
    if ($pathIndex -ge 0 -and $pathIndex + 1 -lt $args.Count) {
        $csproj = @(Get-ChildItem -LiteralPath $args[$pathIndex + 1] -Filter '*.csproj' -File -Force | Select-Object -First 1)
        if ($csproj.Count -gt 0) {
            $backup = $csproj[0].FullName + '.old'
            $attempt = 1
            while ((Test-Path -LiteralPath $backup) -and $attempt -le 5) {
                $backup = $csproj[0].FullName + ".old.$attempt"
                $attempt++
            }
            Copy-Item -LiteralPath $csproj[0].FullName -Destination $backup -Force
            $text = Get-Content -LiteralPath $csproj[0].FullName -Raw
            Set-Content -LiteralPath $csproj[0].FullName -NoNewline `
                -Value ($text -replace 'Godot\.NET\.Sdk/4\.7\.2', 'Godot.NET.Sdk/4.8.0')
        }
    }
    exit __IMPORT_EXIT__
}
'@
        $importLine = $importLine.Replace('__IMPORT_EXIT__', "$ImportExitCode")
    }
    $template = $template.Replace('__ONLY__', $Only).Replace('__FIRST__', $FirstLine).Replace('__IMPORT__', $importLine)
    $fatalLines = ''
    if ($Fatal -or $FatalWhen) {
        $when = '$true'
        if ($FatalWhen) { $when = "`$all -match '$FatalWhen'" }
        $fatalLines = "if ($when) {`n" + $crashLines + "`n}"
    }
    return $template.Replace('__TAIL__', $Tail).Replace('__FATAL__', $fatalLines)
}

# Waits for the first line on the child's stdout; returns whether it arrived, the read still pending when it did not, and
# the failure that says why, with the lines printed before it.
function Wait-GodotLine {
    param(
        [Parameter(Mandatory)] $Process,
        [Parameter(Mandatory)][string] $FirstLine,
        [Parameter(Mandatory)][int] $GuardSeconds
    )
    $printed = [System.Collections.Generic.List[string]]::new()
    $read = $Process.StandardOutput.ReadLineAsync()
    $guard = [DateTime]::UtcNow.AddSeconds($GuardSeconds)
    while ($true) {
        $left = [int][Math]::Max(0, ($guard - [DateTime]::UtcNow).TotalMilliseconds)
        if (-not $read.Wait($left)) {
            $detail = "hung: $FirstLine had not reached the script's output after $GuardSeconds s while the stub " +
                "Godot was still running; it had printed: $($printed -join ' | ')"
            return [pscustomobject]@{ Seen = $false; Read = $read; Printed = $printed; Detail = $detail }
        }
        $line = $read.Result
        if ($null -eq $line) {
            $exit = if ($Process.WaitForExit(5000)) { $Process.ExitCode } else { 'unknown' }
            return [pscustomobject]@{
                Seen = $false; Read = $null; Printed = $printed
                Detail = "the script ended before $FirstLine reached its output (exit $exit)"
            }
        }
        $printed.Add($line)
        if ($line -eq $FirstLine) {
            return [pscustomobject]@{ Seen = $true; Read = $null; Printed = $printed; Detail = $null }
        }
        $read = $Process.StandardOutput.ReadLineAsync()
    }
}

# Releases the stub, ends the child if it overruns the guard, and returns its exit status with its whole stdout: the lines
# read while waiting, then the rest, which is read concurrently so a run printing past the pipe's buffer never blocks.
function Complete-GodotRun {
    param(
        [Parameter(Mandatory)] $Process,
        [Parameter(Mandatory)] $Wait,
        [Parameter(Mandatory)][string] $Release,
        [Parameter(Mandatory)][int] $GuardSeconds
    )
    $rest = $null
    $notEnded = $false
    # With the awaited line seen nothing reads the stream, so the rest is read from now on, before the release: a run
    # prints several KB more and would block on a full pipe while this waits for its exit.
    if ($Wait.Seen) { $rest = $Process.StandardOutput.ReadToEndAsync() }
    New-Item -ItemType File -Force $Release | Out-Null
    if (-not $Process.WaitForExit($GuardSeconds * 1000)) {
        $notEnded = $true
        $Process.Kill($true)
        $null = $Process.WaitForExit()
    }
    $tail = ''
    if ($null -ne $rest) {
        $tail = $rest.GetAwaiter().GetResult()
    } else {
        # The hung path's line read is still pending; awaiting it finishes the drain, and ReadToEnd takes what is past it.
        $pending = if ($null -ne $Wait.Read) { $Wait.Read.GetAwaiter().GetResult() } else { $null }
        if ($null -ne $pending) { $tail = $pending + "`n" + $Process.StandardOutput.ReadToEnd() }
    }
    $printed = @($Wait.Printed)
    $text = if ($printed.Count -gt 0) { ($printed -join "`n") + "`n" + $tail } else { $tail }
    return [pscustomobject]@{ Text = $text; Exit = $Process.ExitCode; Hung = $notEnded }
}

# Records what the case's -Expect names: a clean exit, a run whose Godot printed a Fatal error line (which must fail and
# name the line), a full export run of seven export calls and one DONE line, a run whose export printed an
# "Export .NET Project:" error in every export, or a templated export that wrote no game.
function Add-ExpectationFailures {
    param(
        [Parameter(Mandatory)][string] $Expect,
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Stderr,
        [Parameter(Mandatory)] $Failures,
        [AllowEmptyCollection()][string[]] $FatalSteps = @(),
        [int] $PassExports = 0,
        [AllowEmptyCollection()][string[]] $FatalVerdicts = @(),
        [AllowEmptyCollection()][string[]] $AbsentLines = @(),
        [AllowEmptyCollection()][string[]] $ExportDotNetVerdicts = @(),
        [AllowEmptyString()][string] $ExportDotNetLine = ''
    )
    $lines = @($Run.Text -split '\r?\n')
    foreach ($absent in $AbsentLines) {
        if ($lines -ccontains $absent) {
            $Failures.Add("$Script printed '$absent', which must not run after the failure before it")
        }
    }
    if ($Expect -eq 'CleanExit') {
        Add-CleanExitFailures -Script $Script -Run $Run -Stderr $Stderr -Failures $Failures
    } elseif ($Expect -eq 'FatalExit') {
        Add-FatalExitFailures -Script $Script -Run $Run -Stderr $Stderr -FatalSteps $FatalSteps -Failures $Failures
        Add-FatalVerdictFailures -Script $Script -Run $Run -PassExports $PassExports -FatalVerdicts $FatalVerdicts `
            -Failures $Failures
    } elseif ($Expect -eq 'ExportDotNetFailed') {
        Add-ExportDotNetErrorFailures -Script $Script -Run $Run -Stderr $Stderr -ErrorLine $ExportDotNetLine `
            -Verdicts $ExportDotNetVerdicts -Failures $Failures
    } elseif ($Expect -eq 'NoGame') {
        Add-NoGameFailures -Script $Script -Run $Run -Stderr $Stderr -Failures $Failures
    } else {
        Add-FullExportFailures -Script $Script -Run $Run -Failures $Failures
    }
}

# Records whether a run expected to exit cleanly did: exit 0, every expected line passing.
function Add-CleanExitFailures {
    param(
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Stderr,
        [Parameter(Mandatory)] $Failures
    )
    if ($Run.Exit -ne 0) {
        $Failures.Add("$Script exited $($Run.Exit) for a stub run where every expected line passed: $Stderr")
    }
}

# Records whether a full export run's stub Godot was called once per export and the script printed one DONE line.
function Add-FullExportFailures {
    param(
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)] $Failures
    )
    $lines = @($Run.Text -split '\r?\n')
    $started = @($lines | Where-Object { $_ -eq 'STUB export started' }).Count
    if ($started -ne 7) {
        $Failures.Add("$Script printed STUB export started $started time(s) where its seven exports call Godot once each")
    }
    $done = @($lines | Where-Object { $_ -match '^DONE \d+/\d+$' }).Count
    if ($done -ne 1) {
        $Failures.Add("$Script printed $done DONE line(s) where a run reaching its end prints exactly one")
    }
}

# Records how a run whose export printed an "Export .NET Project:" error in every export misses the case's expectations:
# exit status 1, and one FAIL line per export verdict naming that line.
function Add-ExportDotNetErrorFailures {
    param(
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Stderr,
        [Parameter(Mandatory)][string] $ErrorLine,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Verdicts,
        [Parameter(Mandatory)] $Failures
    )
    if ($Run.Exit -ne 1) {
        $Failures.Add("$Script exited $($Run.Exit) for a stub Godot whose export reported an " +
            "'Export .NET Project:' error in every export, where 1 is right: $Stderr")
    }
    $lines = @($Run.Text -split '\r?\n')
    foreach ($verdict in $Verdicts) {
        $want = "$verdict FAIL $ErrorLine"
        $failed = @($lines | Where-Object { $_ -ceq $want }).Count
        if ($failed -ne 1) {
            $Failures.Add("$Script printed $failed line(s) '$want' where one must be there")
        }
    }
}

# Records how a templated export that wrote no game misses the case's expectations: exit status 1, one EXPORT line naming
# the missing game, and a DONE line that passes none of the export and the nine game checks.
function Add-NoGameFailures {
    param(
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Stderr,
        [Parameter(Mandatory)] $Failures
    )
    if ($Run.Exit -ne 1) {
        $Failures.Add("$Script exited $($Run.Exit) for a stub Godot that wrote no game, where 1 is right: $Stderr")
    }
    $lines = @($Run.Text -split '\r?\n')
    $named = @($lines | Where-Object { $_ -cmatch '^EXPORT templated FAIL no game at .*game\.exe$' }).Count
    if ($named -ne 1) {
        $Failures.Add("$Script printed $named line(s) 'EXPORT templated FAIL no game at <path>' where one must be there")
    }
    if ($lines -cnotcontains 'DONE 0/10') {
        $Failures.Add("$Script printed no line 'DONE 0/10' for a templated export that wrote no game")
    }
}

# Records how a run expected to fail on Godot's Fatal error line misses that expectation: a non-zero exit and a FATAL
# line naming one of the steps and the Fatal line itself.
function Add-FatalExitFailures {
    param(
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Stderr,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $FatalSteps,
        [Parameter(Mandatory)] $Failures
    )
    $lines = @($Run.Text -split '\r?\n')
    # Godot exits 0 here, so only the line itself can fail the run.
    if ($Run.Exit -eq 0) {
        $Failures.Add("$Script exited 0 for a stub Godot that printed a Fatal error line: $Stderr")
    }
    $fatal = @($lines | Where-Object { $_ -cmatch '^FATAL ' })
    if ($fatal.Count -eq 0) {
        $Failures.Add("$Script printed no FATAL line naming Godot's fatal error: $Stderr")
    }
    foreach ($line in $fatal) {
        Add-FatalLineFailures -Script $Script -Line $line -Steps $FatalSteps -Failures $Failures
    }
}

# Records how one FATAL line misses its step name or Godot's fatal error line.
function Add-FatalLineFailures {
    param(
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)][string] $Line,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Steps,
        [Parameter(Mandatory)] $Failures
    )
    $named = $false
    foreach ($step in $Steps) {
        if ($Line -cmatch "^FATAL $step ") { $named = $true }
    }
    if (-not $named) {
        $Failures.Add("$Script's FATAL line names none of the steps ($($Steps -join ', ')): $Line")
    }
    if (-not $Line.Contains('Fatal error. 0xC0000005')) {
        $Failures.Add("$Script's FATAL line does not name the Godot line it fails on: $Line")
    }
}

# Records how the verdict lines of a run that failed on Godot's Fatal error line miss the expectations: the exports the
# fatal call did not touch still pass, and every verdict a fatal call owns fails naming it instead of the line the stub
# printed.
function Add-FatalVerdictFailures {
    param(
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)][int] $PassExports,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $FatalVerdicts,
        [Parameter(Mandatory)] $Failures
    )
    $lines = @($Run.Text -split '\r?\n')
    $passes = @($lines | Where-Object { $_ -cmatch '^EXPORT \S+ PASS$' }).Count
    if ($passes -ne $PassExports) {
        $Failures.Add("$Script printed $passes passing EXPORT line(s) where $PassExports should pass")
    }
    foreach ($verdict in $FatalVerdicts) {
        $failed = @($lines | Where-Object { $_ -cmatch "^$verdict FAIL Fatal error\. 0xC0000005$" }).Count
        if ($failed -ne 1) {
            $Failures.Add("$Script printed $failed line(s) '$verdict FAIL Fatal error. 0xC0000005' where one must be there")
        }
    }
}

# Removes a case's temp root; a failure is a warning, so it can neither abort the later cases nor hide this one's result.
function Remove-TempRoot {
    param([Parameter(Mandatory)][string] $Path)
    if (-not (Test-Path -LiteralPath $Path)) { return }
    try {
        Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction Stop
    } catch {
        [Console]::Error.WriteLine("test-checks.ps1: could not remove ${Path}: $($_.Exception.Message)")
    }
}

# Prints the case's one line and returns whether it passed; a case that does not assert the exit code says so in a FAIL.
function Write-CaseResult {
    param(
        [Parameter(Mandatory)][string] $Case,
        [Parameter(Mandatory)] $Failures,
        [AllowEmptyString()][string] $Note = ''
    )
    if ($Failures.Count -eq 0) {
        [Console]::Out.WriteLine("CASE $Case PASS")
        return $true
    }
    $detail = if ($Note) { "$($Failures -join '; '); $Note" } else { $Failures -join '; ' }
    [Console]::Out.WriteLine("CASE $Case FAIL $detail")
    return $false
}

# Copies a folder tree, leaving out the named folders at any depth: a Godot project's own cache and a build's output.
function Copy-Tree {
    param(
        [Parameter(Mandatory)][string] $Source,
        [Parameter(Mandatory)][string] $Destination,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Skip
    )
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $Source -Force) {
        if ($Skip -contains $item.Name) {
            continue
        }
        $target = Join-Path $Destination $item.Name
        if ($item.PSIsContainer) {
            Copy-Tree $item.FullName $target $Skip
        }
        else {
            Copy-Item -LiteralPath $item.FullName -Destination $target
        }
    }
}

# Lays out a throwaway copy of the tree the scripts read and returns its godot/ folder. Every path a script uses
# derives from its own $PSScriptRoot, so the copied script relocates the whole run: godot/, the fixtures and the two
# tools/ projects the compare and export runs read.
function New-RepoCopy {
    param([Parameter(Mandatory)][string] $Repo, [Parameter(Mandatory)][string] $Destination)
    $skip = @('.godot', 'bin', 'obj')
    foreach ($relative in @('godot', 'tests/fixtures', 'tools/scene-fixtures', 'tools/export-probe')) {
        $source = Join-Path $Repo $relative
        if (-not (Test-Path -LiteralPath $source)) {
            throw "test-checks.ps1: $source is missing, so the copy cannot run $relative"
        }
        Copy-Tree -Source $source -Destination (Join-Path $Destination $relative) -Skip $skip
    }
    return (Join-Path $Destination 'godot')
}

# The number of CHECK lines the checks scene is expected to print, read from the script under test's own
# $expectedChecks line; $null when the line is not there.
function Get-ExpectedChecks {
    param([Parameter(Mandatory)][string] $ScriptPath)
    if (-not (Test-Path -LiteralPath $ScriptPath)) {
        return $null
    }
    foreach ($line in Get-Content -LiteralPath $ScriptPath) {
        $match = [regex]::Match($line, '^\$expectedChecks\s*=\s*(\d+)\s*$')
        if ($match.Success) {
            return [int]$match.Groups[1].Value
        }
    }
    return $null
}

# One line describing a file a run must not rewrite: its path, size, creation and last-write time, and content hash.
function Get-FileState {
    param([Parameter(Mandatory)][System.IO.FileInfo] $File)
    $hash = (Get-FileHash -LiteralPath $File.FullName -Algorithm SHA256).Hash
    return "$($File.FullName) $($File.Length) created $($File.CreationTimeUtc.Ticks) written $($File.LastWriteTimeUtc.Ticks) sha256 $hash"
}

# What a case's run must leave alone in the real tree: each watched folder's own times, every file under the two
# folders a real run rewrites, the addon's csproj and its backup files, and the fixture scripts a compare run replaces,
# each with its path, size, creation and last-write time and content hash, or an entry saying it is absent. godot/ is
# watched for its own times because a compare run replaces its fixture scripts in place: copying keeps their
# last-write time, the content is unchanged, and NTFS restores the creation time of a name re-created in the same folder
# within seconds, so only the folder shows it.
function Get-RealState {
    param([Parameter(Mandatory)][string] $Repo)
    $state = [System.Collections.Generic.List[string]]::new()
    foreach ($relative in @('godot', 'godot/cases', '.tmp/export')) {
        $folder = Join-Path $Repo $relative
        if (-not (Test-Path -LiteralPath $folder)) {
            $state.Add("$folder <absent>")
            continue
        }
        $folderItem = Get-Item -LiteralPath $folder
        $state.Add("$folder <present> created $($folderItem.CreationTimeUtc.Ticks) written $($folderItem.LastWriteTimeUtc.Ticks)")
    }
    foreach ($relative in @('godot/cases', '.tmp/export')) {
        $folder = Join-Path $Repo $relative
        if (-not (Test-Path -LiteralPath $folder)) {
            continue
        }
        foreach ($file in @(Get-ChildItem -LiteralPath $folder -File -Recurse | Sort-Object FullName)) {
            $state.Add((Get-FileState -File $file))
        }
    }
    foreach ($name in @('GodotXaml.Addon.csproj', 'holder.gd', 'holder.gd.uid', 'quoted.gd', 'quoted.gd.uid', 'tagged.gd', 'tagged.gd.uid')) {
        $file = Join-Path $Repo "godot/$name"
        if (Test-Path -LiteralPath $file) {
            $state.Add((Get-FileState -File (Get-Item -LiteralPath $file)))
        } else {
            $state.Add("$file <absent>")
        }
    }
    # A Godot editor run leaves the backup files of a csproj it rewrites; one here says a run leaked into the tree.
    foreach ($backup in @(Get-ChildItem -LiteralPath (Join-Path $Repo 'godot') -Filter '*.csproj.old*' -File | Sort-Object FullName)) {
        $state.Add((Get-FileState -File $backup))
    }
    return $state
}

# Names the real-tree entries that differ between two states, or returns $null when the run left every one as it was.
function Get-RealStateChange {
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Before,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $After
    )
    $changes = @(Compare-Object -ReferenceObject $Before -DifferenceObject $After)
    if ($changes.Count -eq 0) {
        return $null
    }
    return (@($changes | ForEach-Object {
                if ($_.SideIndicator -eq '=>') { "now $($_.InputObject)" } else { "was $($_.InputObject)" }
            }) -join '; ')
}

# Runs one script against its stub Godot and waits for the first line; prints the case's result and returns whether it
# passed.
function Test-LinesReachTheOutputWhileGodotRuns {
    param(
        [Parameter(Mandatory)][string] $Case,
        [Parameter(Mandatory)][string] $Repo,
        [Parameter(Mandatory)][string] $Script,
        [Parameter(Mandatory)][string] $StubGodot,
        [Parameter(Mandatory)][string] $FirstLine,
        [Parameter(Mandatory)][ValidateSet('CleanExit', 'FatalExit', 'FullExport', 'ExportDotNetFailed', 'NoGame')][string] $Expect,
        [AllowEmptyCollection()][string[]] $ScriptArguments = @(),
        [AllowEmptyCollection()][string[]] $FatalSteps = @(),
        [int] $PassExports = 0,
        [AllowEmptyCollection()][string[]] $FatalVerdicts = @(),
        [switch] $ChecksCount,
        [AllowEmptyCollection()][string[]] $AbsentLines = @(),
        [AllowEmptyCollection()][string[]] $ExportDotNetVerdicts = @(),
        [AllowEmptyString()][string] $ExportDotNetLine = ''
    )

    $root = Join-Path ([System.IO.Path]::GetTempPath()) ("gx-test-checks-" + [guid]::NewGuid().ToString('N'))
    $stubs = Join-Path $root 'bin'
    $release = Join-Path $root 'release'
    $failures = [System.Collections.Generic.List[string]]::new()
    $process = $null
    $stderr = $null
    $stderrText = $null
    $wait = $null
    $run = $null
    $stateBefore = Get-RealState -Repo $Repo
    try {
        # The script runs on a copy of the tree it reads, so the run cannot rewrite the repo's own files.
        $copyProject = New-RepoCopy -Repo $Repo -Destination (Join-Path $root 'repo')
        if ($ChecksCount) {
            $expected = Get-ExpectedChecks -ScriptPath (Join-Path $copyProject $Script)
            if ($null -eq $expected) {
                $failures.Add("$Script has no '`$expectedChecks = <n>' line, so the stub's CHECK tail cannot be sized")
                $expected = 0
            }
            elseif ($expected -lt 1) {
                $failures.Add("$Script's '`$expectedChecks' line is $expected, below the 1 the stub's CHECK tail needs")
            }
            $StubGodot = $StubGodot.Replace('__EXPECTED_CHECKS__', "$expected")
        }
        New-Item -ItemType Directory -Force $stubs | Out-Null
        # A build that does nothing: each script resolves dotnet from PATH, and this folder comes first.
        Set-Content -LiteralPath (Join-Path $stubs 'dotnet.cmd') -Value "@exit /b 0`r`n" -NoNewline
        Set-Content -LiteralPath (Join-Path $stubs 'godot-stub.ps1') -Value $StubGodot
        $godotCmd = "@pwsh -NoProfile -File `"%~dp0godot-stub.ps1`" %*`r`n@exit /b %ERRORLEVEL%`r`n"
        Set-Content -LiteralPath (Join-Path $stubs 'godot.cmd') -Value $godotCmd -NoNewline

        $psi = [System.Diagnostics.ProcessStartInfo]::new('pwsh')
        foreach ($a in @('-NoProfile', '-File', (Join-Path $copyProject $Script)) + $ScriptArguments) { $psi.ArgumentList.Add($a) }
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.UseShellExecute = $false
        $psi.Environment['GODOT_PATH'] = Join-Path $stubs 'godot.cmd'
        $psi.Environment['GODOT_BIN'] = ''
        $psi.Environment['PATH'] = $stubs + [System.IO.Path]::PathSeparator + $env:PATH
        $psi.Environment['GX_TEST_RELEASE'] = $release
        $psi.Environment['GX_TEST_HOLD_SECONDS'] = [string]($HangGuardSeconds * 2)
        # A stub run must not wait for a real harness run's turn.
        $psi.Environment['GX_HARNESS_LOCK_DIR'] = $root

        $process = [System.Diagnostics.Process]::Start($psi)
        $stderr = $process.StandardError.ReadToEndAsync()
        $wait = Wait-GodotLine -Process $process -FirstLine $FirstLine -GuardSeconds $HangGuardSeconds
    } finally {
        if ($null -ne $process) {
            # A throw before the wait returned still releases and stops the child.
            if ($null -eq $wait) {
                $wait = [pscustomobject]@{ Seen = $false; Read = $null; Printed = @(); Detail = $null }
            }
            $run = Complete-GodotRun -Process $process -Wait $wait -Release $release -GuardSeconds $HangGuardSeconds
        }
        if ($null -ne $stderr) {
            $null = $stderr.Wait()
            $stderrText = $stderr.Result
        }
        Remove-TempRoot -Path $root
    }

    $stateChange = Get-RealStateChange -Before $stateBefore -After (Get-RealState -Repo $Repo)
    if ($null -ne $stateChange) {
        $failures.Add("the run rewrote the real tree (godot/cases/, .tmp/export/, the fixture scripts, the addon's csproj): $stateChange")
    }
    if ($null -ne $run) {
        if ($null -ne $wait.Detail) { $failures.Add($wait.Detail) }
        if ($run.Hung) { $failures.Add("hung: $Script had not ended $HangGuardSeconds s after the stub Godot was released") }
        Add-ExpectationFailures -Expect $Expect -Script $Script -Run $run -Stderr $stderrText -Failures $failures `
            -FatalSteps $FatalSteps -PassExports $PassExports -FatalVerdicts $FatalVerdicts -AbsentLines $AbsentLines `
            -ExportDotNetVerdicts $ExportDotNetVerdicts -ExportDotNetLine $ExportDotNetLine
    }
    $note = if ($Expect -eq 'FullExport') {
        "$Script's exit code is not asserted: the stub Godot does not emulate every expected error, so the script " +
            'exits 1 by design'
    } else {
        ''
    }
    return (Write-CaseResult -Case $Case -Failures $failures -Note $note)
}

# Records how the compare run's exit status and output miss the case's expectations: the exit code, every line of
# -Lines printed and no line of -AbsentLines printed.
function Add-CompareOutputFailures {
    [CmdletBinding(PositionalBinding = $false)]
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][AllowEmptyString()][string[]] $Output,
        [Parameter(Mandatory)][int] $ExitCode,
        [Parameter(Mandatory)][int] $ExpectExit,
        [Parameter(Mandatory)][string[]] $Lines,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]] $AbsentLines,
        [Parameter(Mandatory)] $Failures
    )
    if ($ExitCode -ne $ExpectExit) {
        $Failures.Add("compare.ps1 exited $ExitCode, not ${ExpectExit}: $($Output -join ' | ')")
    }
    foreach ($line in $Lines) {
        if ($Output -cnotcontains $line) { $Failures.Add("compare.ps1 did not print '$line': $($Output -join ' | ')") }
    }
    foreach ($line in $AbsentLines) {
        if ($Output -ccontains $line) { $Failures.Add("compare.ps1 printed '$line'") }
    }
}

# Runs compare.ps1 on a copy of the tree against a stub Godot that answers --version with the line and passes every
# expected pair at once; -Prepare, when given, is called first with the copy's root to change its tree. The case passes
# when the script exits with -ExpectExit, its output holds every line of -Lines and none of -AbsentLines; prints the
# case's result and returns whether it passed.
function Test-CompareVersion {
    [CmdletBinding(PositionalBinding = $false)]
    param(
        [Parameter(Mandatory)][string] $Case,
        [Parameter(Mandatory)][string] $VersionLine,
        [Parameter(Mandatory)][int] $ExpectExit,
        [Parameter(Mandatory)][string[]] $Lines,
        [AllowEmptyCollection()][string[]] $AbsentLines = @(),
        [scriptblock] $Prepare = $null
    )
    $root = Join-Path ([System.IO.Path]::GetTempPath()) ("gx-test-checks-" + [guid]::NewGuid().ToString('N'))
    $stubs = Join-Path $root 'bin'
    $failures = [System.Collections.Generic.List[string]]::new()
    $stateBefore = Get-RealState -Repo $repo
    try {
        $copyProject = New-RepoCopy -Repo $repo -Destination (Join-Path $root 'repo')
        if ($null -ne $Prepare) { & $Prepare (Join-Path $root 'repo') }
        New-Item -ItemType Directory -Force $stubs | Out-Null
        Set-Content -LiteralPath (Join-Path $stubs 'dotnet.cmd') -Value "@exit /b 0`r`n" -NoNewline
        $stub = @'
$all = $args -join ' '
if ($all -eq '--version') { [Console]::Out.WriteLine('__VERSION__'); exit 0 }
if ($all -match '--import') { exit 0 }
$pairs = [int]([regex]::Match($all, '--expected-pairs=(\d+)').Groups[1].Value)
foreach ($n in 1..$pairs) { [Console]::Out.WriteLine("COMPARE stub$n PASS") }
[Console]::Out.WriteLine("DONE $pairs/$pairs")
exit 0
'@
        Set-Content -LiteralPath (Join-Path $stubs 'godot-stub.ps1') -Value $stub.Replace('__VERSION__', $VersionLine)
        $godotCmd = "@pwsh -NoProfile -File `"%~dp0godot-stub.ps1`" %*`r`n@exit /b %ERRORLEVEL%`r`n"
        Set-Content -LiteralPath (Join-Path $stubs 'godot.cmd') -Value $godotCmd -NoNewline

        $psi = [System.Diagnostics.ProcessStartInfo]::new('pwsh')
        foreach ($a in @('-NoProfile', '-File', (Join-Path $copyProject 'compare.ps1'))) { $psi.ArgumentList.Add($a) }
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.UseShellExecute = $false
        $psi.Environment['GODOT_PATH'] = Join-Path $stubs 'godot.cmd'
        $psi.Environment['GODOT_BIN'] = ''
        # A stub run must not wait for a real harness run's turn.
        $psi.Environment['GX_HARNESS_LOCK_DIR'] = $root
        $psi.Environment['PATH'] = $stubs + [System.IO.Path]::PathSeparator + $env:PATH
        $process = [System.Diagnostics.Process]::Start($psi)
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($HangGuardSeconds * 1000)) {
            $process.Kill($true)
            $null = $process.WaitForExit()
            $failures.Add("hung: compare.ps1 had not ended after $HangGuardSeconds s")
        }
        $output = @(($stdout.GetAwaiter().GetResult() + "`n" + $stderr.GetAwaiter().GetResult()) -split '\r?\n')
        Add-CompareOutputFailures -Output $output -ExitCode $process.ExitCode -ExpectExit $ExpectExit -Lines $Lines `
            -AbsentLines $AbsentLines -Failures $failures
    } finally {
        Remove-TempRoot -Path $root
    }
    $stateChange = Get-RealStateChange -Before $stateBefore -After (Get-RealState -Repo $repo)
    if ($null -ne $stateChange) { $failures.Add("the run rewrote the real tree: $stateChange") }
    return (Write-CaseResult -Case $Case -Failures $failures)
}

# Checks Harness.psm1's line judgement against the engine error lines that fail an editor run and the lines that must
# stay informational; a command that throws counts as a wrong row rather than ending the test.
function Test-EngineErrorKinds {
    $failures = [System.Collections.Generic.List[string]]::new()
    Import-Module (Join-Path $repo 'godot/Harness.psm1') -Force
    # A hash literal is case-insensitive, so the rows stay objects: two of the lines differ only by case.
    $table = @(
        [pscustomobject]@{ Line = 'ERROR: something broke'; Kind = 'ERROR' }
        [pscustomobject]@{ Line = 'SCRIPT ERROR: Parse Error'; Kind = 'SCRIPT-ERROR' }
        [pscustomobject]@{ Line = 'SHADER ERROR: bad uniform'; Kind = 'SHADER-ERROR' }
        [pscustomobject]@{ Line = 'Fatal error. 0xC0000005'; Kind = 'FATAL' }
        [pscustomobject]@{ Line = 'Fatal error. Internal CLR error.'; Kind = 'FATAL' }
        [pscustomobject]@{ Line = 'WARNING: a warning'; Kind = $null }
        [pscustomobject]@{ Line = ' Fatal error. 0xC0000005'; Kind = $null }
        [pscustomobject]@{ Line = 'fatal error. 0xC0000005'; Kind = $null }
        [pscustomobject]@{ Line = 'Fatal error 0xC0000005'; Kind = $null }
        [pscustomobject]@{ Line = '   at: some_function (file.cpp:12)'; Kind = $null }
    )
    foreach ($row in $table) {
        $line = $row.Line
        $want = $row.Kind
        try {
            $got = Get-EngineErrorKind -Line $line
        } catch {
            # A call that throws fails its row instead of stopping the later ones.
            $got = "<$($_.Exception.GetType().Name)>"
        }
        if ($got -cne $want) {
            $shown = if ($null -eq $got) { '<none>' } else { $got }
            $wanted = if ($null -eq $want) { '<none>' } else { $want }
            $failures.Add("Get-EngineErrorKind '$line' gave '$shown' where '$wanted' is right")
        }
    }
    return (Write-CaseResult -Case 'EngineErrorLinesAreJudged' -Failures $failures)
}

# Writes a stub Godot under the case's root and returns the godot.cmd that runs it, as a script case's stub folder does.
function New-CaseStubGodot {
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][string] $Stub
    )
    $folder = Join-Path $Root $Name
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    Set-Content -LiteralPath (Join-Path $folder 'godot-stub.ps1') -Value $Stub
    $cmd = "@pwsh -NoProfile -File `"%~dp0godot-stub.ps1`" %*`r`n@exit /b %ERRORLEVEL%`r`n"
    Set-Content -LiteralPath (Join-Path $folder 'godot.cmd') -Value $cmd -NoNewline
    return (Join-Path $folder 'godot.cmd')
}

# Writes a project folder holding one csproj with the given content and returns the folder.
function New-CaseProject {
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Content
    )
    $dir = Join-Path $Root $Name
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Set-Content -LiteralPath (Join-Path $dir 'Probe.csproj') -Value $Content -NoNewline
    return $dir
}

# Adds a failure for each way a run left the project folder different from the csproj the case wrote and the backup
# files it expected to find there, comparing the csproj's bytes.
function Add-CsprojLeftoverFailures {
    param(
        [Parameter(Mandatory)] $Failures,
        [Parameter(Mandatory)][string] $Label,
        [Parameter(Mandatory)][string] $Directory,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Expected,
        [AllowEmptyCollection()][string[]] $ExpectOld = @()
    )
    $csproj = Join-Path $Directory 'Probe.csproj'
    $actual = $null
    if (Test-Path -LiteralPath $csproj) {
        $actual = [IO.File]::ReadAllBytes($csproj)
    }
    $want = [Text.UTF8Encoding]::new($false).GetBytes($Expected)
    if ($null -eq $actual) {
        $Failures.Add("$Label left no csproj where the case wrote one")
    } elseif ([Convert]::ToBase64String($actual) -cne [Convert]::ToBase64String($want)) {
        $Failures.Add("$Label left $($actual.Length) csproj byte(s) where the case's own $($want.Length) are right")
    }
    $old = @(Get-ChildItem -LiteralPath $Directory -Filter '*.csproj.old*' -File -Force | ForEach-Object { $_.Name } | Sort-Object)
    $wantOld = @($ExpectOld | ForEach-Object { Split-Path -Leaf $_ } | Sort-Object)
    if (($old -join ', ') -cne ($wantOld -join ', ')) {
        $Failures.Add("$Label left the csproj backups '$($old -join ', ')' where '$($wantOld -join ', ')' is right")
    }
}

# Writes a fake Godot script that finds the project as Godot does (the --path folder, else the working directory),
# rewrites its csproj the way the editor does, leaves a marker the case can assert, then runs the case's own
# PowerShell; the fake runs in this process, so a throw it makes is the case's to catch.
function New-FakeGodot {
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Then
    )
    $body = @'
param()
$pathIndex = [array]::IndexOf($args, '--path')
$project = (Get-Location).ProviderPath
if ($pathIndex -ge 0 -and $pathIndex + 1 -lt $args.Count) { $project = $args[$pathIndex + 1] }
$csproj = @(Get-ChildItem -LiteralPath $project -Filter '*.csproj' -File -Force | Select-Object -First 1)[0]
Copy-Item -LiteralPath $csproj.FullName -Destination ($csproj.FullName + '.old') -Force
Set-Content -LiteralPath $csproj.FullName -NoNewline -Value '<Project Sdk="Godot.NET.Sdk/4.8.0">'
Set-Content -LiteralPath (Join-Path $project 'rewrote.marker') -NoNewline -Value 'rewritten'
__THEN__
'@
    $path = Join-Path $Root "$Name.ps1"
    Set-Content -LiteralPath $path -Value $body.Replace('__THEN__', $Then)
    return $path
}

# Runs one editor step through the harness with its information output captured, and adds a failure unless the run
# printed exactly one RESTORED line for the case's csproj, which only a rewrite it undid prints.
function Invoke-EditorStep {
    param(
        [Parameter(Mandatory)] $Failures,
        [Parameter(Mandatory)][string] $Label,
        [Parameter(Mandatory)][string] $Godot,
        [Parameter(Mandatory)][string[]] $Arguments
    )
    $output = @(& { Invoke-GodotStep -Godot $Godot -Name editor -Arguments $Arguments } 6>&1)
    $restored = @($output | Where-Object {
            $_ -is [System.Management.Automation.InformationRecord] -and
            $_.MessageData.ToString() -ceq 'RESTORED Probe.csproj'
        })
    if ($restored.Count -ne 1) {
        $Failures.Add("$Label printed $($restored.Count) 'RESTORED Probe.csproj' line(s) where exactly one must be there")
    }
}

# Adds a failure unless the file holds exactly the bytes the case gave it.
function Add-FileBytesFailures {
    param(
        [Parameter(Mandatory)] $Failures,
        [Parameter(Mandatory)][string] $Label,
        [Parameter(Mandatory)][string] $Path,
        [Parameter(Mandatory)][string] $Expected
    )
    $actual = $null
    if (Test-Path -LiteralPath $Path) {
        $actual = [IO.File]::ReadAllBytes($Path)
    }
    $want = [Text.UTF8Encoding]::new($false).GetBytes($Expected)
    if ($null -eq $actual) {
        $Failures.Add("$Label left no $(Split-Path -Leaf $Path) where the case wrote one")
    } elseif ([Convert]::ToBase64String($actual) -cne [Convert]::ToBase64String($want)) {
        $Failures.Add("$Label left $(Split-Path -Leaf $Path) with $($actual.Length) byte(s) where the case's own $($want.Length) are right")
    }
}

# Adds a failure unless the fake Godot left its marker, which says it rewrote the csproj before the run reached its end.
function Add-MarkerFailures {
    param(
        [Parameter(Mandatory)] $Failures,
        [Parameter(Mandatory)][string] $Label,
        [Parameter(Mandatory)][string] $Directory
    )
    if (-not (Test-Path -LiteralPath (Join-Path $Directory 'rewrote.marker'))) {
        $Failures.Add("$Label never rewrote the csproj, so it proves nothing")
    }
}

# Checks that Invoke-GodotStep puts a project's csproj and its backups back after an editor run: the editor's C# tools
# rewrite the csproj's Sdk line and keep the old file in the .old family, and the harness leaves the tree as it found
# it, whatever started the editor, with or without a --path, and whatever the run did after the rewrite.
function Test-ImportRestoresTheCsproj {
    $failures = [System.Collections.Generic.List[string]]::new()
    Import-Module (Join-Path $repo 'godot/Harness.psm1') -Force
    $root = Join-Path ([IO.Path]::GetTempPath()) "gx-test-csproj-$([guid]::NewGuid().ToString('N'))"
    $original = "<Project Sdk=`"Godot.NET.Sdk/4.7.2`">`n  <PropertyGroup></PropertyGroup>`n</Project>`n"
    New-Item -ItemType Directory -Force -Path $root | Out-Null
    try {
        $stub = New-StubGodot -FirstLine 'STUB editor' -Tail '' -RewriteCsprojOnEditorRun
        $failingStub = New-StubGodot -FirstLine 'STUB editor' -Tail '' -RewriteCsprojOnEditorRun -ImportExitCode 1

        # Every flag that starts an editor run rewrites the csproj, and the harness puts it back.
        $flags = @('--import', '--export-release', '--export-debug', '--export-pack', '--export-patch', '-e', '--editor')
        $index = 0
        foreach ($flag in $flags) {
            $index++
            $label = "a run carrying $flag"
            $dir = New-CaseProject -Root $root -Name "flag-$index" -Content $original
            $godot = New-CaseStubGodot -Root $root -Name "flag-$index-godot" -Stub $stub
            Invoke-EditorStep -Failures $failures -Label $label -Godot $godot `
                -Arguments @('--headless', '--path', $dir, $flag)
            Add-CsprojLeftoverFailures -Failures $failures -Label $label -Directory $dir -Expected $original
        }

        $label = 'an import that exited 1'
        $dir = New-CaseProject -Root $root -Name 'failing' -Content $original
        $godot = New-CaseStubGodot -Root $root -Name 'failing-godot' -Stub $failingStub
        Invoke-EditorStep -Failures $failures -Label $label -Godot $godot `
            -Arguments @('--headless', '--path', $dir, '--import')
        Add-CsprojLeftoverFailures -Failures $failures -Label $label -Directory $dir -Expected $original

        # A backup the run found survives it byte for byte, the editor taking the next free name of the family.
        $label = 'an import beside a backup the run found'
        $dir = New-CaseProject -Root $root -Name 'backed-up' -Content $original
        Set-Content -LiteralPath (Join-Path $dir 'Probe.csproj.old') -Value 'kept before the run' -NoNewline
        $godot = New-CaseStubGodot -Root $root -Name 'backed-up-godot' -Stub $stub
        Invoke-EditorStep -Failures $failures -Label $label -Godot $godot `
            -Arguments @('--headless', '--path', $dir, '--import')
        Add-CsprojLeftoverFailures -Failures $failures -Label $label -Directory $dir -Expected $original `
            -ExpectOld @('Probe.csproj.old')
        Add-FileBytesFailures -Failures $failures -Label $label -Path (Join-Path $dir 'Probe.csproj.old') `
            -Expected 'kept before the run'

        # A backup the run rewrote is put back to the bytes it held before the run.
        $label = 'a run whose rewrite changed a backup'
        $dir = New-CaseProject -Root $root -Name 'changed-backup' -Content $original
        Set-Content -LiteralPath (Join-Path $dir 'Probe.csproj.old') -Value 'kept before the run' -NoNewline
        $fake = New-FakeGodot -Root $root -Name 'changing-backup' -Then ''
        Invoke-EditorStep -Failures $failures -Label $label -Godot $fake `
            -Arguments @('--headless', '--path', $dir, '--import')
        Add-CsprojLeftoverFailures -Failures $failures -Label $label -Directory $dir -Expected $original `
            -ExpectOld @('Probe.csproj.old')
        Add-FileBytesFailures -Failures $failures -Label $label -Path (Join-Path $dir 'Probe.csproj.old') `
            -Expected 'kept before the run'
        Add-MarkerFailures -Failures $failures -Label $label -Directory $dir

        # With no --path Godot takes the working directory as the project, and so does the harness.
        $label = 'an editor run with no --path'
        $dir = New-CaseProject -Root $root -Name 'no-path' -Content $original
        $fake = New-FakeGodot -Root $root -Name 'no-path' -Then ''
        Push-Location -LiteralPath $dir
        try {
            Invoke-EditorStep -Failures $failures -Label $label -Godot $fake -Arguments @('--import')
        } finally {
            Pop-Location
        }
        Add-CsprojLeftoverFailures -Failures $failures -Label $label -Directory $dir -Expected $original
        Add-MarkerFailures -Failures $failures -Label $label -Directory $dir

        # A run that throws after its rewrite still leaves the folder as it found it.
        $label = 'an editor run that threw after rewriting'
        $dir = New-CaseProject -Root $root -Name 'throwing' -Content $original
        $fake = New-FakeGodot -Root $root -Name 'throwing' -Then "throw 'the fake Godot died after rewriting the csproj'"
        $threw = $false
        try {
            $null = Invoke-GodotStep -Godot $fake -Name editor -Arguments @('--headless', '--path', $dir, '--import')
        } catch {
            $threw = $true
        }
        if (-not $threw) {
            $failures.Add("$label did not make the step throw, so the restore is unproven")
        }
        Add-CsprojLeftoverFailures -Failures $failures -Label $label -Directory $dir -Expected $original
        Add-MarkerFailures -Failures $failures -Label $label -Directory $dir

        # An empty csproj is an empty byte array the restore compares without touching the file.
        $label = 'an editor run beside an empty csproj'
        $dir = New-CaseProject -Root $root -Name 'empty' -Content ''
        $godot = New-CaseStubGodot -Root $root -Name 'empty-godot' -Stub $stub
        $null = Invoke-GodotStep -Godot $godot -Name editor -Arguments @('--headless', '--path', $dir, '--import')
        Add-CsprojLeftoverFailures -Failures $failures -Label $label -Directory $dir -Expected ''
    } finally {
        Remove-TempRoot -Path $root
    }
    return (Write-CaseResult -Case 'ImportRestoresTheCsproj' -Failures $failures)
}

# Writes a stub dotnet as a folder's dotnet.ps1: a build copies the csproj it was given to GX_TEST_SEEN, then exits
# with GX_TEST_EXIT, or throws when that says throw.
function New-CaseStubDotnet {
    param([Parameter(Mandatory)][string] $Root)
    $folder = Join-Path $Root 'dotnet'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    Set-Content -LiteralPath (Join-Path $folder 'dotnet.ps1') -Value @'
[IO.File]::Copy($args[1], $env:GX_TEST_SEEN, $true)
if ($env:GX_TEST_EXIT -eq 'throw') { throw 'the stub build died' }
exit [int]$env:GX_TEST_EXIT
'@
    return $folder
}

# The bytes of a csproj naming the given Godot.NET.Sdk, with a byte-order mark and CRLF endings, so a restore that
# rewrote the file's text in place of its bytes shows.
function Get-SdkCsprojBytes {
    param([Parameter(Mandatory)][string] $Sdk)
    $text = "<Project Sdk=`"Godot.NET.Sdk/$Sdk`">`r`n</Project>`r`n"
    return [byte[]]([Text.UTF8Encoding]::new($true).GetPreamble() + [Text.UTF8Encoding]::new($false).GetBytes($text))
}

# Builds one row's project through Invoke-EngineBuild and adds a failure for each way it differs from the row: the
# returned verdict or the throw, the csproj the build saw, the bytes it was left with, and for an unwritten csproj its
# last write time.
function Add-EngineBuildRowFailures {
    param(
        [Parameter(Mandatory)] $Failures,
        [Parameter(Mandatory)] $Row,
        [Parameter(Mandatory)][string] $Root
    )
    $original = Get-SdkCsprojBytes -Sdk $Row.Sdk
    $dir = New-CaseProject -Root $Root -Name $Row.Name -Content ''
    $csproj = Join-Path $dir 'Probe.csproj'
    [IO.File]::WriteAllBytes($csproj, $original)
    $backup = "$csproj.engine-build"
    if ($Row.ContainsKey('Left')) {
        # What a killed build leaves: the csproj on another SDK, and its original bytes beside it.
        [IO.File]::WriteAllBytes($backup, $original)
        [IO.File]::WriteAllBytes($csproj, (Get-SdkCsprojBytes -Sdk $Row.Left))
    }
    $stamp = [DateTime]::new(2000, 1, 1, 0, 0, 0, [DateTimeKind]::Utc)
    [IO.File]::SetLastWriteTimeUtc($csproj, $stamp)
    $stub = "param()`n[Console]::Out.WriteLine('$($Row.Version)')`nexit 0"
    $godot = New-CaseStubGodot -Root $Root -Name "$($Row.Name)-godot" -Stub $stub
    $env:GX_TEST_SEEN = Join-Path $Root "$($Row.Name).seen"
    $env:GX_TEST_EXIT = $Row.Exit

    $got = 'threw'
    try {
        $got = "$(Invoke-EngineBuild -Godot $godot -Csproj $csproj)"
    } catch {
        if ($Row.Want -ne 'threw') { $Failures.Add("$($Row.Name): threw $($_.Exception.Message)") }
    }
    if ($got -cne $Row.Want) { $Failures.Add("$($Row.Name): gave '$got' where '$($Row.Want)' is right") }
    # Compared as text: the build reads the file, and only the restore owes it the original's bytes.
    $seen = ''
    if (Test-Path -LiteralPath $env:GX_TEST_SEEN) { $seen = [IO.File]::ReadAllText($env:GX_TEST_SEEN) }
    if ($seen -cne "<Project Sdk=`"Godot.NET.Sdk/$($Row.Built)`">`r`n</Project>`r`n") {
        $Failures.Add("$($Row.Name): the build saw '$seen', not SDK $($Row.Built)")
    }
    if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($csproj)) -cne [Convert]::ToBase64String($original)) {
        $Failures.Add("$($Row.Name): the csproj did not end with its original bytes")
    }
    if (Test-Path -LiteralPath $backup) {
        $Failures.Add("$($Row.Name): left $(Split-Path -Leaf $backup) behind")
    }
    if (-not $Row.ContainsKey('Left') -and $Row.Sdk -ceq $Row.Built -and [IO.File]::GetLastWriteTimeUtc($csproj) -ne $stamp) {
        $Failures.Add("$($Row.Name): the csproj was written though the build needed no other SDK")
    }
}

# Checks that Invoke-EngineBuild builds with the engine's own Godot.NET.Sdk and puts the csproj back however the build
# ends, or before it starts when a killed build left it rewritten, and leaves the file unwritten when the engine's version
# is the csproj's or is not a stable release. The rows with Left start from what a killed build leaves behind.
function Test-EngineBuildMatchesTheSdk {
    $failures = [System.Collections.Generic.List[string]]::new()
    Import-Module (Join-Path $repo 'godot/Harness.psm1') -Force
    $root = Join-Path ([IO.Path]::GetTempPath()) "gx-test-sdk-$([guid]::NewGuid().ToString('N'))"
    $path = $env:PATH
    $rows = @(
        @{ Name = 'older'; Version = '4.7.2.stable.mono.stub'; Sdk = '4.8.0'; Built = '4.7.2'; Exit = '0'; Want = 'True' }
        @{ Name = 'same'; Version = '4.8.stable.mono.stub'; Sdk = '4.8.0'; Built = '4.8.0'; Exit = '0'; Want = 'True' }
        @{ Name = 'beta'; Version = '4.8.beta2.mono.stub'; Sdk = '4.7.2'; Built = '4.7.2'; Exit = '0'; Want = 'True' }
        @{ Name = 'failing'; Version = '4.7.2.stable.mono.stub'; Sdk = '4.8.0'; Built = '4.7.2'; Exit = '1'; Want = 'False' }
        @{ Name = 'throwing'; Version = '4.7.2.stable.mono.stub'; Sdk = '4.8.0'; Built = '4.7.2'; Exit = 'throw'; Want = 'threw' }
        @{ Name = 'stopped-newer'; Version = '4.8.stable.mono.stub'; Sdk = '4.8.0'; Left = '4.7.2'
            Built = '4.8.0'; Exit = '0'; Want = 'True' }
        @{ Name = 'stopped-older'; Version = '4.7.2.stable.mono.stub'; Sdk = '4.8.0'; Left = '4.7.2'
            Built = '4.7.2'; Exit = '0'; Want = 'True' }
    )
    try {
        New-Item -ItemType Directory -Force -Path $root | Out-Null
        $env:PATH = (New-CaseStubDotnet -Root $root) + [IO.Path]::PathSeparator + $path
        foreach ($row in $rows) {
            Add-EngineBuildRowFailures -Failures $failures -Row $row -Root $root
        }
    } finally {
        $env:PATH = $path
        $env:GX_TEST_SEEN = $null
        $env:GX_TEST_EXIT = $null
        Remove-TempRoot -Path $root
    }
    return (Write-CaseResult -Case 'EngineBuildMatchesTheSdk' -Failures $failures)
}

# Adds a failure for each way a row's run differs from what the row expects: its exit code, the number of Godot starts
# it made, whether each STARTUP-CRASH line was printed, and the lines it returned.
function Add-StartupCrashFailures {
    [CmdletBinding(PositionalBinding = $false)]
    param(
        [Parameter(Mandatory)] $Failures,
        [Parameter(Mandatory)] $Row,
        [Parameter(Mandatory)] $Run,
        [Parameter(Mandatory)][AllowEmptyCollection()][AllowEmptyString()][string[]] $PrintedLines,
        [Parameter(Mandatory)][int] $Starts,
        [Parameter(Mandatory)][string] $FirstMessage,
        [Parameter(Mandatory)][string] $TwiceMessage
    )
    if ($Run.Exit -ne $Row.Exit) {
        $Failures.Add("$($Row.Name) returned exit $($Run.Exit) where $($Row.Exit) is right")
    }
    if ($Starts -ne $Row.Starts) {
        $Failures.Add("$($Row.Name) started Godot $Starts time(s) where $($Row.Starts) is right")
    }
    $named = $PrintedLines -ccontains $FirstMessage
    if ($named -ne $Row.Named) {
        $Failures.Add("$($Row.Name) printed the STARTUP-CRASH line: $named, where $($Row.Named) is right")
    }
    $twice = $PrintedLines -ccontains $TwiceMessage
    if ($twice -ne $Row.Twice) {
        $Failures.Add("$($Row.Name) printed the STARTUP-CRASH twice line: $twice, where $($Row.Twice) is right")
    }
    foreach ($line in $Row.Lines) {
        if (@($Run.Lines) -cnotcontains $line) {
            $Failures.Add("$($Row.Name) returned no '$line' in its Lines: $($Run.Lines -join ' | ')")
        }
    }
}

# Checks that Invoke-GodotStreaming starts Godot once more only when a start exited with 0xC06D007F after printing
# nothing: a silent start-up crash reruns once, a second one fails the run, and a run that printed anything or exited
# with any other code is never rerun. It also covers Test-GodotStartupCrash's exit code and printed-line table.
function Test-StartupCrashIsRerunOnce {
    $failures = [System.Collections.Generic.List[string]]::new()
    Import-Module (Join-Path $repo 'godot/Harness.psm1') -Force
    $root = Join-Path ([IO.Path]::GetTempPath()) "gx-test-startup-crash-$([guid]::NewGuid().ToString('N'))"
    $stubTemplate = @'
$counter = Join-Path $PSScriptRoot 'starts.txt'
Add-Content -LiteralPath $counter -Value 'start'
$starts = @(Get-Content -LiteralPath $counter)
if ($starts.Count -eq 1) {
__FIRST__
} else {
__LATER__
}
'@
    $rows = @(
        [pscustomobject]@{
            Name = 'crash-then-ok'; First = 'exit -1066598273'
            Later = "[Console]::Out.WriteLine('CHECK C1 PASS'); exit 0"
            Starts = 2; Exit = 0; Named = $true; Twice = $false; Lines = @('CHECK C1 PASS')
        }
        [pscustomobject]@{
            Name = 'crash-twice'; First = 'exit -1066598273'; Later = 'exit -1066598273'
            Starts = 2; Exit = -1066598273; Named = $true; Twice = $true; Lines = @()
        }
        [pscustomobject]@{
            Name = 'crash-then-failure'; First = 'exit -1066598273'; Later = 'exit 1'
            Starts = 2; Exit = 1; Named = $true; Twice = $false; Lines = @()
        }
        [pscustomobject]@{
            Name = 'after-output'; First = "[Console]::Out.WriteLine('CHECK C1 PASS'); exit -1066598273"
            Later = 'exit 0'; Starts = 1; Exit = -1066598273; Named = $false; Twice = $false; Lines = @()
        }
        [pscustomobject]@{
            Name = 'other-crash'; First = 'exit -1073741819'; Later = 'exit 0'
            Starts = 1; Exit = -1073741819; Named = $false; Twice = $false; Lines = @()
        }
        [pscustomobject]@{
            Name = 'plain-failure'; First = 'exit 1'; Later = 'exit 0'
            Starts = 1; Exit = 1; Named = $false; Twice = $false; Lines = @()
        }
    )
    $firstMessage = "STARTUP-CRASH checks 0xC06D007F Godot died in its own Windows start-up before it printed anything; " +
        'starting it once more'
    $twiceMessage = 'STARTUP-CRASH checks 0xC06D007F Godot died in its own Windows start-up twice; the run fails'
    try {
        foreach ($row in $rows) {
            $stub = $stubTemplate.Replace('__FIRST__', $row.First).Replace('__LATER__', $row.Later)
            $godot = New-CaseStubGodot -Root $root -Name $row.Name -Stub $stub
            $writer = [IO.StringWriter]::new()
            $out = [Console]::Out
            [Console]::SetOut($writer)
            try {
                $run = Invoke-GodotStreaming -Godot $godot -Name checks -Arguments @('--headless')
            } finally {
                [Console]::SetOut($out)
            }
            $printedLines = @($writer.ToString() -split "`r?`n")
            $counter = Join-Path (Join-Path $root $row.Name) 'starts.txt'
            $starts = if (Test-Path -LiteralPath $counter) { @(Get-Content -LiteralPath $counter).Count } else { 0 }
            Add-StartupCrashFailures -Failures $failures -Row $row -Run $run -PrintedLines $printedLines -Starts $starts `
                -FirstMessage $firstMessage -TwiceMessage $twiceMessage
        }
    } finally {
        Remove-TempRoot -Path $root
    }
    $crashRows = @(
        [pscustomobject]@{ ExitCode = -1066598273; PrintedLines = 0; Expected = $true }
        [pscustomobject]@{ ExitCode = -1066598273; PrintedLines = 1; Expected = $false }
        [pscustomobject]@{ ExitCode = -1073741819; PrintedLines = 0; Expected = $false }
        [pscustomobject]@{ ExitCode = 0; PrintedLines = 0; Expected = $false }
        [pscustomobject]@{ ExitCode = 1; PrintedLines = 0; Expected = $false }
    )
    foreach ($row in $crashRows) {
        $got = Test-GodotStartupCrash -ExitCode $row.ExitCode -PrintedLines $row.PrintedLines
        if ($got -ne $row.Expected) {
            $failures.Add("Test-GodotStartupCrash($($row.ExitCode), $($row.PrintedLines)) gave $got, " +
                "where $($row.Expected) is right")
        }
    }
    return (Write-CaseResult -Case 'StartupCrashIsRerunOnce' -Failures $failures)
}

# The child of the one-run-at-a-time case: it takes the harness turn, says HOLDING, keeps the turn until the release file
# appears, lets go twice and says RELEASED. The hold's bound is past the test's hang guard, so only the test ends it.
$turnHolderScript = @'
param([string] $Module, [string] $Release, [int] $HoldSeconds)
$ErrorActionPreference = 'Stop'
Import-Module $Module -Force
Enter-HarnessTurn
[Console]::Out.WriteLine('HOLDING')
$deadline = [DateTime]::UtcNow.AddSeconds($HoldSeconds)
while (-not (Test-Path -LiteralPath $Release) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 100 }
Exit-HarnessTurn
Exit-HarnessTurn
[Console]::Out.WriteLine('RELEASED')
'@

# Starts a child that asks for the harness turn, with its lock in the case's root; <name>.release there lets it go.
function Start-TurnHolder {
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $Name)
    $psi = [System.Diagnostics.ProcessStartInfo]::new('pwsh')
    $arguments = @('-NoProfile', '-File', (Join-Path $Root 'holder.ps1'), (Join-Path $repo 'godot/Harness.psm1'),
        (Join-Path $Root "$Name.release"), "$($HangGuardSeconds * 2)")
    foreach ($argument in $arguments) { $psi.ArgumentList.Add($argument) }
    $psi.Environment['GX_HARNESS_LOCK_DIR'] = $Root
    $psi.RedirectStandardOutput = $true
    return [System.Diagnostics.Process]::Start($psi)
}

# Waits for a holder to print the line and returns the lines it printed up to it; adds a failure and returns $null when
# it ends, or the hang guard passes, without printing it.
function Read-TurnLine {
    param(
        [Parameter(Mandatory)] $Process,
        [Parameter(Mandatory)][string] $Line,
        [Parameter(Mandatory)][AllowEmptyCollection()] $Failures
    )
    $wait = Wait-GodotLine -Process $Process -FirstLine $Line -GuardSeconds $HangGuardSeconds
    if (-not $wait.Seen) {
        $Failures.Add("a turn holder never printed '$Line': $($wait.Detail)")
        return $null
    }
    return , @($wait.Printed)
}

# Starts one holder, then a second once the first says it holds the turn, and adds a failure unless the second waits and
# says so until the first lets go, or with -Kill is killed, and holds the turn after that.
function Add-TurnHandOverFailures {
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][AllowEmptyCollection()] $Holders,
        [Parameter(Mandatory)][AllowEmptyCollection()] $Failures,
        [switch] $Kill
    )
    $waitLine = 'WAIT another godot-xaml harness run has this machine'
    $first = Start-TurnHolder -Root $Root -Name "$Name-first"
    $Holders.Add($first)
    if ($null -eq (Read-TurnLine -Process $first -Line 'HOLDING' -Failures $Failures)) { return }
    $second = Start-TurnHolder -Root $Root -Name "$Name-second"
    $Holders.Add($second)
    $waiting = Read-TurnLine -Process $second -Line $waitLine -Failures $Failures
    if ($null -eq $waiting) { return }
    if ($waiting -ccontains 'HOLDING') { $Failures.Add("${Name}: the second run held the turn while the first had it") }
    if ($Kill) {
        $first.Kill($true)
    } else {
        New-Item -ItemType File -Force (Join-Path $Root "$Name-first.release") | Out-Null
        $null = Read-TurnLine -Process $first -Line 'RELEASED' -Failures $Failures
    }
    $held = Read-TurnLine -Process $second -Line 'HOLDING' -Failures $Failures
    if ($null -ne $held -and $held -ccontains $waitLine) { $Failures.Add("${Name}: the second run printed its WAIT line twice") }
    New-Item -ItemType File -Force (Join-Path $Root "$Name-second.release") | Out-Null
    $null = Read-TurnLine -Process $second -Line 'RELEASED' -Failures $Failures
}

# Checks that one harness run has the machine at a time: a second one says it waits and gets the turn when the first
# lets go, and a holder that is killed frees the turn with its process.
function Test-OneHarnessRunAtATime {
    $failures = [System.Collections.Generic.List[string]]::new()
    $holders = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()
    $root = Join-Path ([IO.Path]::GetTempPath()) "gx-test-turn-$([guid]::NewGuid().ToString('N'))"
    try {
        New-Item -ItemType Directory -Force -Path $root | Out-Null
        Set-Content -LiteralPath (Join-Path $root 'holder.ps1') -Value $turnHolderScript
        Add-TurnHandOverFailures -Root $root -Name released -Holders $holders -Failures $failures
        Add-TurnHandOverFailures -Root $root -Name killed -Holders $holders -Failures $failures -Kill
    } finally {
        foreach ($holder in $holders) {
            if (-not $holder.HasExited) { $holder.Kill($true) }
            $holder.WaitForExit()
            $holder.Dispose()
        }
        Remove-TempRoot -Path $root
    }
    return (Write-CaseResult -Case 'OneHarnessRunAtATime' -Failures $failures)
}

$checksTail = @'
$ids = 2..__EXPECTED_CHECKS__ | ForEach-Object { "C$_" }
foreach ($id in $ids) { [Console]::Out.WriteLine("CHECK $id PASS") }
[Console]::Out.WriteLine('DONE __EXPECTED_CHECKS__/__EXPECTED_CHECKS__')
[Console]::Out.WriteLine(' Fatal error. 0xC0000005')
[Console]::Out.WriteLine('fatal error. 0xC0000005')
[Console]::Out.WriteLine('Fatal error 0xC0000005')
'@

$compareTail = @'
$pairs = [int]([regex]::Match($all, '--expected-pairs=(\d+)').Groups[1].Value)
if ($pairs -ge 2) {
    foreach ($n in 2..$pairs) { [Console]::Out.WriteLine("COMPARE stub$n PASS") }
}
[Console]::Out.WriteLine("DONE $pairs/$pairs")
[Console]::Out.WriteLine(' Fatal error. 0xC0000005')
[Console]::Out.WriteLine('fatal error. 0xC0000005')
[Console]::Out.WriteLine('Fatal error 0xC0000005')
'@

$exportTail = @'
Set-Content -LiteralPath $args[-1] -Value '' -NoNewline
'@

# A full export run where every export and probe passes, so only the calls -FatalWhen names can fail it: each
# expected-failure preset prints the needles Test-FailedExport looks for, and each probe call a verdict for every id.
$passingExportTail = @'
if ($all -match '--export-pack') {
    if ($all -match 'Windows (Selected|Customized)') {
        [Console]::Out.WriteLine('ERROR: godot-xaml: the export would drop the godot-xaml loaders')
        [Console]::Out.WriteLine('ERROR: godot-xaml: add addons/godot_xaml/*.cs to the preset''s include filter')
    }
    if ($all -match 'Windows Exclude') {
        [Console]::Out.WriteLine('ERROR: godot-xaml: the export would drop the godot-xaml loaders')
        [Console]::Out.WriteLine('ERROR: godot-xaml: XresFormatLoader.cs from the preset''s exclude filter')
    }
    if ($all -match 'Windows Broken') {
        [Console]::Out.WriteLine('ERROR: godot-xaml: res://checks/broken.xscn:')
        [Console]::Out.WriteLine('ERROR: godot-xaml: res://checks/cases/notxml.xres:')
    }
    Set-Content -LiteralPath $args[-1] -Value '' -NoNewline
}
if ($all -match 'res://probe.gd') {
    foreach ($id in @('P1', 'P2', 'P3', 'P4', 'P5', 'P6', 'P7', 'P8', 'B1', 'B2', 'D1', 'D2')) {
        [Console]::Out.WriteLine("PROBE $id PASS")
    }
}
'@

# A full export run whose stub Godot reports an "Export .NET Project:" error in every export while still writing the pack
# and printing the expected error and probe lines, so every EXPORT verdict must fail naming that line.
$exportDotNetErrorLine = 'Export .NET Project: Publish succeeded but project assembly not found at stub'
$exportDotNetErrorTail = $passingExportTail.Replace(
    "if (`$all -match '--export-pack') {",
    "if (`$all -match '--export-pack') {`n    [Console]::Out.WriteLine('$exportDotNetErrorLine')")
$exportDotNetErrorStub = New-StubGodot -FirstLine 'STUB export started' -Tail $exportDotNetErrorTail `
    -Only 'if ($all -notmatch ''--export-pack'' -and $all -notmatch ''res://probe.gd'') { exit 0 }'

# A templated export that writes no game, and one that writes it while reporting an "Export .NET Project:" error, so only
# that line can fail its verdict. Its console exe is a real program that ends at once, so a script that starts the game
# after the failed export prints the step instead of stopping on a file Windows cannot run.
$templatedOnly = 'if ($all -notmatch ''--export-release'') { exit 0 }'
$noGameStub = New-StubGodot -FirstLine 'STUB export started' -Tail '' -Only $templatedOnly
$templatedDotNetErrorStub = New-StubGodot -FirstLine 'STUB export started' -Only $templatedOnly `
    -Tail ("[Console]::Out.WriteLine('$exportDotNetErrorLine')`n$exportTail`n" +
        'Copy-Item -LiteralPath "$env:SystemRoot/System32/where.exe" -Destination ($args[-1] -replace ''\.exe$'', ''.console.exe'')')

$checksStub = New-StubGodot -FirstLine 'CHECK C1 PASS' -Tail $checksTail
$compareStub = New-StubGodot -FirstLine 'COMPARE stub1 PASS' -Tail $compareTail
$exportStub = New-StubGodot -FirstLine 'STUB export started' -Tail $exportTail `
    -Only 'if ($all -notmatch ''--export-pack'') { exit 0 }'
$checksFatalStub = New-StubGodot -FirstLine 'CHECK C1 PASS' -Tail $checksTail -Fatal
$compareFatalStub = New-StubGodot -FirstLine 'COMPARE stub1 PASS' -Tail $compareTail -Fatal
$exportFatalStub = New-StubGodot -FirstLine 'STUB export started' -Tail $exportTail -Fatal `
    -Only 'if ($all -notmatch ''--export-pack'') { exit 0 }'
$exportProbeFatalStub = New-StubGodot -FirstLine 'STUB export started' -Tail $passingExportTail `
    -Only 'if ($all -notmatch ''--export-pack'' -and $all -notmatch ''res://probe.gd'') { exit 0 }' `
    -FatalWhen 'res://probe.gd'
$failedExportFatalStub = New-StubGodot -FirstLine 'STUB export started' -Tail $passingExportTail `
    -Only 'if ($all -notmatch ''--export-pack'' -and $all -notmatch ''res://probe.gd'') { exit 0 }' `
    -FatalWhen 'Windows Selected'
# An import that prints the crash and still exits 0, with every other call ending at once so a run the crash should
# have stopped finishes instead of holding the stub; and a scene call that must carry no frame budget, which ends at
# once with a marker when it does.
$checksImportFatalStub = New-StubGodot -FirstLine 'CHECK C1 PASS' -Tail $checksTail -FatalOnImport `
    -Only 'if ($all -notmatch ''--import'') { exit 0 }'
$compareImportFatalStub = New-StubGodot -FirstLine 'COMPARE stub1 PASS' -Tail $compareTail -FatalOnImport `
    -Only 'if ($all -notmatch ''--import'') { exit 0 }'
$exportImportFatalStub = New-StubGodot -FirstLine 'STUB export started' -Tail $exportTail -FatalOnImport `
    -Only 'if ($all -notmatch ''--import'') { exit 0 }'
$checksNoBudgetStub = New-StubGodot -FirstLine 'CHECK C1 PASS' -Tail $checksTail `
    -Only 'if ($all -match ''--quit-after'') { [Console]::Out.WriteLine(''STUB the scene call has --quit-after''); exit 0 }'
$compareNoBudgetStub = New-StubGodot -FirstLine 'COMPARE stub1 PASS' -Tail $compareTail `
    -Only 'if ($all -match ''--quit-after'') { [Console]::Out.WriteLine(''STUB the scene call has --quit-after''); exit 0 }'

$exportVerdicts = @(@('all', 'selected', 'exclude', 'resources', 'broken', 'dependencies', 'customized') |
        ForEach-Object { "EXPORT $_" })
$probeVerdicts = @(@('P1', 'P2', 'P3', 'P4', 'P5', 'P6', 'P7', 'P8', 'B1', 'B2', 'D1', 'D2') |
        ForEach-Object { "PROBE $_" })

# The 4.7 set's and the 4.8 set's sizes, counted as compare.ps1 counts them.
$fourSevenPairs = @(Get-ChildItem -File -Path @(
        (Join-Path $repo 'tests/fixtures/scenes/*.tscn'),
        (Join-Path $repo 'tests/fixtures/scenes/*.tres'),
        (Join-Path $repo 'tests/fixtures/stored/*.tscn')
    )).Count
$fourEightPairs = @(Get-ChildItem -File -Path @(
        (Join-Path $repo 'tests/fixtures/converted48/*.xscn'),
        (Join-Path $repo 'tests/fixtures/converted48/*.xres')
    )).Count
$allPairs = $fourSevenPairs + $fourEightPairs

$results = @(
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'SceneLinesReachTheOutputWhileGodotRuns' -Repo $repo -Script 'checks.ps1' `
        -StubGodot $checksStub -FirstLine 'CHECK C1 PASS' -Expect 'CleanExit' -ChecksCount)
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'CompareLinesReachTheOutputWhileGodotRuns' -Repo $repo -Script 'compare.ps1' `
        -StubGodot $compareStub -FirstLine 'COMPARE stub1 PASS' -Expect 'CleanExit')
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ExportLinesReachTheOutputWhileGodotRuns' -Repo $repo -Script 'export.ps1' `
        -StubGodot $exportStub -FirstLine 'STUB export started' -Expect 'FullExport')
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'SceneFatalErrorFailsTheRun' -Repo $repo -Script 'checks.ps1' `
        -StubGodot $checksFatalStub -FirstLine 'CHECK C1 PASS' -Expect 'FatalExit' -FatalSteps 'checks' -ChecksCount)
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'CompareFatalErrorFailsTheRun' -Repo $repo -Script 'compare.ps1' `
        -StubGodot $compareFatalStub -FirstLine 'COMPARE stub1 PASS' -Expect 'FatalExit' -FatalSteps 'compare')
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ExportFatalErrorFailsTheRun' -Repo $repo -Script 'export.ps1' `
        -StubGodot $exportFatalStub -FirstLine 'STUB export started' -Expect 'FatalExit' -FatalSteps 'export' `
        -FatalVerdicts $exportVerdicts)
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ExportProbeFatalErrorFailsTheRun' -Repo $repo -Script 'export.ps1' `
        -StubGodot $exportProbeFatalStub -FirstLine 'STUB export started' -Expect 'FatalExit' -FatalSteps 'probe' `
        -PassExports 7 -FatalVerdicts $probeVerdicts)
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'FailedExportFatalErrorFailsTheRun' -Repo $repo -Script 'export.ps1' `
        -StubGodot $failedExportFatalStub -FirstLine 'STUB export started' -Expect 'FatalExit' -FatalSteps 'export' `
        -PassExports 6 -FatalVerdicts @('EXPORT selected'))
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ExportDotNetErrorFailsEveryExport' -Repo $repo -Script 'export.ps1' `
        -StubGodot $exportDotNetErrorStub -FirstLine 'STUB export started' -Expect 'ExportDotNetFailed' `
        -ExportDotNetVerdicts $exportVerdicts -ExportDotNetLine $exportDotNetErrorLine)
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ExportTemplatedFailsWithoutAGame' -Repo $repo -Script 'export.ps1' `
        -ScriptArguments '-Templated' -StubGodot $noGameStub -FirstLine 'STUB export started' -Expect 'NoGame')
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ExportTemplatedDotNetErrorFailsTheRun' -Repo $repo -Script 'export.ps1' `
        -ScriptArguments '-Templated' -StubGodot $templatedDotNetErrorStub -FirstLine 'STUB export started' `
        -Expect 'ExportDotNetFailed' -ExportDotNetVerdicts @('EXPORT templated') -ExportDotNetLine $exportDotNetErrorLine `
        -AbsentLines 'STEP game')
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ImportFatalErrorFailsTheChecksRun' -Repo $repo -Script 'checks.ps1' `
        -StubGodot $checksImportFatalStub -FirstLine 'FATAL import Fatal error. 0xC0000005' -Expect 'FatalExit' `
        -FatalSteps 'import' -ChecksCount -AbsentLines @('STEP reimport', 'STEP checks'))
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ImportFatalErrorFailsTheCompareRun' -Repo $repo -Script 'compare.ps1' `
        -StubGodot $compareImportFatalStub -FirstLine 'FATAL import Fatal error. 0xC0000005' -Expect 'FatalExit' `
        -FatalSteps 'import' -AbsentLines @('STEP reimport', 'STEP compare'))
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ImportFatalErrorFailsTheExportRun' -Repo $repo -Script 'export.ps1' `
        -StubGodot $exportImportFatalStub -FirstLine 'FATAL import Fatal error. 0xC0000005' -Expect 'FatalExit' `
        -FatalSteps 'import' -AbsentLines @('STEP reimport', 'STUB export started'))
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'ChecksSceneRunHasNoFrameBudget' -Repo $repo -Script 'checks.ps1' `
        -StubGodot $checksNoBudgetStub -FirstLine 'CHECK C1 PASS' -Expect 'CleanExit' -ChecksCount)
    (Test-LinesReachTheOutputWhileGodotRuns -Case 'CompareSceneRunHasNoFrameBudget' -Repo $repo -Script 'compare.ps1' `
        -StubGodot $compareNoBudgetStub -FirstLine 'COMPARE stub1 PASS' -Expect 'CleanExit')
    (Test-CompareVersion -Case 'CompareUnderFourEightRunsEveryFourEightPair' -VersionLine '4.8.stable.mono.official.stub' `
        -ExpectExit 0 -Lines @("COMPARE set 4.7+4.8 ($fourEightPairs 4.8 pairs)", "COMPARE passed $allPairs, failed 0, expected $allPairs"))
    (Test-CompareVersion -Case 'CompareStopsOnAnUnreadableVersion' -VersionLine 'Godot Engine stub' -ExpectExit 1 `
        -Lines @('compare.ps1: the Godot version "Godot Engine stub" does not start with <major>.<minor>') -AbsentLines @('STEP copy'))
    (Test-CompareVersion -Case 'CompareStopsOnAFourEightSourceWithoutAGolden' -VersionLine '4.8.stable.mono.official.stub' `
        -ExpectExit 1 -AbsentLines @('STEP copy') `
        -Prepare { param($copy) Set-Content -LiteralPath (Join-Path $copy 'tests/fixtures/tscn48/stray.tscn') -Value '[gd_scene format=3]' } `
        -Lines @('compare.ps1: tests/fixtures/tscn48/stray.tscn has no golden in tests/fixtures/converted48'))
    (Test-CompareVersion -Case 'CompareStopsOnAMissingFourEightFolder' -VersionLine '4.8.stable.mono.official.stub' `
        -ExpectExit 1 -AbsentLines @('STEP copy') `
        -Prepare { param($copy) Remove-Item -LiteralPath (Join-Path $copy 'tests/fixtures/tscn48') -Recurse -Force } `
        -Lines @('compare.ps1: tests/fixtures/tscn48 is missing, under a Godot 4.8 or newer'))
    (Test-EngineErrorKinds)
    (Test-ImportRestoresTheCsproj)
    (Test-EngineBuildMatchesTheSdk)
    (Test-StartupCrashIsRerunOnce)
    (Test-OneHarnessRunAtATime)
)
exit $(if ($results -contains $false) { 1 } else { 0 })
