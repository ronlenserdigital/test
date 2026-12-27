# DISPOSABLE MACHINES ONLY. Plants a fake ROB RUN (files, registry, service, task, firewall rule) and runs the real script against it.
if (-not $env:GITHUB_ACTIONS) { throw 'Only for the GitHub test machine: this plants and deletes registry keys, services and files.' }
$ErrorActionPreference = 'Stop'
$script = Join-Path (Split-Path $PSScriptRoot) 'GameCleanup.ps1'
"PowerShell $($PSVersionTable.PSVersion), Windows $([Environment]::OSVersion.Version)"
$fails = New-Object System.Collections.Generic.List[string]; $global:okCount = 0
function Check([string]$What, [bool]$Good) { if ($Good) { $global:okCount++; "  ok    $What" } else { $fails.Add($What); "  FAIL  $What" } }
function Put([string]$Path, $Text = 'x') { [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)); if ($Text -is [byte[]]) { [IO.File]::WriteAllBytes($Path, $Text) } else { [IO.File]::WriteAllText($Path, $Text) } }

# ---- a small drive R: so each scan takes seconds ----
[void](New-Item -ItemType Directory C:\gctest -Force); subst R: C:\gctest
$game = 'R:\Steam\steamapps\common\ROB RUN'; $kid = 'R:\Users\kid'
Put "$game\RobRun.exe"; Put "$game\CrimeClient.exe"; Put "$game\EasyAntiCheat\start_protected_game.exe"; Put "$game\data\level.bin" 'level'; Put "$game\locked.log" 'locked'
(Get-Item "$game\data\level.bin").Attributes = 'ReadOnly,Hidden'
Put 'R:\Victim\precious.txt' 'keep'
cmd /c mklink /J "$game\link" R:\Victim | Out-Null
$long = "$kid\AppData\LocalLow\Kefir\ROB RUN\" + ('d' * 100) + '\' + ('e' * 100); cmd /c "mkdir `"\\?\$long`"" 2>&1 | Out-Null
Put "$kid\AppData\LocalLow\Kefir\ROB RUN\player_prefs\a.dat" 'save'
Put "$kid\AppData\Roaming\Tool\app.log" 'started R:\Steam\steamapps\common\ROB RUN\RobRun.exe'
Put "$kid\Desktop\Play.url" "[InternetShortcut]`r`nURL=steam://rungameid/4262460`r`n"
Put "$kid\Videos\ROB RUN\clip.mp4"; Put "$kid\Documents\taxes.txt" 'taxes'
Put 'R:\Steam\steamapps\appmanifest_4262460.acf' "`"AppState`"`n{`n`t`"installdir`"`t`t`"ROB RUN`"`n}"
Put 'R:\Steam\steamapps\appmanifest_730.acf' "`"AppState`"`n{`n`t`"installdir`"`t`t`"OtherGame`"`n}"
Put 'R:\Steam\steamapps\common\OtherGame\other.exe'
Put 'R:\Steam\userdata\1\config\localconfig.vdf' "`"apps`"`n{`n`t`"730`"`n`t{`n`t`t`"Playtime`"`t`t`"9`"`n`t}`n`t`"4262460`"`n`t{`n`t`t`"Playtime`"`t`t`"5`"`n`t}`n}"
Put 'R:\Steam\userdata\1\4262460\remote\s.dat'
Put 'C:\Windows\Prefetch\CRIMECLIENT.EXE-AAAA1111.pf'
Put 'C:\ProgramData\Microsoft\Windows\WER\ReportArchive\AppCrash_CrimeClient.exe_ab\Report.wer'
Put 'C:\Program Files (x86)\EasyAntiCheat_EOS\EasyAntiCheat_EOS.exe'

# ---- registry ----
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$exe = "$game\RobRun.exe"
function Reg-Set($Key, $Name, $Value, $Type = 'String') { if (-not (Test-Path -LiteralPath $Key)) { [void](New-Item $Key -Force) }; [void](New-ItemProperty -LiteralPath $Key -Name $Name -Value $Value -PropertyType $Type -Force) }
Reg-Set 'HKCU:\Software\Valve\Steam' 'SteamPath' 'r:/steam'
Reg-Set 'HKCU:\Software\Valve\Steam\Apps\4262460' 'Installed' 1 'DWord'
Reg-Set 'HKCU:\Software\Kefir\ROB RUN' 'Screen_h1' 1080 'DWord'; Reg-Set 'HKCU:\Software\Kefir\ROB RUN' 'multi' @('a', 'b') 'MultiString'
Reg-Set 'HKCU:\Software\OtherApp' "$exe" '%TEMP%\x' 'ExpandString'; Reg-Set 'HKCU:\Software\OtherApp' 'keep' 'mine'; Reg-Set 'HKCU:\Software\OtherApp' "bin $exe" ([byte[]](1, 2, 255)) 'Binary'; Reg-Set 'HKCU:\Software\OtherApp' "q $exe" 5 'QWord'
Reg-Set 'HKCU:\System\GameConfigStore\Children\gc-test' 'MatchedExeFullPath' $exe; Reg-Set 'HKCU:\System\GameConfigStore\Children\gc-test' 'Type' 1 'DWord'
$audio = 'HKCU:\Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore\gc_0'; [void](New-Item $audio -Force -Value "{2}.x|\Device\HarddiskVolume3\Steam\steamapps\common\ROB RUN\RobRun.exe%b{0}")
$ua = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count'
Reg-Set $ua 'E:\Fgrnz\fgrnznccf\pbzzba\EBO EHA\EboEha.rkr' ([byte[]](1, 2)) 'Binary'
Reg-Set 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs' '0' ([Text.Encoding]::Unicode.GetBytes("ROB RUN.url`0")) 'Binary'
$un = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall'
Reg-Set "$un\Steam App 4262460" 'DisplayName' 'ROB RUN'
Reg-Set "$un\OtherTool" 'DisplayName' 'ROB RUN Stats Overlay'; Reg-Set "$un\OtherTool" 'Comments' 'Overlay for ROB RUN'
Reg-Set 'HKLM:\SOFTWARE\Microsoft\Tracing\CrimeClient_RASAPI32' 'EnableFileTracing' 0 'DWord'
Reg-Set 'HKLM:\SOFTWARE\Microsoft\RADAR\HeapLeakDetection\DiagnosedApplications\CrimeClient.exe' 'LastDetectionTime' 1 'QWord'
# a second, signed-out Windows user
Reg-Set 'HKCU:\Software\RRCSeed\Software\Kefir\ROB RUN' 'kidvalue' 'yes'
reg.exe save HKCU\Software\RRCSeed "$kid\NTUSER.DAT" /y | Out-Null; reg.exe delete HKCU\Software\RRCSeed /f | Out-Null
Reg-Set 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\S-1-5-21-1-1-1-1099' 'ProfileImagePath' $kid 'ExpandString'
[void](New-Service -Name RobRunSvc -BinaryPathName "`"$exe`"" -StartupType Manual)
[void](New-Service -Name EasyAntiCheat_EOS -BinaryPathName '"C:\Program Files (x86)\EasyAntiCheat_EOS\EasyAntiCheat_EOS.exe"' -StartupType Manual)
[void](Register-ScheduledTask -TaskName 'GC updater' -Action (New-ScheduledTaskAction -Execute $exe))
[void](New-NetFirewallRule -DisplayName 'rob run.exe' -Direction Inbound -Program $exe)
try { Enable-ComputerRestore -Drive 'C:\' } catch { "System Restore not available here: $($_.Exception.Message)" }

# ---- stand-ins: typed answers, and only R: is scanned ----
function global:Get-CimInstance {
    if ("$($args[0])" -eq 'Win32_LogicalDisk') {
        $d = if ((Get-PSCallStack)[1].Command -eq 'Invoke-FullScan') { @('R:') } else { @('C:', 'R:') }
        return @($d | ForEach-Object { [pscustomobject]@{ DeviceID = $_ } })
    }
    CimCmdlets\Get-CimInstance @args
}
function global:Read-Host([string]$Prompt) {
    $a = ''
    foreach ($k in $global:Answers.Keys) { if ($Prompt -match $k) { $a = $global:Answers[$k]; break } }
    Write-Host "? $Prompt  >> '$a'"; $a
}
function Run-Cleaner([string]$Title, $Map) {
    $global:Answers = $Map; $sw = [Diagnostics.Stopwatch]::StartNew()
    Write-Host "`n################ $Title"
    $all = New-Object System.Collections.Generic.List[string]
    & $script *>&1 | ForEach-Object {
        $line = if ($_ -is [Management.Automation.ErrorRecord]) { "!!ERROR $_ at $($_.InvocationInfo.ScriptLineNumber): $($_.InvocationInfo.Line.Trim())" } else { "$_" }
        $all.Add($line); Write-Host ("{0,5:N0}s  {1}" -f $sw.Elapsed.TotalSeconds, $line)
    }
    Write-Host "################ $Title took $([int]$sw.Elapsed.TotalSeconds) s"
    $all -join "`n"
}
function Snap { $o = @(); foreach ($k in 'HKCU\Software\Valve\Steam', 'HKCU\Software\Kefir', 'HKCU\Software\OtherApp', 'HKCU\System\GameConfigStore\Children\gc-test', 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 4262460', 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OtherTool', 'HKLM\SOFTWARE\Microsoft\Tracing\CrimeClient_RASAPI32', 'HKLM\SOFTWARE\Microsoft\RADAR\HeapLeakDetection\DiagnosedApplications\CrimeClient.exe', 'HKCU\Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore\gc_0') { $o += reg.exe query $k /s 2>&1 | ForEach-Object { "$_" } }
    $o += Get-ChildItem R:\ -Recurse -Force -File | Where-Object { $_.FullName -notmatch 'NTUSER|GameCleanupBackup' } | Sort-Object FullName | ForEach-Object { "$($_.FullName) $($_.Length) $($_.Attributes)" }
    $o -join "`n" }
function KidHas { reg.exe load HKU\kidcheck "$kid\NTUSER.DAT" 2>&1 | Out-Null; $r = Test-Path 'Registry::HKEY_USERS\kidcheck\Software\Kefir\ROB RUN'; [GC]::Collect(); [GC]::WaitForPendingFinalizers(); reg.exe unload HKU\kidcheck 2>&1 | Out-Null; $r }

$before = Snap
Check 'planted: second user has the game key' (KidHas)

# ---- RUN 1: sure items only, one file locked, backup kept ----
$lock = [IO.File]::Open("$game\locked.log", 'Open', 'Read', 'None')
$t1 = Run-Cleaner 'RUN 1: delete sure matches, keep backup' ([ordered]@{ '^PICK = one by one \(safest\)' = ''; '^ALL = delete' = 'ALL'; 'verification scan' = 'YES' })
$lock.Close()
Check 'no PowerShell errors' ($t1 -notmatch '!!ERROR')
Check 'remembered folder and .exe names' ($t1 -match 'Program files remembered: 3')
Check 'game .exe gone' (-not (Test-Path $exe))
Check 'locked file waits, was not lost' ((Test-Path "$game\locked.log") -and $t1 -match 'In use, waiting')
Check 'save folder gone, empty Kefir folder gone' (-not (Test-Path "$kid\AppData\LocalLow\Kefir"))
Check 'junction target untouched' ((Get-Content R:\Victim\precious.txt) -eq 'keep')
Check 'other Steam game untouched' (Test-Path R:\Steam\steamapps\common\OtherGame\other.exe)
Check 'personal video only listed as doubtful, still there' ((Test-Path "$kid\Videos\ROB RUN\clip.mp4") -and $t1 -match 'personal folder')
Check 'Steam config: game removed, other game kept' (((Get-Content -Raw R:\Steam\userdata\1\config\localconfig.vdf) -notmatch '4262460') -and ((Get-Content -Raw R:\Steam\userdata\1\config\localconfig.vdf) -match '730'))
Check 'HKCU Kefir key gone, with empty parent' (-not (Test-Path HKCU:\Software\Kefir))
Check 'second user cleaned' (-not (KidHas))
Check 'volume-mixer key fully gone' (-not (Test-Path $audio))
Check 'Game Bar key gone' (-not (Test-Path HKCU:\System\GameConfigStore\Children\gc-test))
Check 'UserAssist record gone' (@((Get-Item $ua).GetValueNames() -match 'EBO EHA').Count -eq 0)
Check 'recent-documents list cleared' (-not (Test-Path HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs) -or -not (Get-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs -Name 0 -ErrorAction SilentlyContinue))
Check 'BUG FIX: other program''s uninstall entry untouched' ((Get-ItemProperty "$un\OtherTool").DisplayName -eq 'ROB RUN Stats Overlay')
Check 'other program''s entry shown as left alone' ($t1 -match 'Left alone[\s\S]*OtherTool')
Check 'own uninstall entry gone' (-not (Test-Path "$un\Steam App 4262460"))
Check 'OtherApp: own value kept' ((Get-ItemProperty HKCU:\Software\OtherApp).keep -eq 'mine')
Check 'OtherApp: game values gone' (@((Get-Item HKCU:\Software\OtherApp).GetValueNames()).Count -eq 1)
Check 'service gone' (-not (Get-Service RobRunSvc -ErrorAction SilentlyContinue))
Check 'task gone' (-not (Get-ScheduledTask 'GC updater' -ErrorAction SilentlyContinue))
Check 'firewall rule gone' (-not (Get-NetFirewallRule -DisplayName 'rob run.exe' -ErrorAction SilentlyContinue))
Check 'exe-named diagnostics are doubtful, still there' (Test-Path HKLM:\SOFTWARE\Microsoft\Tracing\CrimeClient_RASAPI32)
Check 'backup folders exist on both drives' ((Test-Path C:\GameCleanupBackup) -and (Test-Path R:\GameCleanupBackup))
$acl = (Get-Acl C:\GameCleanupBackup).Access | ForEach-Object { $_.IdentityReference.Value }
Check "backup folder is admin-only ($($acl -join ', '))" (@($acl | Where-Object { $_ -notmatch 'Administrators|SYSTEM' }).Count -eq 0)
"restore point: $(if ($t1 -match 'Restore point created') { 'created' } else { 'not possible on this machine' })"

# ---- RUN 2: UNDO ----
$t2 = Run-Cleaner 'RUN 2: UNDO' ([ordered]@{ '^UNDO = ' = 'UNDO' })
Check 'undo: no errors' ($t2 -notmatch '!!ERROR')
Check 'undo: nothing failed' ($t2 -match 'Could not put back: 0')
$after = Snap
$diff = @(Compare-Object ($before -split "`n") ($after -split "`n"))
$diff | Select-Object -First 25 | ForEach-Object { "    diff $($_.SideIndicator) $($_.InputObject)" }
Check 'undo: files and registry identical to before' ($diff.Count -eq 0)
Check 'undo: second user restored' (KidHas)
Check 'undo: task restored' ([bool](Get-ScheduledTask 'GC updater' -ErrorAction SilentlyContinue))
Check 'undo: junction is still a link to the same place' ((Test-Path "$game\link\precious.txt") -and ((Get-Item "$game\link").Attributes -band [IO.FileAttributes]::ReparsePoint))
Check 'undo: backup folders gone' (-not (Test-Path C:\GameCleanupBackup) -and -not (Test-Path R:\GameCleanupBackup))

# ---- RUN 3: everything, for good ----
$t3 = Run-Cleaner 'RUN 3: everything, delete backup, verify' ([ordered]@{ '^PICK = one by one \(safest\)' = 'ALL'; '^ALL = delete' = 'ALL'; 'Easy Anti-Cheat service' = 'YES'; '^DELETE-BACKUP = ' = 'DELETE-BACKUP'; 'verification scan' = 'YES' })
Check 'final: no errors' ($t3 -notmatch '!!ERROR')
Check 'final: exe-named diagnostics gone' (-not (Test-Path HKLM:\SOFTWARE\Microsoft\Tracing\CrimeClient_RASAPI32) -and -not (Test-Path HKLM:\SOFTWARE\Microsoft\RADAR\HeapLeakDetection\DiagnosedApplications\CrimeClient.exe))
Check 'final: prefetch file and crash report gone' (-not (Test-Path 'C:\Windows\Prefetch\CRIMECLIENT.EXE-AAAA1111.pf') -and -not (Test-Path 'C:\ProgramData\Microsoft\Windows\WER\ReportArchive\AppCrash_CrimeClient.exe_ab'))
Check 'final: Easy Anti-Cheat gone' (-not (Get-Service EasyAntiCheat_EOS -ErrorAction SilentlyContinue) -and -not (Test-Path 'C:\Program Files (x86)\EasyAntiCheat_EOS'))
Check 'final: backup folders gone' (-not (Test-Path C:\GameCleanupBackup) -and -not (Test-Path R:\GameCleanupBackup))
Check 'final: scan says 0 traces' ($t3 -match 'VERIFIED: no traces found')
Check 'final: free-space wipe is offered with drives (old $S/$s bug)' ($t3 -match '\? Wipe free space')
Check 'final: unrelated things survive' ((Test-Path "$kid\Documents\taxes.txt") -and (Test-Path R:\Victim\precious.txt) -and (Test-Path R:\Steam\steamapps\common\OtherGame\other.exe) -and (Test-Path "$un\OtherTool"))

"`n$global:okCount passed, $($fails.Count) failed"
if ($fails.Count) { $fails | ForEach-Object { "FAILED: $_" }; exit 1 }
