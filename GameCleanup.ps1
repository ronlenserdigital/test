#Requires -Version 5.1
<#
  GameCleanup.ps1 - remove local traces of ROB RUN (Steam app 4262460) from this PC.
  Windows PowerShell 5.1+. Elevates itself to Administrator.
  Scans first. Nothing is deleted until you answer ALL or PICK for that category.

  Build EXE (on Windows, once):
    Install-Module ps2exe -Scope CurrentUser
    Invoke-ps2exe .\GameCleanup.ps1 .\GameCleanup.exe -x64 -requireAdmin -title 'Game Cleanup'
#>

# ---- Settings -------------------------------------------------------------
$AppId      = '4262460'
$ExtraNames = @()   # Optional: developer/publisher folder names from the store page, e.g. @('StudioName')
# ---------------------------------------------------------------------------

$ErrorActionPreference = 'Continue'
try { $Host.UI.RawUI.WindowTitle = 'Game Cleanup' } catch {}

function Finish([string]$msg) {
    if ($msg) { Write-Host $msg }
    Read-Host 'Press Enter to close' | Out-Null
    exit
}

# ---- Auto-elevate ---------------------------------------------------------
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($PSCommandPath -and $PSCommandPath -match '\.ps1$') {
        try {
            Start-Process powershell.exe -Verb RunAs -ErrorAction Stop -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
            exit
        } catch { Finish 'Administrator rights were declined. Nothing was changed.' }
    }
    Finish 'Run this as Administrator (right-click > Run as administrator).'
}

# ---- Patterns ---------------------------------------------------------------
function ConvertTo-Rot13([string]$s) {
    -join ($s.ToCharArray() | ForEach-Object {
        $c = [int]$_
        if ($c -ge 65 -and $c -le 90) { [char](65 + ($c - 65 + 13) % 26) }
        elseif ($c -ge 97 -and $c -le 122) { [char](97 + ($c - 97 + 13) % 26) }
        else { $_ }
    })
}
$extra      = @($ExtraNames | Where-Object { $_ })
$pattern    = '(?i)' + ((@('rob[ ._-]*run', "(?<!\d)$AppId(?!\d)") + @($extra | ForEach-Object { [regex]::Escape($_) })) -join '|')
$rotPattern = '(?i)' + ((@('ebo[ ._-]*eha') + @($extra | ForEach-Object { [regex]::Escape((ConvertTo-Rot13 $_)) })) -join '|')   # UserAssist stores names in ROT13
$regTerms   = @('rob*run', $AppId, 'ebo*eha') + $extra + @($extra | ForEach-Object { ConvertTo-Rot13 $_ })

$selfPaths = @($PSCommandPath, [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName) | Where-Object { $_ }

if (-not ('CleanupNative.Kernel' -as [type])) {
    Add-Type -Namespace CleanupNative -Name Kernel -MemberDefinition '[DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool MoveFileEx(string lpExistingFileName, string lpNewFileName, int dwFlags);'
}

$script:removed = 0; $script:onReboot = 0; $script:failed = 0

# ---- Delete helpers -----------------------------------------------------------
# Deletes bottom-up; never follows junctions/symlinks (removes the link only).
# Locked items are scheduled for deletion at next reboot.
function Remove-Tree([string]$p) {
    try { $info = Get-Item -LiteralPath $p -Force -ErrorAction Stop } catch { return }
    $isDir  = [bool]($info.Attributes -band [IO.FileAttributes]::Directory)
    $isLink = [bool]($info.Attributes -band [IO.FileAttributes]::ReparsePoint)
    if ($isDir -and -not $isLink) {
        $kids = @(); try { $kids = $info.GetFileSystemInfos() } catch {}
        foreach ($c in $kids) { Remove-Tree $c.FullName }
    }
    try {
        try { $info.Attributes = [IO.FileAttributes]::Normal } catch {}
        if ($isDir) { [IO.Directory]::Delete($info.FullName, $false) } else { [IO.File]::Delete($info.FullName) }
        $script:removed++
    } catch {
        if ([CleanupNative.Kernel]::MoveFileEx($info.FullName, $null, 4)) {
            $script:onReboot++; Write-Host "    Locked - deletes on reboot: $($info.FullName)" -ForegroundColor Yellow
        } else {
            $script:failed++; Write-Warning "    Failed: $($info.FullName) - $($_.Exception.Message)"
        }
    }
}

function Get-RegBase([string]$full) {
    $hive, $sub = $full -split '\\', 2
    $h = switch ($hive) {
        'HKEY_LOCAL_MACHINE' { [Microsoft.Win32.RegistryHive]::LocalMachine }
        'HKEY_USERS'         { [Microsoft.Win32.RegistryHive]::Users }
        'HKEY_CURRENT_USER'  { [Microsoft.Win32.RegistryHive]::CurrentUser }
        default              { $null }
    }
    if ($null -eq $h) { return $null }
    [pscustomobject]@{ Base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($h, [Microsoft.Win32.RegistryView]::Registry64); Sub = $sub }
}

function Remove-RegKey([string]$full) {
    $r = Get-RegBase $full
    if (-not $r -or -not $r.Sub) { return }
    $i = $r.Sub.LastIndexOf('\')
    if ($i -lt 0) { $r.Base.Close(); return }   # never delete a whole user hive
    $parentPath = $r.Sub.Substring(0, $i); $leaf = $r.Sub.Substring($i + 1)
    try {
        $k = $r.Base.OpenSubKey($parentPath, $true)
        if ($k) {
            $child = $k.OpenSubKey($leaf)
            if ($child) { $child.Close(); $k.DeleteSubKeyTree($leaf, $false); $script:removed++; Write-Host "    Removed key: $full" -ForegroundColor Green }
            $k.Close()
        }
    } catch { $script:failed++; Write-Warning "    Failed: $full - $($_.Exception.Message)" }
    finally { $r.Base.Close() }
}

function Remove-RegValue($v) {
    $r = Get-RegBase $v.Key
    if (-not $r) { return }
    try {
        $k = $r.Base.OpenSubKey($r.Sub, $true)
        if ($k) {
            if ($k.GetValueNames() -contains $v.Name) { $k.DeleteValue($v.Name); $script:removed++; Write-Host "    Removed value: $($v.Label)" -ForegroundColor Green }
            $k.Close()
        }
    } catch { $script:failed++; Write-Warning "    Failed: $($v.Label) - $($_.Exception.Message)" }
    finally { $r.Base.Close() }
}

function Invoke-Review([string]$title, $items, [scriptblock]$label, [scriptblock]$action, [string]$note) {
    $items = @($items)
    if ($items.Count -eq 0) { return }
    Write-Host ''
    Write-Host "=== $title ($($items.Count)) ===" -ForegroundColor Cyan
    if ($note) { Write-Host "  $note" -ForegroundColor Yellow }
    $n = 0
    foreach ($it in $items) { $n++; Write-Host ('  [{0}] {1}' -f $n, (& $label $it)) }
    $a = Read-Host 'ALL = delete everything listed, PICK = choose one by one, Enter = skip'
    if ($a -eq 'ALL') { foreach ($it in $items) { & $action $it } }
    elseif ($a -eq 'PICK') {
        foreach ($it in $items) { if ((Read-Host "  Delete $(& $label $it) ? (YES / Enter)") -eq 'YES') { & $action $it } }
    }
}

function Test-BytesMatch([byte[]]$b) {
    if (-not $b -or $b.Length -lt 2) { return $false }
    $u = [Text.Encoding]::Unicode
    $t = $u.GetString($b) + "`n" + $u.GetString($b, 1, $b.Length - 1) + "`n" + [Text.Encoding]::Default.GetString($b)
    return [bool]($t -match $pattern)
}

function Get-RecycleOriginal([string]$iPath) {
    try { $b = [IO.File]::ReadAllBytes($iPath) } catch { return $null }
    if ($b.Length -lt 28) { return $null }
    if ([BitConverter]::ToInt64($b, 0) -ge 2) {
        $n = [BitConverter]::ToInt32($b, 24)
        $s = [Text.Encoding]::Unicode.GetString($b, 28, [Math]::Min($n * 2, $b.Length - 28))
    } else {
        $s = [Text.Encoding]::Unicode.GetString($b, 24, [Math]::Min(520, $b.Length - 24))
    }
    return $s.Split([char]0)[0]
}

# ---- Start --------------------------------------------------------------------
Write-Host 'Game Cleanup - ROB RUN (Steam app 4262460)' -ForegroundColor Cyan
Write-Host 'Before continuing: in Steam, turn OFF Steam Cloud for the game and uninstall it.'
Read-Host 'Press Enter when done' | Out-Null

$steamProcs = 'steam', 'steamwebhelper', 'steamservice'
while (Get-Process $steamProcs -ErrorAction SilentlyContinue) {
    $a = Read-Host 'Steam is running. Exit Steam then press Enter, or type KILL to force-close it'
    if ($a -eq 'KILL') { Get-Process $steamProcs -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 2 }
}

$gameProcs = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $PID -and ($_.ProcessName -match $pattern -or "$($_.Path)" -match $pattern) })
Invoke-Review 'Running game processes' $gameProcs { param($p) "$($p.ProcessName) (PID $($p.Id)) $($p.Path)" } { param($p) Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }

# Load registry hives of users who are not signed in, so their settings get scanned too.
$loadedHives = New-Object System.Collections.Generic.List[string]
Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList' -ErrorAction SilentlyContinue | ForEach-Object {
    $sid = $_.PSChildName
    $prof = (Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction SilentlyContinue).ProfileImagePath
    if (-not $prof) { return }
    $prof = [Environment]::ExpandEnvironmentVariables($prof)
    foreach ($h in @(@('', "$prof\NTUSER.DAT"), @('_Classes', "$prof\AppData\Local\Microsoft\Windows\UsrClass.dat"))) {
        if (Test-Path -LiteralPath "Registry::HKEY_USERS\$sid$($h[0])") { continue }
        if (-not (Test-Path -LiteralPath $h[1])) { continue }
        $mount = "HKU\GC_$sid$($h[0])"
        & reg.exe load $mount $h[1] 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { $loadedHives.Add($mount) }
    }
}

try {
    # ---- File system scan ------------------------------------------------------
    $fileHits = New-Object System.Collections.Generic.List[string]
    $lnkCand  = New-Object System.Collections.Generic.List[string]
    $jumpCand = New-Object System.Collections.Generic.List[string]
    $binCand  = New-Object System.Collections.Generic.List[string]
    $dirsSeen = 0; $unreadable = 0
    $drives = @(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | ForEach-Object { $_.DeviceID + '\' })
    foreach ($drive in $drives) {
        Write-Host "Scanning $drive (this takes a while)..."
        $stack = New-Object 'System.Collections.Generic.Stack[string]'
        $stack.Push($drive)
        while ($stack.Count -gt 0) {
            $dir = $stack.Pop()
            try { $entries = (New-Object IO.DirectoryInfo $dir).GetFileSystemInfos() } catch { $unreadable++; continue }
            $dirsSeen++
            if ($dirsSeen % 20000 -eq 0) { Write-Host "  $dirsSeen folders scanned..." }
            foreach ($e in $entries) {
                $full = $e.FullName
                if ($selfPaths -contains $full) { continue }
                $isDir  = [bool]($e.Attributes -band [IO.FileAttributes]::Directory)
                $isLink = [bool]($e.Attributes -band [IO.FileAttributes]::ReparsePoint)
                if ($e.Name -match $pattern) { $fileHits.Add($full); continue }
                if ($isDir) { if (-not $isLink) { $stack.Push($full) }; continue }
                $ext = $e.Extension.ToLowerInvariant()
                if ($ext -eq '.lnk' -or $ext -eq '.url') { if ($e.Length -lt 1MB) { $lnkCand.Add($full) } }
                elseif ($ext -eq '.automaticdestinations-ms' -or $ext -eq '.customdestinations-ms') { $jumpCand.Add($full) }
                elseif ($e.Name.StartsWith('$I') -and $dir -like '*\$Recycle.Bin\*') { $binCand.Add($full) }
            }
        }
    }

    Write-Host 'Checking shortcuts, jump lists and Recycle Bin contents...'
    $lnkHits  = @($lnkCand  | Where-Object { try { Test-BytesMatch ([IO.File]::ReadAllBytes($_)) } catch { $false } })
    $jumpHits = @($jumpCand | Where-Object { try { Test-BytesMatch ([IO.File]::ReadAllBytes($_)) } catch { $false } })
    $binHits  = @($binCand | ForEach-Object {
        $orig = Get-RecycleOriginal $_
        if ($orig -and $orig -match $pattern) {
            [pscustomobject]@{ I = $_; R = [IO.Path]::Combine([IO.Path]::GetDirectoryName($_), '$R' + [IO.Path]::GetFileName($_).Substring(2)); Original = $orig }
        }
    })

    # Prefetch entries for the game's .exe files (names come from the game folder, if it still exists)
    $generic = @('unitycrashhandler64.exe', 'unitycrashhandler32.exe', 'crashreportclient.exe', 'ue4prereqsetup_x64.exe', 'ueprereqsetup_x64.exe', 'vc_redist.x64.exe', 'vc_redist.x86.exe', 'dxsetup.exe')
    $exeNames = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($h in $fileHits) {
        if ($h -like '*.exe') { [void]$exeNames.Add([IO.Path]::GetFileName($h)) }
        elseif ([IO.Directory]::Exists($h)) {
            try { foreach ($f in [IO.Directory]::EnumerateFiles($h, '*.exe', [IO.SearchOption]::AllDirectories)) { [void]$exeNames.Add([IO.Path]::GetFileName($f)) } } catch {}
        }
    }
    $prefixes = @($exeNames | Where-Object { $generic -notcontains $_.ToLowerInvariant() } | ForEach-Object { $u = $_.ToUpperInvariant(); if ($u.Length -gt 29) { $u.Substring(0, 29) } else { $u } })
    $prefetchHits = @(Get-ChildItem -LiteralPath "$env:SystemRoot\Prefetch" -Filter '*.pf' -Force -ErrorAction SilentlyContinue | Where-Object {
        $n = $_.Name; ($n -notmatch $pattern) -and @($prefixes | Where-Object { $n.StartsWith("$_-", [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
    } | ForEach-Object { $_.FullName })

    # ---- System objects ---------------------------------------------------------
    Write-Host 'Checking services, scheduled tasks, firewall and Defender...'
    $services = @(Get-CimInstance Win32_Service -ErrorAction SilentlyContinue | Where-Object { "$($_.Name) $($_.DisplayName) $($_.PathName)" -match $pattern })
    $tasks = @(Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object {
        "$($_.TaskName) $(@($_.Actions | ForEach-Object { "$($_.Execute) $($_.Arguments)" }) -join ' ')" -match $pattern })
    $fw = @{}
    Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match $pattern } | ForEach-Object { $fw[$_.Name] = $_ }
    Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue | Where-Object { $_.Program -match $pattern } |
        Get-NetFirewallRule -ErrorAction SilentlyContinue | ForEach-Object { $fw[$_.Name] = $_ }
    $rules = @($fw.Values)
    $mp = Get-MpPreference -ErrorAction SilentlyContinue
    $exclusions = @(@($mp.ExclusionPath) + @($mp.ExclusionProcess) | Where-Object { $_ -and $_ -match $pattern })

    # ---- Registry scan ---------------------------------------------------------
    $regKeys = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $regVals = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($root in @('HKLM\SOFTWARE', 'HKLM\SYSTEM\CurrentControlSet', 'HKU')) {
        foreach ($term in $regTerms) {
            Write-Host "Scanning registry $root for '$term'..."
            $key = $null
            foreach ($line in @(& reg.exe query $root /s /f $term 2>$null)) {
                if ($line -match '^HKEY_') {
                    $key = $line.TrimEnd()
                    $leaf = ($key -split '\\')[-1]
                    if ($leaf -match $pattern -or ($key -match '\\UserAssist\\' -and $leaf -match $rotPattern)) { [void]$regKeys.Add($key) }
                    continue
                }
                if (-not $key -or $line -notmatch '^ {4}(.+?) {4}(REG_[A-Z_]+)(?: {4}(.*))?$') { continue }
                $name = $Matches[1]; $data = $Matches[3]
                if ($name -eq 'PendingFileRenameOperations' -or $key -match '\\FirewallPolicy\\FirewallRules$') { continue }   # never touch pending OS renames; firewall handled above
                $isUA = $key -match '\\UserAssist\\'
                if ("$name $data" -match $pattern -or ($isUA -and $name -match $rotPattern)) {
                    if ($name -eq '(Default)') { $name = '' }
                    $id = "$key|$name"
                    if (-not $regVals.ContainsKey($id)) {
                        $shown = if ($isUA) { ConvertTo-Rot13 $name } elseif ($name -eq '') { '(Default)' } else { $name }
                        $regVals[$id] = [pscustomobject]@{ Key = $key; Name = $name; Label = "$key -> $shown" }
                    }
                }
            }
        }
    }
    $topKeys = New-Object System.Collections.Generic.List[string]
    foreach ($k in @($regKeys | Sort-Object Length)) {
        if (-not @($topKeys | Where-Object { $k.StartsWith("$_\", [StringComparison]::OrdinalIgnoreCase) }).Count) { $topKeys.Add($k) }
    }
    $values = @($regVals.Values | Where-Object {
        $v = $_; -not @($topKeys | Where-Object { $v.Key -eq $_ -or $v.Key.StartsWith("$_\", [StringComparison]::OrdinalIgnoreCase) }).Count })

    # ---- Review & delete --------------------------------------------------------
    Write-Host ''
    Write-Host 'Scan complete. Matches are candidates: skip anything that is not the game.' -ForegroundColor Cyan
    Write-Host "Unreadable folders skipped: $unreadable"

    Invoke-Review 'Services' $services { param($s) "$($s.Name) - $($s.DisplayName)" } {
        param($s) Stop-Service -Name $s.Name -Force -ErrorAction SilentlyContinue
        & sc.exe delete $s.Name | Out-Null
        if ($LASTEXITCODE -eq 0) { $script:removed++ } else { $script:failed++; Write-Warning "    Failed: service $($s.Name)" } }
    Invoke-Review 'Scheduled tasks' $tasks { param($t) "$($t.TaskPath)$($t.TaskName)" } {
        param($t) try { Unregister-ScheduledTask -TaskName $t.TaskName -TaskPath $t.TaskPath -Confirm:$false -ErrorAction Stop; $script:removed++ } catch { $script:failed++; Write-Warning "    Failed: $($_.Exception.Message)" } }
    Invoke-Review 'Firewall rules' $rules { param($r) "$($r.DisplayName) [$($r.Name)]" } {
        param($r) try { Remove-NetFirewallRule -Name $r.Name -ErrorAction Stop; $script:removed++ } catch { $script:failed++; Write-Warning "    Failed: $($_.Exception.Message)" } }
    Invoke-Review 'Defender exclusions' $exclusions { param($x) $x } {
        param($x) Remove-MpPreference -ExclusionPath $x -ErrorAction SilentlyContinue; Remove-MpPreference -ExclusionProcess $x -ErrorAction SilentlyContinue; $script:removed++ }
    Invoke-Review 'Files and folders' @($fileHits | Sort-Object) { param($p) if ([IO.Directory]::Exists($p)) { "$p  [folder + contents]" } else { $p } } { param($p) Remove-Tree $p }
    Invoke-Review 'Recycle Bin items' $binHits { param($b) "Recycle Bin: $($b.Original)" } { param($b) Remove-Tree $b.R; Remove-Tree $b.I }
    Invoke-Review 'Shortcuts pointing to the game' $lnkHits { param($p) $p } { param($p) Remove-Tree $p }
    Invoke-Review 'Jump lists mentioning the game' $jumpHits { param($p) $p } { param($p) Remove-Tree $p } 'Each file is one app''s whole recent-items list (e.g. Steam or Explorer). Windows rebuilds it.'
    Invoke-Review 'Prefetch entries for game .exe names' $prefetchHits { param($p) $p } { param($p) Remove-Tree $p } 'Matched by .exe name only. Skip generic names you also use elsewhere.'
    Invoke-Review 'Registry keys' $topKeys { param($k) $k } { param($k) Remove-RegKey $k }
    Invoke-Review 'Registry values' $values { param($v) $v.Label } { param($v) Remove-RegValue $v }

    # ---- Optional deep clean ---------------------------------------------------
    Write-Host ''
    Write-Host '=== Optional deep clean ===' -ForegroundColor Cyan

    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (-not $steam) { $steam = (Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath }
    if ($steam) {
        $steam = $steam -replace '/', '\'
        $caches = @("$steam\appcache", "$steam\logs", "$steam\depotcache", "$env:LOCALAPPDATA\Steam\htmlcache") | Where-Object { Test-Path -LiteralPath $_ }
        if ($caches -and (Read-Host "Clear Steam caches/logs ($($caches -join ', '))? Steam rebuilds them; affects all games' cache only. Type YES") -eq 'YES') {
            foreach ($c in $caches) { Get-ChildItem -LiteralPath $c -Force -ErrorAction SilentlyContinue | ForEach-Object { Remove-Tree $_.FullName } }
        }
    }

    if ((Read-Host 'Clear Windows thumbnail and icon caches (may hold game screenshots/icons; Explorer restarts)? Type YES') -eq 'YES') {
        Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep 2
        Get-ChildItem -LiteralPath "$env:LOCALAPPDATA\Microsoft\Windows\Explorer" -Force -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -like 'thumbcache_*.db' -or $_.Name -like 'iconcache_*.db' } | ForEach-Object { Remove-Tree $_.FullName }
        Start-Process explorer.exe
    }

    $shadows = @(Get-CimInstance Win32_ShadowCopy -ErrorAction SilentlyContinue)
    if ($shadows.Count -gt 0) {
        Write-Host "$($shadows.Count) System Restore point(s)/shadow copies exist and may contain old copies of game files." -ForegroundColor Yellow
        if ((Read-Host 'Delete ALL restore points? You lose the ability to roll Windows back. Type DELETE-RESTORE-POINTS') -ceq 'DELETE-RESTORE-POINTS') {
            & vssadmin.exe delete shadows /all /quiet | Out-Null
            if ($LASTEXITCODE -eq 0) { $script:removed++ } else { $script:failed++; Write-Warning '    vssadmin failed' }
        }
    }

    if ((Read-Host 'Wipe free space on all drives so deleted files cannot be recovered? Takes HOURS. Best after a reboot. Type YES') -eq 'YES') {
        foreach ($d in $drives) { Write-Host "Wiping free space on $d ..."; & cipher.exe "/w:$d" }
    }
}
finally {
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    foreach ($m in $loadedHives) { & reg.exe unload $m 2>$null | Out-Null }
}

# ---- Summary --------------------------------------------------------------------
Write-Host ''
Write-Host '=== Done ===' -ForegroundColor Cyan
Write-Host "Removed: $script:removed   Deletes on reboot: $script:onReboot   Failed: $script:failed"
Write-Host 'Next: restart Windows, then run this again. A clean PC shows no candidates.'
Write-Host ''
Write-Host 'Not removable from this PC:' -ForegroundColor Yellow
Write-Host ' - Steam account record (license, playtime, cloud saves): Steam Support > the game > "I want to permanently remove this game from my account".'
Write-Host ' - Windows event logs, Search index, browser history, backups/OneDrive copies.'
Finish ''
