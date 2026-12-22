# Try a task's branch of Coral.Desktop on this Windows PC (kiruna's `deploy: desktop`, see .kiruna/README.md).
# Windows PowerShell 5.1. .kiruna/try-desktop.sh calls it from WSL:
#   try-desktop.ps1 check              exit 0 when this PC can build and run a try copy
#   try-desktop.ps1 install <checkout> build <checkout> for win-x64 and open it (KIRUNA_TASK_ID, KIRUNA_COMMIT)
# The try copy lives in %LOCALAPPDATA%\Coral Try, with its own data, beside the user's own Coral. It never stops or
# changes the user's Coral.Desktop, its data or their server: it closes only processes started from Coral Try\builds.
# Keep it 5.1 syntax (no ??, ?., ternary or &&): .kiruna/try-desktop.test.ps1 checks.
# Every file read or write names -Encoding UTF8: 5.1's defaults differ per cmdlet (ANSI, UTF-16), and install.log
# gets lines from this script, robocopy and MSBuild (UTF-8), so one encoding keeps its last lines readable.

$ErrorActionPreference = 'Stop'

# --- Pure parts (tested on Linux by try-desktop.test.ps1) ---------------------------------------------------------

function Get-TryPaths([string]$LocalAppData) {
    $root = $LocalAppData.TrimEnd('\') + '\Coral Try'
    return @{
        Root       = $root
        Src        = "$root\src"
        Builds     = "$root\builds"
        Data       = "$root\data"
        ServerData = "$root\data\server"
        Libmpv     = "$root\libmpv"
        LibmpvRid  = "$root\libmpv\win-x64"
        LibmpvDll  = "$root\libmpv\win-x64\libmpv-2.dll"
        Log        = "$root\install.log"
        AppLog     = "$root\data\logs\coral-desktop.log"
    }
}

function Test-TaskId([string]$Task) { return $Task -match '^\d+$' }
function Test-Commit([string]$Commit) { return $Commit -match '^[0-9a-fA-F]{7,40}$' }

function Get-BuildName([string]$Task, [string]$Commit) { return "$Task-$($Commit.Substring(0, 7).ToLowerInvariant())" }

# The try copy's data: the app's (session, preferences, logs, downloads, its single-instance lock) and, once
# Coral.Desktop has the built-in server (task 419), the server's config and data. Never the user's folders.
function Get-TryEnvironment($Paths) {
    return @{ CORAL_DESKTOP_DATA = $Paths.Data; CORAL_Paths__Data = $Paths.ServerData }
}

function Get-PublishArgs($Paths, [string]$Task, [string]$Commit, [string]$Date, [string]$Out) {
    $a = @(
        'publish', "$($Paths.Src)\src\clients\Coral.Desktop\Coral.Desktop.csproj",
        '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '-o', $Out, '-nologo', '-v:quiet',
        # No MSBuild nodes, VBCSCompiler or Razor server left behind: they would keep this script's output handles
        # open, so kiruna's WSL call could wait for ever, and they would stay running on the PC.
        '--disable-build-servers',
        # Ends in / so no \" reaches the command line. The csproj adds win-x64\libmpv-2.dll.
        "-p:CoralLibmpvDir=$($Paths.Libmpv)/",
        "-p:SourceRevisionId=$Commit",
        "-p:CoralTryTask=$Task",
        # Coral.Api's build steps, once Coral.Desktop references it (task 419). The copy is never committed.
        '-p:SkipEssentiaBuild=true', '-p:SkipFrontendBuild=true', '-p:SkipSwaggerGen=true',
        "-flp:logfile=$($Paths.Log);append;verbosity=normal"
    )
    if (-not [string]::IsNullOrEmpty($Date)) { $a += "-p:CoralCommitDate=$Date" }
    return $a
}

# True when Path is inside Folder (case-insensitive; Coral Try\buildsX is not inside Coral Try\builds).
function Test-UnderFolder([string]$Path, [string]$Folder) {
    if ([string]::IsNullOrEmpty($Path) -or [string]::IsNullOrEmpty($Folder)) { return $false }
    return $Path.StartsWith($Folder.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)
}

# The running try copies: processes (with ExecutablePath) started from a try build. The user's own Coral is elsewhere.
function Select-TryProcesses($Processes, [string]$Builds) {
    return @($Processes | Where-Object { Test-UnderFolder $_.ExecutablePath $Builds })
}

# The builds to remove: every build folder name but the new one.
function Select-OldBuilds($Names, [string]$Keep) {
    return @($Names | Where-Object { $_ -ne $Keep })
}

function Test-HasSdk11($ListSdks) {
    return @($ListSdks | Where-Object { "$_" -match '^11\.' }).Count -gt 0
}

# What stops this PC from building a try copy, or $null.
function Get-CheckProblem($ListSdks, [bool]$HasLibmpv, $Paths) {
    if (-not (Test-HasSdk11 $ListSdks)) { return 'No .NET 11 SDK on Windows.' }
    if (-not $HasLibmpv) { return "No libmpv. Put libmpv-2.dll in $($Paths.LibmpvRid)." }
    return $null
}

function Get-LastLines([string]$File, [int]$Count) {
    if (-not (Test-Path -LiteralPath $File)) { return @() }
    return @(Get-Content -LiteralPath $File -Tail $Count -Encoding UTF8)
}

# The build's errors, else the end of its log.
function Get-BuildFailure([string]$Log, [int]$Count) {
    if (-not (Test-Path -LiteralPath $Log)) { return @() }
    $errors = @(Select-String -LiteralPath $Log -Pattern ': error ' -Encoding UTF8 | ForEach-Object { $_.Line.Trim() } | Select-Object -Unique)
    if ($errors.Count -gt 0) { return @($errors | Select-Object -Last $Count) }
    return Get-LastLines $Log $Count
}

function Format-Duration([TimeSpan]$Time) {
    $s = [int][Math]::Round($Time.TotalSeconds)
    if ($s -lt 60) { return "$s s" }
    return "$([int][Math]::Floor($s / 60)) min $($s % 60) s"
}

# --- Windows parts ----------------------------------------------------------------------------------------------

$script:LogFile = $null

function Say([string]$Line) {
    [Console]::Out.WriteLine($Line)
    if ($script:LogFile) { Add-Content -LiteralPath $script:LogFile -Value $Line -Encoding UTF8 }
}

function Stop-Install([string]$Line, $Details) {
    Say $Line
    foreach ($d in @($Details)) { if ($null -ne $d) { Say "  $d" } }
    exit 1
}

function Invoke-Check($Paths) {
    $sdks = @()
    if (Get-Command dotnet -ErrorAction SilentlyContinue) { $sdks = @(& dotnet --list-sdks) }
    $problem = Get-CheckProblem $sdks (Test-Path -LiteralPath $Paths.LibmpvDll) $Paths
    if ($problem) { Say $problem; exit 1 }
    Say 'Ready.'
    exit 0
}

function Close-TryCopies($Paths) {
    $running = Select-TryProcesses @(Get-CimInstance Win32_Process -Filter "Name = 'Coral.Desktop.exe'") $Paths.Builds
    if ($running.Count -eq 0) { return }
    Say 'Closing the last try copy.'
    foreach ($p in $running) {
        $proc = Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue
        if ($null -eq $proc) { continue }
        [void]$proc.CloseMainWindow()
        if (-not $proc.WaitForExit(10000)) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            [void]$proc.WaitForExit(5000)
        }
        if (-not $proc.HasExited) { Stop-Install 'The last try copy did not close.' $p.ExecutablePath }
    }
}

function Invoke-Install($Paths, [string]$Checkout) {
    $task = $env:KIRUNA_TASK_ID
    $commit = $env:KIRUNA_COMMIT
    if (-not (Test-TaskId $task)) { Say 'No task number.'; exit 1 }
    if (-not (Test-Commit $commit)) { Say 'No commit.'; exit 1 }
    if ([string]::IsNullOrEmpty($Checkout) -or -not (Test-Path -LiteralPath $Checkout)) { Say "No checkout at $Checkout."; exit 1 }

    New-Item -ItemType Directory -Force -Path $Paths.Root, $Paths.Builds, $Paths.Data, $Paths.ServerData | Out-Null
    Set-Content -LiteralPath $Paths.Log -Value "Install of task $task ($commit) from $Checkout, $(Get-Date -Format s)" -Encoding UTF8
    $script:LogFile = $Paths.Log
    $name = Get-BuildName $task $commit
    $out = "$($Paths.Builds)\$name"
    Say "Building task $task ($($commit.Substring(0, 7)))."
    $started = Get-Date

    # Building on the \\wsl.localhost share is slow, so copy it here first. bin and obj stay between installs.
    & robocopy $Checkout $Paths.Src /MIR /XD .git bin obj node_modules /NFL /NDL /NJH /NJS /NP /R:1 /W:1 | Out-File -Append -LiteralPath $Paths.Log -Encoding UTF8
    if ($LASTEXITCODE -ge 8) { Stop-Install 'Could not copy the branch.' (Get-LastLines $Paths.Log 10) }

    if (Test-Path -LiteralPath $out) {
        Close-TryCopies $Paths # the same commit again: its build may be the one running
        Remove-Item -LiteralPath $out -Recurse -Force
    }
    & dotnet @(Get-PublishArgs $Paths $task $commit $env:CORAL_TRY_COMMIT_DATE $out) | Out-Null
    if ($LASTEXITCODE -ne 0) { Stop-Install 'Build failed. Last lines of the build:' (Get-BuildFailure $Paths.Log 30) }
    Say "Built in $(Format-Duration ((Get-Date) - $started))."

    Close-TryCopies $Paths
    # The app inherits these. A try build also picks these folders by itself when started by hand.
    $vars = Get-TryEnvironment $Paths
    $env:CORAL_DESKTOP_DATA = $vars.CORAL_DESKTOP_DATA
    $env:CORAL_Paths__Data = $vars.CORAL_Paths__Data
    $before = (Get-LastLines $Paths.AppLog 100000).Count
    # No -Redirect option here. With one, the app inherits this script's own output handles, and kiruna, which reads
    # them through WSL interop, waits until the app closes. Without, Start-Process returns at once.
    $proc = Start-Process -FilePath "$out\Coral.Desktop.exe" -WorkingDirectory $out -PassThru
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline -and -not $proc.HasExited) {
        $proc.Refresh()
        if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($proc.HasExited) {
        $lines = @(Get-LastLines $Paths.AppLog 100000)
        $new = @($lines | Select-Object -Skip $before | Select-Object -Last 20)
        if ($new.Count -eq 0) { $new = @($lines | Select-Object -Last 20) } # the log was rotated
        Stop-Install 'Coral closed after it started. Last lines of its log:' $new
    }

    foreach ($old in (Select-OldBuilds @(Get-ChildItem -LiteralPath $Paths.Builds -Directory | ForEach-Object { $_.Name }) $name)) {
        try { Remove-Item -LiteralPath "$($Paths.Builds)\$old" -Recurse -Force }
        catch { Say "Could not remove $($Paths.Builds)\$old. It is in use." }
    }
    Say "Coral (try $task) is open."
    exit 0
}

function Main($Arguments) {
    $paths = Get-TryPaths $env:LOCALAPPDATA
    switch ($Arguments[0]) {
        'check' { Invoke-Check $paths }
        'install' { Invoke-Install $paths $Arguments[1] }
        default { Say 'Use: try-desktop.ps1 check | install <checkout>'; exit 2 }
    }
}

if ($MyInvocation.InvocationName -ne '.') { Main $args }
