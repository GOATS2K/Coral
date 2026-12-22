# Tests for try-desktop.ps1's parts that run without Windows. pwsh -NoProfile -File .kiruna/try-desktop.test.ps1
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'try-desktop.ps1'
. $script

$script:Failed = 0
function Check([string]$Name, $Actual, $Expected) {
    $a = @($Actual) -join '|'
    $e = @($Expected) -join '|'
    if ($a -ceq $e) { Write-Host "ok   $Name" }
    else { Write-Host "FAIL $Name`n     got:  $a`n     want: $e"; $script:Failed++ }
}

$p = Get-TryPaths 'C:\Users\u\AppData\Local'
Check 'root is Coral Try in local app data' $p.Root 'C:\Users\u\AppData\Local\Coral Try'
Check 'a trailing \ is fine' (Get-TryPaths 'C:\Users\u\AppData\Local\').Root 'C:\Users\u\AppData\Local\Coral Try'
Check 'builds' $p.Builds 'C:\Users\u\AppData\Local\Coral Try\builds'
Check 'libmpv' $p.LibmpvDll 'C:\Users\u\AppData\Local\Coral Try\libmpv\win-x64\libmpv-2.dll'
Check 'app log in the try data' $p.AppLog 'C:\Users\u\AppData\Local\Coral Try\data\logs\coral-desktop.log'

$envs = Get-TryEnvironment $p
Check 'app data' $envs.CORAL_DESKTOP_DATA 'C:\Users\u\AppData\Local\Coral Try\data'
Check 'built-in server data' $envs.CORAL_Paths__Data 'C:\Users\u\AppData\Local\Coral Try\data\server'
foreach ($v in $envs.Values) {
    Check "$v is in Coral Try" (Test-UnderFolder $v $p.Root) $true
    Check "$v is not the user's Coral Desktop" (Test-UnderFolder $v 'C:\Users\u\AppData\Roaming\Coral Desktop') $false
    Check "$v is not the user's Coral" (Test-UnderFolder $v 'C:\Users\u\AppData\Local\Coral') $false
}

Check 'task 429' (Test-TaskId '429') $true
Check 'empty task' (Test-TaskId '') $false
Check 'task with text' (Test-TaskId '429; rm') $false
Check 'commit' (Test-Commit 'a0e5298e1234567890abcdef1234567890abcdef') $true
Check 'short commit' (Test-Commit 'a0e52') $false
Check 'commit with text' (Test-Commit 'main') $false
Check 'build name' (Get-BuildName '429' 'A0E5298E1234') '429-a0e5298'

$out = "$($p.Builds)\429-a0e5298"
$a = Get-PublishArgs $p '429' 'a0e5298e12' '2026-12-22T05:04:08+00:00' $out
Check 'the project' $a[1] 'C:\Users\u\AppData\Local\Coral Try\src\src\clients\Coral.Desktop\Coral.Desktop.csproj'
Check 'win-x64' ($a -contains 'win-x64') $true
Check 'no build servers left running' ($a -contains '--disable-build-servers') $true
Check 'the output' $a[($a.IndexOf('-o') + 1)] $out
Check 'libmpv dir ends in /' ($a -contains '-p:CoralLibmpvDir=C:\Users\u\AppData\Local\Coral Try\libmpv/') $true
Check 'no argument ends in \' (@($a | Where-Object { $_.EndsWith('\') }).Count) 0
Check 'the task' ($a -contains '-p:CoralTryTask=429') $true
Check 'the commit' ($a -contains '-p:SourceRevisionId=a0e5298e12') $true
Check 'the date' ($a -contains '-p:CoralCommitDate=2026-12-22T05:04:08+00:00') $true
foreach ($skip in 'SkipEssentiaBuild', 'SkipFrontendBuild', 'SkipSwaggerGen') {
    Check "skips $skip" ($a -contains "-p:$skip=true") $true
}
Check 'the log' ($a -contains "-flp:logfile=$($p.Log);append;verbosity=normal") $true
Check 'no date, no date argument' (@(Get-PublishArgs $p '429' 'a0e5298e12' '' $out | Where-Object { $_ -like '*CoralCommitDate*' }).Count) 0

$procs = @(
    [pscustomobject]@{ ProcessId = 1; ExecutablePath = 'C:\Users\u\AppData\Local\Coral Try\builds\428-1234567\Coral.Desktop.exe' },
    [pscustomobject]@{ ProcessId = 2; ExecutablePath = 'c:\users\u\appdata\local\coral try\BUILDS\427-7654321\Coral.Desktop.exe' },
    [pscustomobject]@{ ProcessId = 3; ExecutablePath = 'C:\Program Files\Coral\Coral.Desktop.exe' },
    [pscustomobject]@{ ProcessId = 4; ExecutablePath = 'C:\Users\u\AppData\Local\Coral Try\buildsX\Coral.Desktop.exe' },
    [pscustomobject]@{ ProcessId = 5; ExecutablePath = 'C:\Users\u\AppData\Local\Coral Try\src\Coral.Desktop.exe' },
    [pscustomobject]@{ ProcessId = 6; ExecutablePath = $null }
)
Check 'only try builds are try copies' (@(Select-TryProcesses $procs $p.Builds | ForEach-Object { $_.ProcessId })) @(1, 2)
Check 'no processes' (@(Select-TryProcesses @() $p.Builds).Count) 0

Check 'old builds' (Select-OldBuilds @('427-7654321', '429-a0e5298', '428-1234567') '429-a0e5298') @('427-7654321', '428-1234567')
Check 'only the new build' (@(Select-OldBuilds @('429-a0e5298') '429-a0e5298').Count) 0

Check 'sdk 11' (Test-HasSdk11 @('9.0.100 [C:\Program Files\dotnet\sdk]', '11.0.100 [C:\Program Files\dotnet\sdk]')) $true
Check 'no sdk 11' (Test-HasSdk11 @('9.0.100 [C:\Program Files\dotnet\sdk]', '10.0.100 [x]')) $false
Check 'no dotnet' (Test-HasSdk11 @()) $false
Check 'check: no sdk' (Get-CheckProblem @() $true $p) 'No .NET 11 SDK on Windows.'
Check 'check: no libmpv' (Get-CheckProblem @('11.0.100 [x]') $false $p) 'No libmpv. Put libmpv-2.dll in C:\Users\u\AppData\Local\Coral Try\libmpv\win-x64.'
Check 'check: ready' (Get-CheckProblem @('11.0.100 [x]') $true $p) $null

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("try-desktop-test-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $f = Join-Path $tmp 'log.txt'
    Set-Content -LiteralPath $f -Value (1..50 | ForEach-Object { "line $_" })
    Check 'last 3 lines' (Get-LastLines $f 3) @('line 48', 'line 49', 'line 50')
    Check 'a short file' (Get-LastLines $f 100).Count 50
    Check 'no file' (@(Get-LastLines (Join-Path $tmp 'none') 3).Count) 0

    $b = Join-Path $tmp 'build.log'
    Set-Content -LiteralPath $b -Value @('Restore complete', '  X.cs(1,2): error CS1002: ; expected [C:\x.csproj]', 'more', '  X.cs(1,2): error CS1002: ; expected [C:\x.csproj]', 'Build FAILED.')
    Check 'build errors, once each' (Get-BuildFailure $b 30) 'X.cs(1,2): error CS1002: ; expected [C:\x.csproj]'
    Set-Content -LiteralPath $b -Value @('one', 'two', 'three')
    Check 'no error lines: the end of the log' (Get-BuildFailure $b 2) @('two', 'three')
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force }

Check '12 s' (Format-Duration ([TimeSpan]::FromSeconds(12.4))) '12 s'
Check '1 min 12 s' (Format-Duration ([TimeSpan]::FromSeconds(72))) '1 min 12 s'
Check '10 min 0 s' (Format-Duration ([TimeSpan]::FromMinutes(10))) '10 min 0 s'

# Windows PowerShell 5.1 has none of 7's newer syntax. Comments and strings aside, a rough check is enough.
$code = Get-Content -LiteralPath $script | Where-Object { $_ -notmatch '^\s*#' }
Check 'no ?? or ?.' (@($code | Where-Object { $_ -match '\?\?|\?\.' }).Count) 0
Check 'no && or ||' (@($code | Where-Object { $_ -match '&&|\|\|' }).Count) 0
Check 'no ternary' (@($code | Where-Object { $_ -match '\)\s*\?\s' }).Count) 0
Check 'ASCII only (5.1 reads a file with no BOM as ANSI)' (@([IO.File]::ReadAllBytes($script) | Where-Object { $_ -gt 127 }).Count) 0

# The app is started with no -Redirect option, so it never holds the script's output and the install ends at once.
$starts = @($code | Where-Object { $_ -match 'Start-Process' })
Check 'one Start-Process' $starts.Count 1
Check 'Start-Process without -Redirect' (@($starts | Where-Object { $_ -match '-Redirect' }).Count) 0
Check 'the app data is set with $env:' (@($code | Where-Object { $_ -match '^\s*\$env:CORAL_DESKTOP_DATA = \$vars\.CORAL_DESKTOP_DATA$' }).Count) 1
Check 'the server data is set with $env:' (@($code | Where-Object { $_ -match '^\s*\$env:CORAL_Paths__Data = \$vars\.CORAL_Paths__Data$' }).Count) 1

# One encoding in install.log: every read and write names UTF-8 (5.1 defaults to ANSI or UTF-16 per cmdlet).
$io = @($code | Where-Object { $_ -match '\b(Set-Content|Add-Content|Out-File|Get-Content|Select-String)\b' })
Check 'file reads and writes found' ($io.Count -ge 5) $true
Check 'every read and write is UTF-8' (@($io | Where-Object { $_ -notmatch '-Encoding UTF8\b' }).Count) 0

# The script parses, and a dot-source runs nothing.
$errors = $null
[void][Management.Automation.Language.Parser]::ParseFile($script, [ref]$null, [ref]$errors)
Check 'parses' (@($errors).Count) 0

if ($script:Failed -gt 0) { Write-Host "$($script:Failed) failed"; exit 1 }
Write-Host 'All passed.'
