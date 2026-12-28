#requires -Version 7
<#
.SYNOPSIS
What the Godot harness scripts share: one named step, and a Godot run whose lines are echoed as they arrive.

.DESCRIPTION
godot/checks.ps1, compare.ps1, export.ps1, editor-checks.ps1, compare-project.ps1 and test-compare-project.ps1 import this module, and so do
tools/scene-fixtures/generate.ps1, tools/value-fixtures/generate.ps1 and tools/metadata-dump/dump.ps1. Invoke-Step
prints STEP <name>, runs the step's scriptblock and prints STEP <name> exit <code>, returning whether it exited 0.
Invoke-GodotStreaming does the same around a Godot run and returns the lines it printed with its exit status, so a
caller judges a run from the same lines the reader sees. A .NET finalizer crash at Godot's exit prints a Fatal error
line and can still exit 0, so a run that prints one has failed: Invoke-GodotStreaming prints FATAL <name> <line> and
returns that line as Fatal, which every caller fails the run over. A Godot start that exits with 0xC06D007F before
printing anything died in the engine's own Windows start-up, before any project code ran: Invoke-GodotStreaming prints
STARTUP-CRASH <name> 0xC06D007F and starts Godot once more, and a second such exit prints a STARTUP-CRASH <name>
0xC06D007F line saying it died twice and fails the run; a run that printed anything, or exited with any other code,
is never rerun. Test-GodotStartupCrash decides whether an exit and its printed-line count are that silent start-up
crash, Write-GodotStartupCrash prints the STARTUP-CRASH line (with -Twice for the second), and editor-checks.ps1 uses
both for its editor runs, standing an untouched results file in for printed lines since its editor's standard output
is inherited. Invoke-GodotStep runs one Godot step through Invoke-GodotStreaming and returns whether it exited 0 with
no Fatal error line, which the import and reimport steps use.
Invoke-GodotScript runs a script wrapper's Godot call and returns its exit status: Godot's own non-zero status, else 1
when the run printed a Fatal error line, a SCRIPT ERROR line or no line matching the wrapper's done-line pattern, else
0; a plain ERROR line leaves the status at 0.
Get-EngineSdkVersion asks a Godot for --version and gives the Godot.NET.Sdk version that matches a stable release, else
$null. Invoke-EngineBuild builds a csproj with warnings as errors on the engine's own Godot.NET.Sdk, writing that
version into the csproj for the build alone and putting the file's original bytes back, and returns whether the build
exited 0. The bytes wait in <csproj>.engine-build while the build runs, so a run a gate kill stopped is undone by the
next build; checks.ps1, compare.ps1, export.ps1 and editor-checks.ps1 build the addon through it, and
test-compare-project.ps1 takes its generated project's SDK from Get-EngineSdkVersion.
Get-EngineErrorKind names the line kinds that fail a run (ERROR, SCRIPT-ERROR, SHADER-ERROR, FATAL), which
Invoke-GodotStreaming and editor-checks.ps1 share. Enter-HarnessTurn and Exit-HarnessTurn let one harness run at a
time on a machine and user have Godot, which checks.ps1, compare.ps1, export.ps1, editor-checks.ps1 and
compare-project.ps1's dump hold from after their build to their end.
A run that starts a Godot editor (an import, an export flag, -e or
--editor) leaves the project folder as it found it: the editor's C# tools rewrite the project's csproj Sdk to the
engine's own and keep the old file in the .old family, so Invoke-GodotStreaming writes each csproj and backup back and
deletes only the backups the run created. A run a gate timeout or stall kill stops skips that restore, so a csproj it
rewrote is restored by hand then.

A scriptblock passed to Invoke-Step runs in the session state of the script that wrote it, so it reads that script's
variables ($godot, $project) as it does today.
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# A step's non-zero status is the caller's to report, not a throw.
$PSNativeCommandUseErrorActionPreference = $false

# Godot 4.7 and 4.8 on Windows can die with 0xC06D007F (-1066598273) in the engine's own start-up: the OS_Windows
# constructor hooks dinput8's GetProcAddress import before it stores the original address, before any project code runs.
$StartupCrashExitCode = -1066598273

# The open lock file while this run has the harness turn, else $null.
$HarnessTurn = $null

# The turn's lock file, making its folder when missing. DoNotVerify gives the local application data path even before
# the folder exists; an account with no such path at all uses the temp folder.
function Get-HarnessLockPath {
    $folder = $env:GX_HARNESS_LOCK_DIR
    if (-not $folder) {
        $data = [Environment]::GetFolderPath('LocalApplicationData', 'DoNotVerify')
        if (-not $data) {
            $data = [IO.Path]::GetTempPath()
        }
        $folder = Join-Path $data 'godot-xaml'
    }
    $null = [IO.Directory]::CreateDirectory($folder)
    return Join-Path $folder 'harness.lock'
}

# Waits until no other harness run on this machine, under this user, has the turn, and takes it. Runs from any worktree
# share the addon's temp folder, Godot's user:// folder and the preview server's discovery folder, so one Godot run at a
# time uses them. The turn is a lock file opened with no sharing, so a killed run frees it with its process. It sits in
# the user's local application data, which no TEMP setting moves, or in $env:GX_HARNESS_LOCK_DIR. A taken turn is named
# once, then once a minute so a stall watch sees output. There is no time limit here: the gate's ceiling is the limit.
function Enter-HarnessTurn {
    if ($null -ne $script:HarnessTurn) {
        return
    }
    $path = Get-HarnessLockPath
    $sincePrinted = $null
    while ($true) {
        try {
            $script:HarnessTurn = [IO.File]::Open($path, 'OpenOrCreate', 'ReadWrite', 'None')
            return
        } catch [IO.IOException] {
            # A taken lock is a plain IOException; a bad path and the like are subclasses and are not waited on.
            if ($_.Exception.GetBaseException().GetType() -ne [IO.IOException]) {
                throw
            }
        }
        if ($null -eq $sincePrinted) {
            [Console]::Out.WriteLine('WAIT another godot-xaml harness run has this machine')
            $sincePrinted = [Diagnostics.Stopwatch]::StartNew()
        } elseif ($sincePrinted.Elapsed.TotalSeconds -ge 60) {
            [Console]::Out.WriteLine('WAIT still waiting')
            $sincePrinted.Restart()
        }
        Start-Sleep -Seconds 1
    }
}

# Gives the harness turn up; a call without the turn does nothing.
function Exit-HarnessTurn {
    if ($null -ne $script:HarnessTurn) {
        $script:HarnessTurn.Dispose()
        $script:HarnessTurn = $null
    }
}

# Runs one step, printing its name, its output and its exit status; returns whether it exited 0.
function Invoke-Step {
    param([Parameter(Mandatory)][string] $Name, [Parameter(Mandatory)][scriptblock] $Command)
    [Console]::Out.WriteLine("STEP $Name")
    & $Command | Out-Host
    $code = $LASTEXITCODE
    [Console]::Out.WriteLine("STEP $Name exit $code")
    return $code -eq 0
}

# Asks the engine for --version and returns the Godot.NET.Sdk version that matches it: 4.7.2.stable... is 4.7.2 and
# 4.8.stable... is 4.8.0, a release without a patch number being patch 0. Any other shape, a beta included, is $null.
function Get-EngineSdkVersion {
    param([Parameter(Mandatory)][string] $Godot)
    $run = Invoke-GodotStreaming -Godot $Godot -Name version -Arguments @('--version')
    $line = "$(@($run.Lines) | Select-Object -First 1)"
    if ($line -cnotmatch '^(?<release>\d+\.\d+)(\.(?<patch>\d+))?\.stable(\.|$)') {
        return $null
    }
    $patch = '0'
    if ($Matches.ContainsKey('patch')) {
        $patch = $Matches['patch']
    }
    return "$($Matches['release']).$patch"
}

# Builds the csproj with warnings as errors and returns whether the build exited 0. A csproj that names another
# Godot.NET.Sdk than the engine's is rewritten to the engine's for this build, and its original bytes are put back
# however the build ends; an engine with no known version, or the csproj's own, leaves the file unwritten. A killed run
# skips that restore, so the original bytes are saved to <csproj>.engine-build first, and a call that finds that file
# puts them back before it reads the csproj.
function Invoke-EngineBuild {
    param(
        [Parameter(Mandatory)][string] $Godot,
        [Parameter(Mandatory)][string] $Csproj
    )
    $backup = "$Csproj.engine-build"
    if (Test-Path -LiteralPath $backup) {
        [IO.File]::WriteAllBytes($Csproj, [IO.File]::ReadAllBytes($backup))
        [IO.File]::Delete($backup)
        [Console]::Out.WriteLine("RESTORED $(Split-Path -Path $Csproj -Leaf) from a stopped build")
    }
    $version = Get-EngineSdkVersion -Godot $Godot
    $original = [IO.File]::ReadAllBytes($Csproj)
    $text = [IO.File]::ReadAllText($Csproj)
    $sdk = [regex]::Match($text, 'Godot\.NET\.Sdk/(\d+\.\d+\.\d+)(?=")').Groups[1]
    $rewrite = $null -ne $version -and $sdk.Success -and $sdk.Value -cne $version
    try {
        if ($rewrite) {
            [Console]::Out.WriteLine("SDK $($sdk.Value) -> $version for this build")
            [IO.File]::WriteAllBytes($backup, $original)
            $changed = $text.Remove($sdk.Index, $sdk.Length).Insert($sdk.Index, $version)
            [IO.File]::WriteAllText($Csproj, $changed)
        }
        return Invoke-Step 'build' { dotnet build $Csproj -c Debug -warnaserror --no-incremental }
    } finally {
        if ($rewrite) {
            [IO.File]::WriteAllBytes($Csproj, $original)
            [IO.File]::Delete($backup)
        }
    }
}

# Runs Godot, echoes every line as Godot prints it, and returns the lines with its exit status. A start that exited
# with 0xC06D007F after printing nothing died in the engine's own Windows start-up: a STARTUP-CRASH line is printed
# and Godot starts once more; a second such exit prints it again and returns that run. A run that printed anything or
# exited with any other code is never rerun. A run that starts a Godot editor leaves the project folder as it found
# it: the editor's C# tools rewrite the csproj's Sdk to the engine's own and keep the old file in the .old family, so
# every csproj and backup the folder held is put back.
function Invoke-GodotStreaming {
    param(
        [Parameter(Mandatory)][string] $Godot,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][string[]] $Arguments
    )
    $snapshot = $null
    if (Test-EditorRunArguments -Arguments $Arguments) {
        $snapshot = Get-CsprojSnapshot -Arguments $Arguments
    }
    try {
        $run = Invoke-GodotStart -Godot $Godot -Name $Name -Arguments $Arguments
        if (Test-GodotStartupCrash -ExitCode $run.Exit -PrintedLines $run.Lines.Count) {
            Write-GodotStartupCrash -Name $Name
            $run = Invoke-GodotStart -Godot $Godot -Name $Name -Arguments $Arguments
            if (Test-GodotStartupCrash -ExitCode $run.Exit -PrintedLines $run.Lines.Count) {
                Write-GodotStartupCrash -Name $Name -Twice
            }
        }
    } finally {
        if ($null -ne $snapshot) {
            Restore-CsprojSnapshot -Snapshot $snapshot
        }
    }
    # The .NET stack of a finalizer crash arrives on stderr, which the 2>&1 in Invoke-GodotStart merges into the lines.
    $fatal = $run.Lines | Where-Object { (Get-EngineErrorKind -Line $_) -eq 'FATAL' } | Select-Object -First 1
    if ($null -ne $fatal) {
        [Console]::Out.WriteLine("FATAL $Name $fatal")
    }
    return [pscustomobject]@{ Lines = $run.Lines; Exit = $run.Exit; Fatal = $fatal }
}

# Whether a Godot start exited with the engine's Windows start-up crash code having printed nothing: the one crash the
# harness starts once more. Any printed line or any other exit code is not a start-up crash.
function Test-GodotStartupCrash {
    param(
        [Parameter(Mandatory)][int] $ExitCode,
        [Parameter(Mandatory)][int] $PrintedLines
    )
    return $ExitCode -eq $StartupCrashExitCode -and $PrintedLines -eq 0
}

# Prints the STARTUP-CRASH line for a Godot start that died in the engine's own Windows start-up before printing
# anything: the first start, which is followed by one more, or with -Twice the second, which fails the run.
function Write-GodotStartupCrash {
    param(
        [Parameter(Mandatory)][string] $Name,
        [switch] $Twice
    )
    if ($Twice) {
        [Console]::Out.WriteLine("STARTUP-CRASH $Name 0xC06D007F Godot died in its own Windows start-up twice; " +
            'the run fails')
    } else {
        [Console]::Out.WriteLine("STARTUP-CRASH $Name 0xC06D007F Godot died in its own Windows start-up before " +
            'it printed anything; starting it once more')
    }
}

# Runs Godot once, printing STEP <name> and STEP <name> exit <code> around it, and returns the lines it printed with
# its exit status.
function Invoke-GodotStart {
    param(
        [Parameter(Mandatory)][string] $Godot,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][string[]] $Arguments
    )
    [Console]::Out.WriteLine("STEP $Name")
    # Each line is printed as it arrives, so the gate's stall watchdog sees the run progress.
    $lines = @(& $Godot @Arguments 2>&1 | ForEach-Object {
            $line = "$_"
            [Console]::Out.WriteLine($line)
            $line
        })
    $code = $LASTEXITCODE
    [Console]::Out.WriteLine("STEP $Name exit $code")
    return [pscustomobject]@{ Lines = $lines; Exit = $code }
}

# Whether a Godot run is an editor run, whose C# tools rewrite the project's csproj: the import and export flags and
# the editor ones open an editor (main.cpp), while a --scene run does not. Matched exactly, as Godot matches them.
function Test-EditorRunArguments {
    param([Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Arguments)
    foreach ($editor in @('--import', '--export-release', '--export-debug', '--export-pack', '--export-patch', '-e', '--editor')) {
        if ($Arguments -ccontains $editor) {
            return $true
        }
    }
    return $false
}

# Snapshots the project folder's csproj files and the backups it already holds, for the run about to rewrite them;
# returns $null when the folder itself is missing. Godot takes the folder from --path, else from the working directory.
function Get-CsprojSnapshot {
    param([Parameter(Mandatory)][AllowEmptyCollection()][string[]] $Arguments)
    $index = [array]::IndexOf($Arguments, '--path') + 1
    $directory = (Get-Location).ProviderPath
    if ($index -ge 1 -and $index -lt $Arguments.Count) {
        $directory = $Arguments[$index]
    }
    if (-not (Test-Path -LiteralPath $directory -PathType Container)) {
        return $null
    }
    $files = @{}
    foreach ($file in @(Get-ChildItem -LiteralPath $directory -Filter '*.csproj' -File -Force)) {
        $files[$file.FullName] = [IO.File]::ReadAllBytes($file.FullName)
    }
    $backups = @{}
    foreach ($backup in @(Get-ChildItem -LiteralPath $directory -Filter '*.csproj.old*' -File -Force)) {
        $backups[$backup.FullName] = [IO.File]::ReadAllBytes($backup.FullName)
        Write-Host "WARNING leftover $($backup.Name): an earlier run may have been killed before it restored the csproj"
    }
    return [pscustomobject]@{ Directory = $directory; Files = $files; Backups = $backups }
}

# Puts every snapshotted csproj and backup back whose bytes the run changed, printing each csproj it restored, and
# deletes only the backups the run created.
function Restore-CsprojSnapshot {
    param([Parameter(Mandatory)] $Snapshot)
    foreach ($name in @($Snapshot.Files.Keys)) {
        $current = $null
        if (Test-Path -LiteralPath $name) {
            $current = [IO.File]::ReadAllBytes($name)
        }
        if (Test-SameCsprojBytes -Left $Snapshot.Files[$name] -Right $current) {
            continue
        }
        [IO.File]::WriteAllBytes($name, $Snapshot.Files[$name])
        Write-Host "RESTORED $(Split-Path -Path $name -Leaf)"
    }
    foreach ($name in @($Snapshot.Backups.Keys)) {
        $current = $null
        if (Test-Path -LiteralPath $name) {
            $current = [IO.File]::ReadAllBytes($name)
        }
        if (Test-SameCsprojBytes -Left $Snapshot.Backups[$name] -Right $current) {
            continue
        }
        [IO.File]::WriteAllBytes($name, $Snapshot.Backups[$name])
    }
    foreach ($backup in @(Get-ChildItem -LiteralPath $Snapshot.Directory -Filter '*.csproj.old*' -File -Force)) {
        if ($Snapshot.Backups.ContainsKey($backup.FullName)) {
            continue
        }
        Remove-Item -LiteralPath $backup.FullName -Force
    }
}

# Whether two byte arrays read from a csproj are the same, a missing file (null) or an empty one counting by its bytes.
function Test-SameCsprojBytes {
    param(
        [Parameter(Mandatory)][AllowNull()][AllowEmptyCollection()][byte[]] $Left,
        [Parameter(Mandatory)][AllowNull()][AllowEmptyCollection()][byte[]] $Right
    )
    if ($null -eq $Left -or $null -eq $Right) {
        return $false
    }
    return [Convert]::ToBase64String($Left) -ceq [Convert]::ToBase64String($Right)
}

# Runs one Godot step through Invoke-GodotStreaming; returns whether it exited 0 and printed no Fatal error line.
function Invoke-GodotStep {
    param(
        [Parameter(Mandatory)][string] $Godot,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][string[]] $Arguments
    )
    $run = Invoke-GodotStreaming -Godot $Godot -Name $Name -Arguments $Arguments
    return $run.Exit -eq 0 -and $null -eq $run.Fatal
}

# Runs a script wrapper's Godot call and returns its exit status: Godot's own non-zero status, else 1 when the run
# printed a Fatal error line, a SCRIPT ERROR line or no line matching the done-line pattern, else 0. Invoke-GodotStreaming
# prints the Fatal line already; the two other failures print FAILED <name> <reason> here.
function Invoke-GodotScript {
    param(
        [Parameter(Mandatory)][string] $Godot,
        [Parameter(Mandatory)][string] $Name,
        [Parameter(Mandatory)][string[]] $Arguments,
        [Parameter(Mandatory)][string] $DoneLine
    )
    $run = Invoke-GodotStreaming -Godot $Godot -Name $Name -Arguments $Arguments
    if ($run.Exit -ne 0) {
        return $run.Exit
    }
    if ($null -ne $run.Fatal) {
        return 1
    }
    $scriptError = $run.Lines | Where-Object { (Get-EngineErrorKind -Line $_) -eq 'SCRIPT-ERROR' } | Select-Object -First 1
    if ($null -ne $scriptError) {
        [Console]::Out.WriteLine("FAILED $Name $scriptError")
        return 1
    }
    $done = $run.Lines | Where-Object { $_ -cmatch $DoneLine } | Select-Object -First 1
    if ($null -eq $done) {
        [Console]::Out.WriteLine("FAILED $Name Godot exited 0 without printing a line that matches $DoneLine")
        return 1
    }
    return 0
}

# Names the line that fails a run, or $null for a line that leaves it alone. Godot prints a line starting with ERROR:,
# SCRIPT ERROR: or SHADER ERROR: (core/io/logger.h, error_type_string), then a "   at:" line; a warning starts with
# WARNING: and stays informational. A .NET finalizer crash prints a "Fatal error." line on the same error output.
function Get-EngineErrorKind {
    param([Parameter(Mandatory)][AllowEmptyString()][string] $Line)
    if ($Line -cmatch '^Fatal error\.') {
        return 'FATAL'
    }
    if ($Line -cmatch '^(ERROR|SCRIPT ERROR|SHADER ERROR): ') {
        switch ($Matches[1]) {
            'SCRIPT ERROR' { return 'SCRIPT-ERROR' }
            'SHADER ERROR' { return 'SHADER-ERROR' }
            default { return 'ERROR' }
        }
    }
    return $null
}

Export-ModuleMember -Function Get-EngineSdkVersion, Invoke-EngineBuild, Invoke-Step, Invoke-GodotStreaming, Invoke-GodotStep,
    Invoke-GodotScript, Get-EngineErrorKind, Test-GodotStartupCrash, Write-GodotStartupCrash, Enter-HarnessTurn, Exit-HarnessTurn
