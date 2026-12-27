#Requires -Version 5.1
<#
  ROB RUN Cleaner  -  removes local traces of ROB RUN (Steam app 4262460, Playtest 4917110, developer Kefir).
  Windows 10/11, Windows PowerShell 5.1+.

  RUN (Admin PowerShell):
    powershell -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\Desktop\GameCleanup.ps1"

  FLOW:  remember the game's .exe names and folder -> uninstall in Steam -> read-only scan -> safety backup
         -> review each list (sure matches first, doubtful ones separately) -> optional deep clean
         -> delete the backup -> verify scan.
  UNDO:  files, registry, Steam settings and scheduled tasks can be put back until you delete the backup. Run this again and type UNDO.
  SAFETY:
    - Nothing is deleted until you answer ALL or PICK for that list. Each item shows why it matched.
    - Never follows junctions/symlinks (removes the link only). Never deletes drive roots, Windows,
      Program Files, ProgramData or user-profile root folders, or this script itself.
    - Entries of other programs that only mention the game are left alone.
    - Shared things (Easy Anti-Cheat, caches, logs, restore points, event logs) are separate opt-in steps.
    - Locked files are deleted at the next restart.
#>
& {
$ErrorActionPreference = 'Continue'

# ============================== SETTINGS ======================================
$AppIds     = @('4262460', '4917110')   # ROB RUN, ROB RUN Playtest
$DevFolder  = 'Kefir'                    # AppData\LocalLow\Kefir\ROB RUN, HKCU\Software\Kefir\ROB RUN
$ExtraNames = @()                        # optional extra literal names to match
# ==============================================================================

$IsWin = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
$OIC   = [StringComparison]::OrdinalIgnoreCase
$Stats = @{ Removed = 0; OnReboot = 0; Failed = 0; Skipped = 0 }
$Cfg   = @{
    InstallDirs = @()        # full game folders, remembered before uninstalling
    InstallRx   = $null      # regex for those folders
    Exes        = @()        # .exe names from the game folder, remembered before uninstalling
    BackupBase  = $null      # overrides '<drive>\GameCleanupBackup' (tests)
    BackupId    = $null      # set = backup on; name of this run's backup folder
    BackupN     = 0
    Pending     = New-Object System.Collections.Generic.List[string]   # locked, could not be moved to the backup
}

function ConvertTo-Rot13([string]$s) {
    -join ($s.ToCharArray() | ForEach-Object {
        $c = [int]$_
        if ($c -ge 65 -and $c -le 90) { [char](65 + ($c - 65 + 13) % 26) }
        elseif ($c -ge 97 -and $c -le 122) { [char](97 + ($c - 97 + 13) % 26) }
        else { $_ }
    })
}

$extra      = @($ExtraNames | Where-Object { $_ })
$idAlt      = (@($AppIds | ForEach-Object { [regex]::Escape($_) }) -join '|')
$Pattern    = '(?i)(?:(?<![a-z])|(?<=kefir)|(?<=steam))rob[ ._-]*run|(?<!\d)(?:' + $idAlt + ')(?!\d)' + (-join @($extra | ForEach-Object { '|' + [regex]::Escape($_) }))
$RotPattern = '(?i)ebo[ ._-]*eha' + (-join @($extra | ForEach-Object { '|' + [regex]::Escape((ConvertTo-Rot13 $_)) }))   # UserAssist is ROT13
$TextExt    = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
foreach ($x in '.log', '.txt', '.json', '.ini', '.cfg', '.xml', '.csv', '.yaml', '.yml') { [void]$TextExt.Add($x) }

$NoTextRx = '(?i)[\\/](node_modules|User Data|Firefox[\\/]Profiles|WinSxS)([\\/]|$)'   # browser profiles / dev caches: huge, never game logs

$SelfPaths = @($PSCommandPath)
try { $SelfPaths += [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName } catch {}
if ($env:RRC_LAUNCHER) { $SelfPaths += $env:RRC_LAUNCHER }   # GameCleanup.exe that launched this script
$SelfPaths = @($SelfPaths | Where-Object { $_ })

$Protected = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
foreach ($p in @($env:SystemDrive, $env:SystemRoot, "$env:SystemRoot\System32", $env:ProgramFiles, ${env:ProgramFiles(x86)},
                 $env:ProgramData, $env:USERPROFILE, $env:PUBLIC, $env:APPDATA, $env:LOCALAPPDATA, $env:TEMP, $env:WINDIR)) {
    if ($p) { [void]$Protected.Add($p.TrimEnd('\', '/')) }
}
if ($env:USERPROFILE) {
    $up = $env:USERPROFILE
    foreach ($p in @((Split-Path $up), "$up\AppData", "$up\AppData\LocalLow", "$up\Desktop", "$up\Documents", "$up\Downloads",
                     "$up\Pictures", "$up\Videos", "$up\Music", "$up\Saved Games")) { [void]$Protected.Add($p) }
}

if ($IsWin -and -not ('RobRunCleaner.Native' -as [type])) {
    Add-Type -Namespace RobRunCleaner -Name Native -MemberDefinition '[DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool MoveFileEx(string lpExistingFileName, string lpNewFileName, int dwFlags);
[DllImport("srclient.dll")] public static extern int SRRemoveRestorePoint(int dwRPNum);'
}

if ($IsWin -and -not ('RobRunCleaner.RegSearch' -as [type])) {
    # One pass over a registry tree with several threads. reg.exe needs a full pass per search word (minutes each).
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
namespace RobRunCleaner {
    public sealed class RegHit { public string Key; public string Name; public string Data; }   // Name == null: the key itself matched
    public static class RegSearch {
        public static int Unreadable;
        const int Split = 3;                                          // levels handed out to threads
        public static List<RegHit> Find(RegistryHive hive, string sub, string pattern, string rotPattern) {
            Unreadable = 0;
            Regex rx = new Regex(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);
            Regex rot = new Regex(rotPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);
            List<RegHit> hits = new List<RegHit>();
            string prefix = hive == RegistryHive.Users ? "HKEY_USERS" : "HKEY_LOCAL_MACHINE";
            using (RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64)) {
                if (sub.Length == 0) Walk(root, prefix, 0, rx, rot, hits, hive == RegistryHive.Users);
                else using (RegistryKey k = root.OpenSubKey(sub)) if (k != null) Walk(k, prefix + "\\" + sub, 0, rx, rot, hits, false);
            }
            return hits;
        }
        static void Add(List<RegHit> hits, string key, string name, string data) {
            lock (hits) hits.Add(new RegHit { Key = key, Name = name, Data = data });
        }
        static void Walk(RegistryKey key, string path, int depth, Regex rx, Regex rot, List<RegHit> hits, bool users) {
            bool ua = path.IndexOf("\\UserAssist\\", StringComparison.OrdinalIgnoreCase) >= 0;
            string[] names, subs;
            try { names = key.GetValueNames(); subs = key.GetSubKeyNames(); } catch { Interlocked.Increment(ref Unreadable); return; }
            foreach (string n in names) {
                string data = "";
                try {
                    object v = key.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    string[] many = v as string[];
                    data = many != null ? string.Join("\n", many) : (v as string ?? "");
                } catch { }
                if (rx.IsMatch(n) || (data.Length > 0 && rx.IsMatch(data)) || (ua && rot.IsMatch(n))) Add(hits, path, n, data);
            }
            Action<string> one = delegate(string s) {
                string full = path + "\\" + s;
                if (rx.IsMatch(s) || (ua && rot.IsMatch(s))) { Add(hits, full, null, null); return; }      // the whole key matched: no need to look inside
                // HKU\<user>\Software\Classes is a link to HKU\<user>_Classes, which is searched anyway
                if (users && depth == 2 && s.Equals("Classes", StringComparison.OrdinalIgnoreCase) && path.EndsWith("\\Software", StringComparison.OrdinalIgnoreCase)) {
                    string user = path.Substring(11, path.Length - 20);
                    using (RegistryKey twin = Registry.Users.OpenSubKey(user + "_Classes")) if (twin != null) return;
                }
                try { using (RegistryKey c = key.OpenSubKey(s)) if (c != null) Walk(c, full, depth + 1, rx, rot, hits, users); }
                catch { Interlocked.Increment(ref Unreadable); }
            };
            if (depth < Split) Parallel.ForEach(subs, one); else foreach (string s in subs) one(s);
        }
    }
}
'@
}

# ============================== WHY DID IT MATCH? =============================
$NameRx  = 'rob[ ._-]*run'
$SureRx  = @(
    @{ Why = "ROB RUN's Steam ID"; Rx = "(?i)(?:steam app |steam://[a-z]+/|appmanifest_|appworkshop_|usergamestats_\d+_)(?:$idAlt)(?!\d)" }
    @{ Why = "ROB RUN's Steam ID, in a Steam folder"; Rx = "(?i)[\\/](?:steamapps|userdata|appcache|valve[\\/]steam)[\\/](?:[^\r\n]*[\\/])?(?:$idAlt)(?!\d)" }
    @{ Why = "the game's program file"; Rx = "(?i)(?<![a-z0-9])$NameRx(?:-win64-shipping)?(?:\.exe|_data|_rasapi32|_rasmancs|_be\.exe)(?![a-z])" }
    @{ Why = "folder or key with exactly the game's name"; Rx = "(?i)[\\/]$NameRx(?: playtest| demo)?(?=[\\/`"]|\s*$)" }
    @{ Why = "shortcut with the game's name"; Rx = "(?i)[\\/]$NameRx(?: playtest| demo)?\.(?:url|lnk)\s*$" }
)
$OwnFilesRx = '(?i)[\\/]Users[\\/][^\\/]+[\\/](?:OneDrive[^\\/]*[\\/])?(?:Videos|Pictures|Music|Downloads|Desktop)[\\/]'

function Get-MatchReason([string]$Text, [switch]$Content) {
    # Sure = clearly the game's. Check = a person should look first.
    if (-not $Content -and $Text -match $OwnFilesRx -and $Text -notmatch '(?i)\.(?:url|lnk)\s*$') { return [pscustomobject]@{ Sure = $false; Why = 'in a personal folder - could be your own recording or download' } }
    if ($Cfg.InstallRx -and $Text -match $Cfg.InstallRx) { return [pscustomobject]@{ Sure = $true; Why = "the game's install folder" } }
    foreach ($q in $SureRx) { if ($Text -match $q.Rx) { return [pscustomobject]@{ Sure = $true; Why = $q.Why } } }
    if ($Text -match "(?i)$NameRx") { return [pscustomobject]@{ Sure = $false; Why = 'mentions the name, but may belong to something else' } }
    [pscustomobject]@{ Sure = $false; Why = 'contains the ID number only - could be a coincidence' }
}

# ============================== REMEMBER THE GAME =============================
$GenericExe = @('unitycrashhandler64.exe', 'unitycrashhandler32.exe', 'crashreportclient.exe', 'vc_redist.x64.exe', 'vc_redist.x86.exe',
                'dxsetup.exe', 'easyanticheat_eos_setup.exe', 'easyanticheat_setup.exe', 'unins000.exe', 'uninstall.exe', 'setup.exe', 'launcher.exe')
$EacLauncher = 'start_protected_game.exe'                                     # used by ROB RUN and every other Easy Anti-Cheat game

function Get-GameFingerprint([string[]]$Libraries) {
    # Reads Steam's own records: which folder is ROB RUN's, and which .exe files are in it.
    $dirs = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $exes = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($l in $Libraries) {
        $apps = [IO.Path]::Combine($l, 'steamapps'); $common = [IO.Path]::Combine($apps, 'common')
        if (-not [IO.Directory]::Exists($apps)) { continue }
        $mine = @(); $others = @()
        foreach ($f in [IO.Directory]::GetFiles($apps, 'appmanifest_*.acf')) {
            $m = $null; try { $m = [regex]::Match([IO.File]::ReadAllText($f), '(?i)"installdir"\s+"([^"\\/:*?<>|]+)"') } catch {}
            if (-not $m -or -not $m.Success) { continue }
            $n = $m.Groups[1].Value.Trim()
            if (-not $n -or $n -match '^\.+$') { continue }
            if ([IO.Path]::GetFileName($f) -match "^appmanifest_(?:$idAlt)\.acf$") { $mine += $n } else { $others += $n }
        }
        if ([IO.Directory]::Exists($common)) { foreach ($d in [IO.Directory]::GetDirectories($common)) { $n = [IO.Path]::GetFileName($d); if ($n -match "(?i)^$NameRx(?: playtest| demo)?$") { $mine += $n } } }
        foreach ($n in $mine) { if ($others -notcontains $n) { [void]$dirs.Add([IO.Path]::Combine($common, $n)) } }   # a folder shared with another game is never taken
    }
    foreach ($d in $dirs) {
        if (-not [IO.Directory]::Exists($d)) { continue }
        try { foreach ($f in [IO.Directory]::EnumerateFiles($d, '*.exe', [IO.SearchOption]::AllDirectories)) {
            $n = [IO.Path]::GetFileName($f); if ($GenericExe -notcontains $n) { [void]$exes.Add($n) } } } catch {}
    }
    @{ Dirs = @($dirs); Exes = @($exes) }
}

function Get-ExeReason([string]$Exe) {
    if ($Exe -match "(?i)$NameRx") { return [pscustomobject]@{ Sure = $true; Why = "the game's program file" } }
    if ($Exe -eq $EacLauncher) { return [pscustomobject]@{ Sure = $false; Why = 'Easy Anti-Cheat launcher - every game that uses it shares this entry' } }
    [pscustomobject]@{ Sure = $false; Why = "same file name as the game's $Exe - another program could use that name too" }
}

function Select-ExeEntries([string[]]$Names, [string[]]$Exes, [string]$Kind) {
    # Picks entries that Windows names after an .exe. Kind: Prefetch, Tracing, Exact, Crash.
    foreach ($n in $Names) {
        if ($n -match $Pattern) { continue }                                  # already found by name
        foreach ($x in $Exes) {
            $base = [IO.Path]::GetFileNameWithoutExtension($x)
            $hit = switch ($Kind) {
                'Prefetch' { $u = if ($x.Length -gt 29) { $x.Substring(0, 29) } else { $x }; $n.StartsWith("$u-", $OIC) }
                'Tracing'  { $n -eq "${base}_RASAPI32" -or $n -eq "${base}_RASMANCS" }
                'Exact'    { $n -eq $x }
                'Crash'    { $n.StartsWith("AppCrash_${x}_", $OIC) -or $n.StartsWith("AppHang_${x}_", $OIC) -or $n.StartsWith("$x.", $OIC) }
            }
            if ($hit) { [pscustomobject]@{ Name = $n; Reason = (Get-ExeReason $x) }; break }
        }
    }
}

# ============================== SAFETY BACKUP / UNDO ==========================
$BackupName = 'GameCleanupBackup'

function Get-BackupRoot([string]$Path) { if ($Cfg.BackupBase) { $Cfg.BackupBase } else { [IO.Path]::Combine([IO.Path]::GetPathRoot($Path), $BackupName) } }

function Protect-BackupRoot([string]$Root) {
    # Only Administrators and SYSTEM may touch the backup, so nobody can plant files for UNDO to restore.
    if (-not $IsWin) { return }
    & icacls.exe $Root /setowner '*S-1-5-32-544' 2>$null | Out-Null
    & icacls.exe $Root /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "could not lock down $Root" }
}

function Test-BackupRoot([string]$Root) {
    if (-not [IO.Directory]::Exists($Root)) { return $false }
    if ([IO.File]::GetAttributes($Root) -band [IO.FileAttributes]::ReparsePoint) { return $false }
    if (-not $IsWin) { return $true }
    $acl = Get-Acl -LiteralPath $Root
    $acl.AreAccessRulesProtected -and $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -in 'S-1-5-32-544', 'S-1-5-18'
}

function Get-RunDir([string]$Root) {
    $d = [IO.Path]::Combine($Root, $Cfg.BackupId)
    if (-not [IO.Directory]::Exists($d)) {
        if ([IO.Directory]::Exists($Root)) { if (-not (Test-BackupRoot $Root)) { throw "$Root already exists and was not made by this tool" } }
        else { [void][IO.Directory]::CreateDirectory($Root); Protect-BackupRoot $Root }
        [void][IO.Directory]::CreateDirectory($d)
    }
    $d
}

function Add-BackupRecord([string]$Dir, [hashtable]$Record) {
    [IO.File]::AppendAllText([IO.Path]::Combine($Dir, 'log.jsonl'), ((New-Object psobject -Property $Record) | ConvertTo-Json -Compress) + "`n")
}

function Get-SystemRunDir { Get-RunDir (Get-BackupRoot "$env:SystemDrive\") }

function New-BackupName([string]$Prefix) { $Cfg.BackupN++; '{0}{1:D5}' -f $Prefix, $Cfg.BackupN }

function Move-ToBackup([string]$Path) {
    # Same-drive move: instant, needs no extra space. The record is written first, so a crash cannot lose track of a file.
    $info = $null; try { $info = Get-Item -LiteralPath $Path -Force -ErrorAction Stop } catch { return }
    $isDir  = [bool]($info.Attributes -band [IO.FileAttributes]::Directory)
    $isLink = [bool]($info.Attributes -band [IO.FileAttributes]::ReparsePoint)
    $full = $info.FullName
    try { $run = Get-RunDir (Get-BackupRoot $full) } catch { $Stats.Failed++; Write-Warning "    Not deleted, no backup possible: $full - $($_.Exception.Message)"; return }
    $name = New-BackupName 'f'
    Add-BackupRecord $run @{ Type = 'file'; From = $full; Item = $name }
    try {
        $to = [IO.Path]::Combine($run, $name)
        if ($isDir) { [IO.Directory]::Move($full, $to) } else { [IO.File]::Move($full, $to) }
        $Stats.Removed++; return
    } catch {}
    if ($isDir -and -not $isLink) {                                           # something inside is in use: move what can be moved
        $kids = @(); try { $kids = @($info.GetFileSystemInfos()) } catch {}
        if ($kids.Count) {
            foreach ($c in $kids) { Move-ToBackup $c.FullName }
            try { [IO.Directory]::Delete($full, $false); return } catch {}
        }
    }
    $Cfg.Pending.Add($full); Write-Host "    In use, waiting: $full" -ForegroundColor Yellow
}

function ConvertTo-RegHex([byte[]]$Bytes) { (@($Bytes | ForEach-Object { $_.ToString('x2') }) -join ',') }

function ConvertTo-RegLine([string]$Name, [string]$Kind, $Value) {
    # One line of a .reg file. Everything is written as raw bytes, so no escaping or code-page problems.
    $u = [Text.Encoding]::Unicode
    $n = if ($Name -eq '') { '@' } else { '"' + ($Name -replace '\\', '\\' -replace '"', '\"') + '"' }
    switch ($Kind) {
        'String'       { return "$n=hex(1):" + (ConvertTo-RegHex $u.GetBytes("$Value`0")) }
        'ExpandString' { return "$n=hex(2):" + (ConvertTo-RegHex $u.GetBytes("$Value`0")) }
        'Binary'       { return "$n=hex:" + (ConvertTo-RegHex ([byte[]]$Value)) }
        'DWord'        { return "$n=dword:" + ('{0:x8}' -f [int]$Value) }
        'QWord'        { return "$n=hex(b):" + (ConvertTo-RegHex ([BitConverter]::GetBytes([long]$Value))) }
        'MultiString'  { return "$n=hex(7):" + (ConvertTo-RegHex $u.GetBytes((-join @($Value | ForEach-Object { "$_`0" })) + "`0")) }
        'None'         { return "$n=hex(0):" + (ConvertTo-RegHex ([byte[]]$Value)) }
    }
    throw "unsupported registry type $Kind"
}

function Backup-RegKey([string]$Full) {
    $run = Get-SystemRunDir; $name = (New-BackupName 'r') + '.reg'; $file = [IO.Path]::Combine($run, $name)
    & reg.exe export $Full $file /y 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0 -or -not [IO.File]::Exists($file)) { throw 'registry backup failed' }
    Add-BackupRecord $run @{ Type = 'reg'; From = $Full; Item = $name }
}

function Backup-RegValue($V, $Key) {
    $line = ConvertTo-RegLine $V.Name "$($Key.GetValueKind($V.Name))" ($Key.GetValue($V.Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames))
    $run = Get-SystemRunDir; $name = (New-BackupName 'v') + '.reg'
    [IO.File]::WriteAllText([IO.Path]::Combine($run, $name), "Windows Registry Editor Version 5.00`r`n`r`n[$($V.Key)]`r`n$line`r`n", [Text.Encoding]::Unicode)
    Add-BackupRecord $run @{ Type = 'reg'; From = "$($V.Label)"; Item = $name }
}

function Get-BackupRoots {
    if ($Cfg.BackupBase) { $c = @($Cfg.BackupBase) }
    else { $c = @(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' -ErrorAction SilentlyContinue | ForEach-Object { $_.DeviceID + '\' + $BackupName }) }
    @($c | Where-Object { Test-BackupRoot $_ })
}

function Test-ParentLink([string]$Path) {
    # True if any folder above Path is a link, so UNDO cannot be steered somewhere else.
    $d = [IO.Path]::GetDirectoryName($Path)
    while ($d) {
        try { if ([IO.File]::GetAttributes($d) -band [IO.FileAttributes]::ReparsePoint) { return $true } } catch {}
        $d = [IO.Path]::GetDirectoryName($d)
    }
    $false
}

function Restore-Item1([string]$Dir, $Rec) {
    $src = [IO.Path]::Combine($Dir, [IO.Path]::GetFileName($Rec.Item))
    $isDir = [IO.Directory]::Exists($src)
    if (-not $isDir -and -not [IO.File]::Exists($src)) { return 'gone' }      # never moved, or already restored
    switch ($Rec.Type) {
        'file' {
            if (Test-ParentLink $Rec.From) { throw 'its folder is now a link' }
            if ([IO.Directory]::Exists($Rec.From) -or [IO.File]::Exists($Rec.From)) { throw 'something new is already there' }
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Rec.From))
            if ($isDir) { [IO.Directory]::Move($src, $Rec.From) } else { [IO.File]::Move($src, $Rec.From) }
        }
        'copy' { if (Test-ParentLink $Rec.From) { throw 'its folder is now a link' }; [IO.File]::Copy($src, $Rec.From, $true); [IO.File]::Delete($src) }
        'reg'  {
            $t = [IO.File]::ReadAllText($src)
            # A user who was signed out during cleanup may be signed in now (or the other way round).
            $m = [regex]::Match($t, '(?m)^\[HKEY_USERS\\(RRC_)?([^\\\]]+)')
            if ($m.Success) {
                $old = $m.Groups[1].Value + $m.Groups[2].Value; $sid = $m.Groups[2].Value
                $new = @($sid, "RRC_$sid") | Where-Object { Test-Path -LiteralPath "Registry::HKEY_USERS\$_" } | Select-Object -First 1
                if (-not $new) { throw 'that user account is not available' }
                if ($new -ne $old) { $t = $t -replace ('(?m)^\[HKEY_USERS\\' + [regex]::Escape($old) + '(?=[\\\]])'), "[HKEY_USERS\$new"; [IO.File]::WriteAllText($src, $t, [Text.Encoding]::Unicode) }
            }
            & reg.exe import $src 2>$null | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'registry import failed' }
            [IO.File]::Delete($src)
        }
        'task' {
            $path = $Rec.From.Substring(0, $Rec.From.LastIndexOf('\') + 1); $leaf = $Rec.From.Substring($path.Length)
            Register-ScheduledTask -TaskName $leaf -TaskPath $path -Xml ([IO.File]::ReadAllText($src)) -ErrorAction Stop | Out-Null
            [IO.File]::Delete($src)
        }
    }
    'ok'
}

function Restore-Backup([string[]]$Roots) {
    $ok = 0; $bad = 0
    foreach ($root in $Roots) {
        foreach ($run in @([IO.Directory]::GetDirectories($root) | Sort-Object -Descending)) {
            $log = [IO.Path]::Combine($run, 'log.jsonl')
            if (-not [IO.File]::Exists($log)) { continue }
            $recs = @([IO.File]::ReadAllLines($log) | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json }); [Array]::Reverse($recs)
            $left = 0
            foreach ($rec in $recs) {
                if ($rec.Type -eq 'point') { continue }
                try { if ((Restore-Item1 $run $rec) -eq 'ok') { $ok++ } } catch { $bad++; $left++; Write-Warning "    Not restored: $($rec.From) - $($_.Exception.Message)" }
            }
            if ($left -eq 0) { Remove-TreeCore $run }
        }
        if ([IO.Directory]::GetFileSystemEntries($root).Count -eq 0) { Remove-TreeCore $root }
    }
    [pscustomobject]@{ Restored = $ok; Failed = $bad }
}

function Clear-Backup([string[]]$Roots) {
    # Deletes the backup for good, plus the restore points this tool made.
    foreach ($root in $Roots) {
        foreach ($log in [IO.Directory]::GetFiles($root, 'log.jsonl', [IO.SearchOption]::AllDirectories)) {
            foreach ($line in [IO.File]::ReadAllLines($log)) {
                $rec = $null; try { $rec = $line | ConvertFrom-Json } catch {}
                if ($IsWin -and $rec -and $rec.Type -eq 'point') { [void][RobRunCleaner.Native]::SRRemoveRestorePoint([int]$rec.Item) }
            }
        }
        Remove-TreeCore $root
    }
}

function New-RestorePoint {
    # Returns the new restore point's number, or $null. Windows normally allows one per day; that limit is lifted for this call only.
    $k = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'; $n = 'SystemRestorePointCreationFrequency'
    $old = (Get-ItemProperty -LiteralPath $k -Name $n -ErrorAction SilentlyContinue).$n
    try {
        $before = @(Get-ComputerRestorePoint -ErrorAction Stop | ForEach-Object { $_.SequenceNumber })
        New-ItemProperty -LiteralPath $k -Name $n -Value 0 -PropertyType DWord -Force -ErrorAction Stop | Out-Null
        Checkpoint-Computer -Description 'Before Game Cleanup' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop -WarningAction SilentlyContinue
        Get-ComputerRestorePoint -ErrorAction Stop | Where-Object { $before -notcontains $_.SequenceNumber } | ForEach-Object { $_.SequenceNumber } | Select-Object -Last 1
    } catch { $null }
    finally {
        if ($null -eq $old) { Remove-ItemProperty -LiteralPath $k -Name $n -ErrorAction SilentlyContinue } else { Set-ItemProperty -LiteralPath $k -Name $n -Value $old -ErrorAction SilentlyContinue }
    }
}

# ============================== SAFETY + DELETE ===============================
function Test-SafeTarget([string]$Path) {
    if (-not $Path) { return $false }
    $n = $Path.TrimEnd('\', '/')
    if ($n.Length -le 3 -or $n -match '^[A-Za-z]:$') { return $false }       # drive roots
    if ($Protected.Contains($n)) { return $false }
    foreach ($s in $SelfPaths) {                                              # this script / exe and its parent folders
        if ($s.Equals($n, $OIC) -or $s.StartsWith($n + '\', $OIC) -or $s.StartsWith($n + '/', $OIC)) { return $false }
    }
    return $true
}

function Invoke-RawDelete($Info, [bool]$IsDir, [bool]$IsLink) {
    if ($IsLink) { try { [IO.File]::Delete($Info.FullName) } catch { [IO.Directory]::Delete($Info.FullName, $false) }; return }
    if ($IsDir) { [IO.Directory]::Delete($Info.FullName, $false) } else { [IO.File]::Delete($Info.FullName) }
}

function Remove-TreeCore([string]$Path) {
    $info = $null
    try { $info = Get-Item -LiteralPath $Path -Force -ErrorAction Stop } catch {
        if ($IsWin -and $Path.Length -ge 240 -and -not $Path.StartsWith('\\?\')) { Remove-TreeCore ('\\?\' + $Path) }   # long path
        return
    }
    $isDir  = [bool]($info.Attributes -band [IO.FileAttributes]::Directory)
    $isLink = [bool]($info.Attributes -band [IO.FileAttributes]::ReparsePoint)
    if ($isDir -and -not $isLink) {                                           # re-checked at delete time: a link is never entered
        $kids = @(); try { $kids = @($info.GetFileSystemInfos()) } catch {}
        foreach ($c in $kids) { Remove-TreeCore $c.FullName }
    }
    try { Invoke-RawDelete $info $isDir $isLink; $Stats.Removed++; return } catch {}
    try {
        if ($info.Attributes -band ([IO.FileAttributes]::ReadOnly -bor [IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::System)) {
            $info.Attributes = [IO.FileAttributes]::Normal
            Invoke-RawDelete $info $isDir $isLink; $Stats.Removed++; return
        }
    } catch {}
    if ($IsWin -and [RobRunCleaner.Native]::MoveFileEx($info.FullName, $null, 4)) {
        $Stats.OnReboot++; Write-Host "    Locked - deletes at reboot: $($info.FullName)" -ForegroundColor Yellow
    } else {
        $Stats.Failed++; Write-Warning "    Could not delete: $($info.FullName)"
    }
}

function Remove-Tree([string]$Path) {
    if (-not (Test-SafeTarget $Path)) { $Stats.Skipped++; Write-Warning "    Protected, skipped: $Path"; return }
    if ($Cfg.BackupId) { Move-ToBackup $Path } else { Remove-TreeCore $Path }
}

# ============================== CONTENT HELPERS ===============================
function Get-BytesText([byte[]]$b) {
    if (-not $b -or $b.Length -lt 2) { return '' }
    $u = [Text.Encoding]::Unicode
    $u.GetString($b) + "`n" + $u.GetString($b, 1, $b.Length - 1) + "`n" + [Text.Encoding]::GetEncoding(28591).GetString($b)
}

function Get-FileMention([string]$Path, [long]$MaxBytes = 8MB, [hashtable]$Reason) {
    # Returns a short snippet around the first match, or $null.
    try {
        $fi = New-Object IO.FileInfo $Path
        if (-not $fi.Exists -or $fi.Length -eq 0 -or $fi.Length -gt $MaxBytes) { return $null }
        $t = Get-BytesText ([IO.File]::ReadAllBytes($Path))
    } catch { return $null }
    $m = [regex]::Match($t, $Pattern)
    if (-not $m.Success) { return $null }
    if ($Reason) { $Reason.Value = Get-MatchReason $t -Content }
    $s = [Math]::Max(0, $m.Index - 30)
    (($t.Substring($s, [Math]::Min(80, $t.Length - $s))) -replace '[^\x20-\x7E]', ' ' -replace '\s{2,}', ' ').Trim()
}

function Get-RecycleOriginal([string]$IPath) {
    try { $b = [IO.File]::ReadAllBytes($IPath) } catch { return $null }
    if ($b.Length -lt 28) { return $null }
    if ([BitConverter]::ToInt64($b, 0) -ge 2) {
        $n = [BitConverter]::ToInt32($b, 24)
        if ($n -le 0) { return $null }
        $s = [Text.Encoding]::Unicode.GetString($b, 28, [Math]::Min($n * 2, $b.Length - 28))
    } else {
        $s = [Text.Encoding]::Unicode.GetString($b, 24, [Math]::Min(520, $b.Length - 24))
    }
    $s.Split([char]0)[0]
}

# ============================== FILE SYSTEM SCAN ==============================
function Invoke-FileScan([string[]]$Roots, [string[]]$TextZones, [string[]]$SkipDirs, [switch]$Quiet) {
    $r = @{
        Names = New-Object System.Collections.Generic.List[string]
        Lnk   = New-Object System.Collections.Generic.List[string]
        Jump  = New-Object System.Collections.Generic.List[string]
        Bin   = New-Object System.Collections.Generic.List[string]
        Text  = New-Object System.Collections.Generic.List[string]
        Dirs  = 0; Unreadable = 0
    }
    $skip = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($s in @($SkipDirs)) { if ($s) { [void]$skip.Add($s.TrimEnd('\', '/')) } }
    $self = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($s in $SelfPaths) { [void]$self.Add($s) }
    foreach ($root in $Roots) {
        if (-not $Quiet) { Write-Host "  Scanning $root ..." }
        $stack = New-Object 'System.Collections.Generic.Stack[string]'
        $stack.Push($root)
        while ($stack.Count -gt 0) {
            $dir = $stack.Pop()
            if ($skip.Contains($dir.TrimEnd('\', '/'))) { continue }
            try { $entries = (New-Object IO.DirectoryInfo $dir).GetFileSystemInfos() } catch { $r.Unreadable++; continue }
            $r.Dirs++
            if (-not $Quiet -and $r.Dirs % 25000 -eq 0) { Write-Host "    $($r.Dirs) folders..." }
            $inText = $false
            foreach ($z in @($TextZones)) { if ($z -and $dir.StartsWith($z, $OIC)) { $inText = $true; break } }
            if ($inText -and $dir -match $NoTextRx) { $inText = $false }
            $inBin = $dir -match '[\\/]\$Recycle\.Bin([\\/]|$)'
            foreach ($e in $entries) {
                $full = $e.FullName
                if ($self.Contains($full)) { continue }
                $isDir  = [bool]($e.Attributes -band [IO.FileAttributes]::Directory)
                $isLink = [bool]($e.Attributes -band [IO.FileAttributes]::ReparsePoint)
                if ($e.Name -match $Pattern) { if (Test-SafeTarget $full) { $r.Names.Add($full) }; continue }
                if ($isDir) { if (-not $isLink) { $stack.Push($full) }; continue }
                $ext = $e.Extension
                if ($ext -eq '.lnk' -or $ext -eq '.url') { $r.Lnk.Add($full) }
                elseif ($ext -eq '.automaticDestinations-ms' -or $ext -eq '.customDestinations-ms') { $r.Jump.Add($full) }
                elseif ($inBin -and $e.Name.StartsWith('$I')) { $r.Bin.Add($full) }
                elseif ($inText -and $TextExt.Contains($ext)) { $r.Text.Add($full) }
            }
        }
    }
    $r
}

function Get-ContentHits($List, [long]$Max = 8MB) {
    foreach ($p in $List) {
        $why = @{}
        $snip = Get-FileMention $p $Max $why
        if ($snip) { [pscustomobject]@{ Path = $p; Snippet = $snip; Reason = $why.Value } }
    }
}

function Get-BinHits($List) {
    foreach ($i in $List) {
        $orig = Get-RecycleOriginal $i
        if ($orig -and $orig -match $Pattern) {
            $dir = [IO.Path]::GetDirectoryName($i)
            [pscustomobject]@{ I = $i; R = [IO.Path]::Combine($dir, '$R' + [IO.Path]::GetFileName($i).Substring(2)); Original = $orig }
        }
    }
}

function Get-ExeFileHits([string]$WinDir, $Profiles, [string]$ProgData) {
    # Prefetch files and crash reports that Windows names after the game's .exe.
    $exes = @(@($Cfg.Exes) + $EacLauncher | Select-Object -Unique)
    $spots = @(@{ Dir = [IO.Path]::Combine($WinDir, 'Prefetch'); Kind = 'Prefetch' })
    foreach ($b in @($ProgData) + @($Profiles | ForEach-Object { [IO.Path]::Combine($_.Path, 'AppData', 'Local') })) {
        if (-not $b) { continue }
        foreach ($q in 'ReportArchive', 'ReportQueue') { $spots += @{ Dir = [IO.Path]::Combine($b, 'Microsoft', 'Windows', 'WER', $q); Kind = 'Crash' } }
        $spots += @{ Dir = [IO.Path]::Combine($b, 'CrashDumps'); Kind = 'Crash' }
    }
    foreach ($spot in $spots) {
        if (-not [IO.Directory]::Exists($spot.Dir)) { continue }
        $names = @(); try { $names = @([IO.Directory]::GetFileSystemEntries($spot.Dir) | ForEach-Object { [IO.Path]::GetFileName($_) }) } catch {}
        foreach ($h in @(Select-ExeEntries $names $exes $spot.Kind)) { [pscustomobject]@{ Path = [IO.Path]::Combine($spot.Dir, $h.Name); Reason = $h.Reason } }
    }
}

# ============================== STEAM =========================================
function Get-SteamRoots {
    $roots = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($k in @('HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam')) {
        $p = Get-ItemProperty -LiteralPath $k -ErrorAction SilentlyContinue
        foreach ($v in @($p.SteamPath, $p.InstallPath)) { if ($v -and (Test-Path -LiteralPath $v)) { [void]$roots.Add(($v -replace '/', '\').TrimEnd('\')) } }
    }
    foreach ($d in @("${env:ProgramFiles(x86)}\Steam", "$env:ProgramFiles\Steam")) { if ($d -and (Test-Path -LiteralPath $d)) { [void]$roots.Add($d) } }
    @($roots)
}

function Get-SteamLibraries([string[]]$SteamRoots) {
    $libs = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($s in $SteamRoots) {
        [void]$libs.Add($s)
        $vdf = [IO.Path]::Combine($s, 'steamapps', 'libraryfolders.vdf')
        if (Test-Path -LiteralPath $vdf) {
            foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf), '"path"\s+"((?:[^"\\]|\\.)*)"')) {
                $p = $m.Groups[1].Value -replace '\\\\', '\'
                if (Test-Path -LiteralPath $p) { [void]$libs.Add($p.TrimEnd('\')) }
            }
        }
    }
    @($libs)
}

function Get-VdfBalance([string[]]$Lines) {
    $b = 0
    foreach ($l in $Lines) { $t = $l.Trim(); if ($t -eq '{' -or $t -match '^"[^"]*"\s*\{$') { $b++ } elseif ($t -eq '}') { $b-- } }
    $b
}

function Remove-VdfKeys([string]$Text, [string[]]$Keys) {
    # Removes  "id" { ... }  blocks and  "id" "value"  lines. Returns new text, or $null if unchanged/unsafe.
    $nl = if ($Text.Contains("`r`n")) { "`r`n" } else { "`n" }
    $lines = $Text -split '\r?\n'
    $alt = (@($Keys | ForEach-Object { [regex]::Escape($_) }) -join '|')
    $reKey      = '^\s*"(?:' + $alt + ')"\s*$'
    $reKeyBrace = '^\s*"(?:' + $alt + ')"\s*\{\s*$'
    $reKv       = '^\s*"(?:' + $alt + ')"\s+"(?:[^"\\]|\\.)*"\s*$'
    $out = New-Object System.Collections.Generic.List[string]
    $changed = $false; $i = 0
    while ($i -lt $lines.Count) {
        $l = $lines[$i]
        if ($l -match $reKv) { $changed = $true; $i++; continue }
        $start = -1
        if ($l -match $reKeyBrace) { $start = $i }
        elseif ($l -match $reKey) {
            $j = $i + 1
            while ($j -lt $lines.Count -and $lines[$j].Trim() -eq '') { $j++ }
            if ($j -lt $lines.Count -and $lines[$j].Trim() -eq '{') { $start = $j }
        }
        if ($start -ge 0) {
            $depth = 0; $k = $start; $closed = $false
            while ($k -lt $lines.Count) {
                $t = $lines[$k].Trim()
                if ($t -eq '{' -or ($k -eq $start -and $t -match '\{$') -or ($k -ne $start -and $t -match '^"[^"]*"\s*\{$')) { $depth++ }
                elseif ($t -eq '}') { $depth--; if ($depth -eq 0) { $closed = $true; break } }
                $k++
            }
            if (-not $closed) { return $null }
            $changed = $true; $i = $k + 1; continue
        }
        $out.Add($l); $i++
    }
    if (-not $changed) { return $null }
    if ((Get-VdfBalance $out) -ne (Get-VdfBalance $lines)) { return $null }
    $out -join $nl
}

function Get-VdfCandidates([string[]]$SteamRoots, [string[]]$Libraries) {
    $files = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($s in $SteamRoots) {
        foreach ($sub in 'config', 'userdata') {
            $d = [IO.Path]::Combine($s, $sub)
            if (-not [IO.Directory]::Exists($d)) { continue }
            $opt = if ($sub -eq 'userdata') { [IO.SearchOption]::AllDirectories } else { [IO.SearchOption]::TopDirectoryOnly }
            try { foreach ($f in [IO.Directory]::EnumerateFiles($d, '*.vdf', $opt)) { [void]$files.Add($f) } } catch {}
        }
    }
    foreach ($l in $Libraries) { $f = [IO.Path]::Combine($l, 'steamapps', 'libraryfolders.vdf'); if ([IO.File]::Exists($f)) { [void]$files.Add($f) } }
    foreach ($f in $files) {
        try { $b = [IO.File]::ReadAllBytes($f) } catch { continue }
        if ([Array]::IndexOf($b, [byte]0) -ge 0) { continue }                 # binary VDF (appinfo, shortcuts) - skip
        $bom = $b.Length -ge 3 -and $b[0] -eq 0xEF -and $b[1] -eq 0xBB -and $b[2] -eq 0xBF
        $text = [Text.Encoding]::UTF8.GetString($b, $(if ($bom) { 3 } else { 0 }), $b.Length - $(if ($bom) { 3 } else { 0 }))
        $new = Remove-VdfKeys $text $AppIds
        if ($null -ne $new) { [pscustomobject]@{ Path = $f; NewText = $new; Bom = $bom } }
    }
}

function Write-VdfCandidate($c) {
    try {
        if ($Cfg.BackupId) {
            $run = Get-RunDir (Get-BackupRoot $c.Path); $name = New-BackupName 'c'
            [IO.File]::Copy($c.Path, [IO.Path]::Combine($run, $name)); Add-BackupRecord $run @{ Type = 'copy'; From = $c.Path; Item = $name }
        }
        [IO.File]::WriteAllText($c.Path, $c.NewText, (New-Object Text.UTF8Encoding($c.Bom)))
        $Stats.Removed++; Write-Host "    Cleaned: $($c.Path)" -ForegroundColor Green
    } catch { $Stats.Failed++; Write-Warning "    Could not write: $($c.Path) - $($_.Exception.Message)" }
}

# ============================== REGISTRY ======================================
$SkipKeyRx  = '(?i)\\Schedule\\TaskCache\\|\\Windows Defender\\|\\FirewallPolicy\\FirewallRules$|\\Control\\Session Manager$'
$PromoteRx  = '(?i)\\GameConfigStore\\Children\\[^\\]+$|\\Audio\\PolicyConfig\\PropertyStore\\[^\\]+$'   # one key per program, holding its path: take the whole key
$OtherAppRx = '(?i)\\CurrentVersion\\Uninstall\\[^\\]+$|\\Valve\\Steam\\Apps\\[^\\]+$'                     # one key per program: take it only if the program IS the game

function Test-OwnEntry([string]$Name, [string]$Data) {
    # Does this value prove that an uninstall / Steam entry is the game's own (not just a mention)?
    if ($Name -in 'DisplayName', 'Name') { return $Data -match "(?i)^\s*$NameRx(?:\s+(?:playtest|demo|beta))?\s*$" }
    if ($Name -in 'UninstallString', 'QuietUninstallString') { return $Data -match "(?i)steam://uninstall/(?:$idAlt)(?!\d)" }
    if ($Name -eq 'InstallLocation') { return $Data -match "(?i)[\\/]$NameRx[\\/`"\s]*$" -or ($Cfg.InstallRx -and $Data -match $Cfg.InstallRx) }
    $false
}

function Add-RegHit([string]$Key, $Name, [string]$Data, $Keys, $Values, $Kept) {
    # Sorts one search hit. $Name = $null: the key itself matched.
    # Keys: path -> reason (whole key goes).  Values: id -> single value.  Kept: other programs' entries, left alone.
    if ($Key -match $SkipKeyRx) { return }
    $isUA = $Key -match '\\UserAssist\\'
    if ($null -eq $Name) {
        if (-not $Keys.ContainsKey($Key)) { $Keys[$Key] = Get-MatchReason $(if ($isUA) { ConvertTo-Rot13 $Key } else { $Key }) }
        return
    }
    if ($Key -match $OtherAppRx) {
        if (Test-OwnEntry $Name $Data) { $Keys[$Key] = [pscustomobject]@{ Sure = $true; Why = "the game's own entry" } } else { $Kept[$Key] = "$Name = $Data" }
        return
    }
    $clear = if ($isUA) { ConvertTo-Rot13 $Name } else { "$Name" }
    $why = Get-MatchReason $clear
    if (-not $why.Sure -and $Data) { $d = Get-MatchReason $Data; if ($d.Sure -or $clear -notmatch $Pattern) { $why = $d } }
    if ($Key -match $PromoteRx) { if (-not $Keys.ContainsKey($Key) -or $why.Sure) { $Keys[$Key] = $why }; return }
    $id = "$Key|$Name"
    if (-not $Values.ContainsKey($id)) {
        $shown = if ($Name -eq '') { '(Default)' } else { $clear }
        $Values[$id] = [pscustomobject]@{ Key = $Key; Name = "$Name"; Label = "$Key -> $shown"; Reason = $why }
    }
}

function Get-ExeRegKeys {
    # Windows diagnostic keys named after an .exe (network tracing, memory-leak checks).
    $exes = @(@($Cfg.Exes) + $EacLauncher | Select-Object -Unique)
    foreach ($t in @(@('SOFTWARE\Microsoft\Tracing', 'Tracing'), @('SOFTWARE\WOW6432Node\Microsoft\Tracing', 'Tracing'),
                     @('SOFTWARE\Microsoft\RADAR\HeapLeakDetection\DiagnosedApplications', 'Exact'))) {
        $k = Get-Item -LiteralPath "Registry::HKEY_LOCAL_MACHINE\$($t[0])" -ErrorAction SilentlyContinue
        if (-not $k) { continue }
        foreach ($h in @(Select-ExeEntries $k.GetSubKeyNames() $exes $t[1])) { [pscustomobject]@{ Key = "HKEY_LOCAL_MACHINE\$($t[0])\$($h.Name)"; Reason = $h.Reason } }
        $k.Close()
    }
}

function Get-TopKeys($Keys) {
    # Drops keys that sit inside another listed key.
    $top = New-Object System.Collections.Generic.List[object]
    foreach ($k in @($Keys.Keys | Sort-Object Length)) {
        $covered = $false
        foreach ($t in $top) { if ($k.StartsWith("$($t.Key)\", $OIC)) { $covered = $true; break } }
        if (-not $covered) { $top.Add([pscustomobject]@{ Key = $k; Reason = $Keys[$k] }) }
    }
    $top
}

function Get-OrphanValues($Values, $TopKeys) {
    foreach ($v in $Values) {
        $covered = $false
        foreach ($t in $TopKeys) { if ($v.Key.Equals($t.Key, $OIC) -or $v.Key.StartsWith("$($t.Key)\", $OIC)) { $covered = $true; break } }
        if (-not $covered) { $v }
    }
}

function Get-RegBase([string]$Full) {
    $hive, $sub = $Full -split '\\', 2
    $h = switch ($hive) {
        'HKEY_LOCAL_MACHINE' { [Microsoft.Win32.RegistryHive]::LocalMachine }
        'HKEY_USERS'         { [Microsoft.Win32.RegistryHive]::Users }
        'HKEY_CURRENT_USER'  { [Microsoft.Win32.RegistryHive]::CurrentUser }
        default              { $null }
    }
    if ($null -eq $h) { return $null }
    [pscustomobject]@{ Base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($h, [Microsoft.Win32.RegistryView]::Registry64); Sub = $sub }
}

function Remove-RegKey([string]$Full) {
    $r = Get-RegBase $Full
    if (-not $r) { return }
    try {
        if (-not $r.Sub -or $r.Sub.IndexOf('\') -lt 0) { return }            # never delete a hive or top-level key
        $i = $r.Sub.LastIndexOf('\')
        $k = $r.Base.OpenSubKey($r.Sub.Substring(0, $i), $true)
        if (-not $k) { return }
        $leaf = $r.Sub.Substring($i + 1)
        $c = $k.OpenSubKey($leaf)
        if ($c) { $c.Close(); if ($Cfg.BackupId) { Backup-RegKey $Full }; $k.DeleteSubKeyTree($leaf, $false); $Stats.Removed++; Write-Host "    Removed key: $Full" -ForegroundColor Green }
        $k.Close()
    } catch { $Stats.Failed++; Write-Warning "    Could not delete key: $Full - $($_.Exception.Message)" }
    finally { $r.Base.Close() }
}

function Remove-RegValue($V) {
    $r = Get-RegBase $V.Key
    if (-not $r) { return }
    try {
        $k = $r.Base.OpenSubKey($r.Sub, $true)
        if ($k) {
            if ($k.GetValueNames() -contains $V.Name) { if ($Cfg.BackupId) { Backup-RegValue $V $k }; $k.DeleteValue($V.Name); $Stats.Removed++; Write-Host "    Removed value: $($V.Label)" -ForegroundColor Green }
            $k.Close()
        }
    } catch { $Stats.Failed++; Write-Warning "    Could not delete value: $($V.Label) - $($_.Exception.Message)" }
    finally { $r.Base.Close() }
}

function Test-RegBinaryMention([Microsoft.Win32.RegistryKey]$Key, [int]$Depth = 0) {
    if (-not $Key -or $Depth -gt 40) { return $false }
    foreach ($n in $Key.GetValueNames()) {
        $v = $Key.GetValue($n)
        if ($v -is [byte[]]) { if ((Get-BytesText $v) -match $Pattern) { return $true } }
        elseif ("$v" -match $Pattern) { return $true }
    }
    foreach ($s in $Key.GetSubKeyNames()) {
        $c = $null
        try { $c = $Key.OpenSubKey($s); if (Test-RegBinaryMention $c ($Depth + 1)) { return $true } } catch {} finally { if ($c) { $c.Close() } }
    }
    $false
}

function Get-MruHits {
    # Explorer history lists store names in binary blobs that reg.exe cannot search.
    $rel = @('Software\Microsoft\Windows\Shell\BagMRU', 'Software\Microsoft\Windows\Shell\Bags',
             'Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs',
             'Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\OpenSavePidlMRU',
             'Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\LastVisitedPidlMRU',
             'Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\CIDSizeMRU',
             'Local Settings\Software\Microsoft\Windows\Shell\BagMRU', 'Local Settings\Software\Microsoft\Windows\Shell\Bags')
    $users = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::Users, [Microsoft.Win32.RegistryView]::Registry64)
    try {
        foreach ($hive in $users.GetSubKeyNames()) {
            $hits = @(); $bagHit = $false
            foreach ($r in $rel) {
                $k = $null
                try { $k = $users.OpenSubKey("$hive\$r") } catch {}
                if ($k) {
                    try { if (Test-RegBinaryMention $k) { $hits += "HKEY_USERS\$hive\$r"; if ($r -like '*BagMRU') { $bagHit = $true } } } finally { $k.Close() }
                }
            }
            if ($bagHit) {                                                    # BagMRU and Bags go together
                foreach ($r in @($rel | Where-Object { $_ -like '*\Bags' })) {
                    $p = "HKEY_USERS\$hive\$r"; $k = $users.OpenSubKey("$hive\$r")
                    if ($k) { $k.Close(); if ($hits -notcontains $p) { $hits += $p } }
                }
            }
            $hits
        }
    } finally { $users.Close() }
}

# ============================== SYSTEM OBJECTS ================================
function Get-UserProfiles {
    $list = New-Object System.Collections.Generic.List[object]
    Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList' -ErrorAction SilentlyContinue | ForEach-Object {
        $p = (Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction SilentlyContinue).ProfileImagePath
        if ($p) { $p = [Environment]::ExpandEnvironmentVariables($p); if (Test-Path -LiteralPath $p) { $list.Add([pscustomobject]@{ Sid = $_.PSChildName; Path = $p }) } }
    }
    $list
}

function Mount-UserHives($Profiles) {
    $mounted = New-Object System.Collections.Generic.List[string]
    foreach ($pr in $Profiles) {
        foreach ($h in @(@('', "$($pr.Path)\NTUSER.DAT"), @('_Classes', "$($pr.Path)\AppData\Local\Microsoft\Windows\UsrClass.dat"))) {
            if (Test-Path -LiteralPath "Registry::HKEY_USERS\$($pr.Sid)$($h[0])") { continue }
            if (-not (Test-Path -LiteralPath $h[1])) { continue }
            $m = "HKU\RRC_$($pr.Sid)$($h[0])"
            & reg.exe load $m $h[1] 2>$null | Out-Null
            if ($LASTEXITCODE -eq 0) { $mounted.Add($m) }
        }
    }
    $mounted
}

function Dismount-UserHives($Mounted) {
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    foreach ($m in $Mounted) { & reg.exe unload $m 2>$null | Out-Null }
}

function Get-EacGameLogs($Profiles) {
    foreach ($pr in $Profiles) {
        $root = [IO.Path]::Combine($pr.Path, 'AppData', 'Roaming', 'EasyAntiCheat')
        if (-not [IO.Directory]::Exists($root)) { continue }
        foreach ($d in [IO.Directory]::GetDirectories($root)) {
            $hit = $false
            try { foreach ($f in [IO.Directory]::EnumerateFiles($d, '*', [IO.SearchOption]::AllDirectories)) { if (Get-FileMention $f) { $hit = $true; break } } } catch {}
            if ($hit) { $d }
        }
    }
}

# ============================== FULL SCAN =====================================
function Invoke-FullScan($Profiles, [switch]$Quiet) {
    $drives = @(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' -ErrorAction SilentlyContinue | ForEach-Object { $_.DeviceID + '\' })
    $zones  = @($Profiles | ForEach-Object { "$($_.Path)\AppData\" }) + @("$env:ProgramData\", "$env:SystemRoot\Temp\")
    $skip   = @("$env:SystemRoot\WinSxS", "$env:SystemRoot\servicing", "$env:SystemRoot\Installer") + @($drives | ForEach-Object { $_ + $BackupName })
    $fs     = Invoke-FileScan -Roots $drives -TextZones $zones -SkipDirs $skip -Quiet:$Quiet
    if (-not $Quiet) { Write-Host '  Reading shortcuts, jump lists, Recycle Bin and log/config files...' }

    $S = [ordered]@{}                                                        # note: $S and $s are the same variable in PowerShell - no loop here may use $s
    $S.Drives     = $drives
    $S.Unreadable = $fs.Unreadable
    $S.RegUnreadable = 0
    $found        = @($fs.Names) + @($Cfg.InstallDirs | Where-Object { [IO.Directory]::Exists($_) -and @($fs.Names) -notcontains $_ -and (Test-SafeTarget $_) })
    $S.Names      = @($found | Sort-Object | ForEach-Object { [pscustomobject]@{ Path = $_; Reason = (Get-MatchReason $_) } })
    $S.Lnk        = @(Get-ContentHits $fs.Lnk 2MB)
    $S.Jump       = @(Get-ContentHits $fs.Jump 32MB | Select-Object Path, Snippet)
    $S.Bin        = @(Get-BinHits $fs.Bin)
    $S.Text       = @(Get-ContentHits $fs.Text 8MB | ForEach-Object { $_.Reason = [pscustomobject]@{ Sure = $false; Why = 'mentions the game, but the file can also hold other programs'' data' }; $_ })
    $S.ExeFiles   = @(Get-ExeFileHits $env:SystemRoot $Profiles $env:ProgramData)
    $S.EacLogs    = @(Get-EacGameLogs $Profiles)

    if (-not $Quiet) { Write-Host '  Checking processes, services, tasks, firewall, Defender...' }
    $S.Procs    = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $PID -and ($_.ProcessName -match $Pattern -or "$($_.Path)" -match $Pattern) })
    $S.Services = @(Get-CimInstance Win32_Service -ErrorAction SilentlyContinue | Where-Object { "$($_.Name) $($_.DisplayName) $($_.PathName)" -match $Pattern })
    $S.Tasks    = @(Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object {
                      "$($_.TaskName) $(@($_.Actions | ForEach-Object { "$($_.Execute) $($_.Arguments)" }) -join ' ')" -match $Pattern })
    $fw = @{}
    Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match $Pattern -or $_.Description -match $Pattern } | ForEach-Object { $fw[$_.Name] = $_ }
    Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue | Where-Object { $_.Program -match $Pattern } |
        Get-NetFirewallRule -ErrorAction SilentlyContinue | ForEach-Object { $fw[$_.Name] = $_ }
    $S.Firewall = @($fw.Values)
    $mp = $null; try { $mp = Get-MpPreference -ErrorAction Stop } catch {}
    $S.Defender = @(@($mp.ExclusionPath) + @($mp.ExclusionProcess) | Where-Object { $_ -and $_ -match $Pattern })

    $keys = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
    $vals = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
    $kept = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($tree in @(@('LocalMachine', 'SOFTWARE'), @('LocalMachine', 'SYSTEM\CurrentControlSet'), @('Users', ''))) {
        if (-not $Quiet) { Write-Host "  Searching registry: $($tree -join ' ')" }
        foreach ($h in [RobRunCleaner.RegSearch]::Find([Microsoft.Win32.RegistryHive]$tree[0], $tree[1], $Pattern, $RotPattern)) { Add-RegHit $h.Key $h.Name $h.Data $keys $vals $kept }
        $S.RegUnreadable += [RobRunCleaner.RegSearch]::Unreadable
    }
    [GC]::Collect()
    foreach ($h in @(Get-ExeRegKeys)) { if (-not $keys.ContainsKey($h.Key)) { $keys[$h.Key] = $h.Reason } }
    $S.RegKeys   = @(Get-TopKeys $keys)
    $S.Kept      = @($kept.Keys | Where-Object { -not $keys.ContainsKey($_) } | ForEach-Object { "$_  ($($kept[$_]))" })
    $S.RegValues = @(Get-OrphanValues @($vals.Values) $S.RegKeys)
    if (-not $Quiet) { Write-Host '  Checking Explorer history lists...' }
    $S.Mru       = @(Get-MruHits)

    $S.SteamRoots = @(Get-SteamRoots)
    $S.SteamLibs  = @(Get-SteamLibraries $S.SteamRoots)
    $S.Vdf        = @(Get-VdfCandidates $S.SteamRoots $S.SteamLibs)
    $S
}

$TraceKinds = 'Names', 'Lnk', 'Jump', 'Bin', 'Text', 'ExeFiles', 'EacLogs', 'Procs', 'Services', 'Tasks', 'Firewall', 'Defender', 'RegKeys', 'RegValues', 'Mru', 'Vdf'
function Get-TraceCount($Result) { $n = 0; foreach ($k in $TraceKinds) { $n += @($Result[$k]).Count }; $n }

# ============================== UI ============================================
function Show-List([string]$Title, $Items, [scriptblock]$Label, [scriptblock]$Action, [string]$Note, [switch]$Doubtful) {
    Write-Host ''
    Write-Host "=== $Title ($($Items.Count)) ===" -ForegroundColor $(if ($Doubtful) { 'Yellow' } else { 'Cyan' })
    if ($Note) { Write-Host "  $Note" -ForegroundColor Yellow }
    $n = 0
    foreach ($it in $Items) {
        $n++; Write-Host ('  [{0}] {1}' -f $n, (& $Label $it.Item))
        if ($it.Reason) { Write-Host "        why: $($it.Reason.Why)" -ForegroundColor DarkGray }
    }
    $a = Read-Host $(if ($Doubtful) { 'PICK = one by one (safest) | ALL = delete all listed | Enter = skip' } else { 'ALL = delete all listed | PICK = one by one | Enter = skip' })
    if ($a -eq 'ALL') { foreach ($it in $Items) { & $Action $it.Item } }
    elseif ($a -eq 'PICK') { foreach ($it in $Items) { if ((Read-Host "  Delete: $(& $Label $it.Item)  (YES / Enter)") -eq 'YES') { & $Action $it.Item } } }
}

function Invoke-Review([string]$Title, $Items, [scriptblock]$Label, [scriptblock]$Action, [string]$Note, [scriptblock]$Match) {
    # Items that carry a Reason (or get one from $Match) are split: sure matches first, doubtful ones in their own list.
    $all = @($Items | Where-Object { $null -ne $_ } | ForEach-Object {
        $why = if ($Match) { Get-MatchReason (& $Match $_) } elseif ($_ -isnot [string] -and $_.Reason) { $_.Reason } else { $null }
        [pscustomobject]@{ Item = $_; Reason = $why } })
    $sure  = @($all | Where-Object { -not $_.Reason -or $_.Reason.Sure })
    $check = @($all | Where-Object { $_.Reason -and -not $_.Reason.Sure })
    if ($sure.Count)  { Show-List $Title $sure $Label $Action $Note }
    if ($check.Count) { Show-List "$Title - CHECK THESE, may not be the game's" $check $Label $Action $Note -Doubtful }
}

function Confirm-Step([string]$Question, [string]$Word = 'YES') {
    (Read-Host "$Question  Type $Word to do it, Enter to skip") -ceq $Word
}

function Remove-EmptyDevParents($Profiles) {
    foreach ($pr in $Profiles) {
        foreach ($sub in @('AppData\LocalLow', 'AppData\Local', 'AppData\Roaming', 'AppData\Local\Temp', 'Documents', 'Saved Games')) {
            $d = "$($pr.Path)\$sub\$DevFolder"
            if ([IO.Directory]::Exists($d) -and @([IO.Directory]::GetFileSystemEntries($d)).Count -eq 0) { Remove-Tree $d }
        }
    }
    $users = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::Users, [Microsoft.Win32.RegistryView]::Registry64)
    try {
        foreach ($h in $users.GetSubKeyNames()) {
            $k = $null; try { $k = $users.OpenSubKey("$h\Software\$DevFolder") } catch {}
            if ($k) { $empty = $k.SubKeyCount -eq 0 -and $k.ValueCount -eq 0; $k.Close(); if ($empty) { Remove-RegKey "HKEY_USERS\$h\Software\$DevFolder" } }
        }
    } finally { $users.Close() }
}

#region MAIN  (everything above is definitions; the test harness loads only that part)
try { $Host.UI.RawUI.WindowTitle = 'ROB RUN Cleaner' } catch {}
function Stop-Pause { Read-Host 'Press Enter to close' | Out-Null }

Write-Host 'ROB RUN Cleaner  (Steam 4262460 / Playtest 4917110 / Kefir)' -ForegroundColor Cyan

if (-not $IsWin) { Write-Warning 'Windows only.'; return }
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($PSCommandPath -and $PSCommandPath -match '\.ps1$') {
        try {
            Start-Process powershell.exe -Verb RunAs -ErrorAction Stop -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
        } catch { Write-Warning 'Administrator rights were declined. Nothing was changed.'; Stop-Pause }
        return
    }
    Write-Warning 'Open PowerShell with "Run as administrator" and run this again.'; Stop-Pause; return
}

# ---------------- Remember the game while it is still installed ----------------
$steamProcs = 'steam', 'steamwebhelper', 'steamservice'
$print = Get-GameFingerprint @(Get-SteamLibraries @(Get-SteamRoots))
$Cfg.InstallDirs = @($print.Dirs); $Cfg.Exes = @($print.Exes)
foreach ($n in @($Cfg.InstallDirs | ForEach-Object { [IO.Path]::GetFileName($_) } | Select-Object -Unique)) {
    $rx = '[\\/]+common[\\/]+' + [regex]::Escape($n) + '(?=[\\/"%]|\s*$)'
    $Cfg.InstallRx = if ($Cfg.InstallRx) { "$($Cfg.InstallRx)|$rx" } else { "(?i)$rx" }
    if ($n -notmatch $Pattern) {                                              # Steam's folder name differs from the game's name: search for it too
        $Pattern    += "|$rx"
        $RotPattern += '|[\\/]+pbzzba[\\/]+' + [regex]::Escape((ConvertTo-Rot13 $n)) + '(?=[\\/]|\s*$)'
    }
}

Write-Host ''
if ($Cfg.InstallDirs.Count) { Write-Host "Game folder: $($Cfg.InstallDirs -join ', ')   Program files remembered: $($Cfg.Exes.Count)" -ForegroundColor Green }
else { Write-Host 'The game is not installed right now. Leftovers are searched by name and Steam ID.' }
Write-Host ''
Write-Host 'Do this now:' -ForegroundColor Yellow
Write-Host '  1. Close the game.'
Write-Host '  2. Steam > ROB RUN > Properties > General: turn OFF "Keep game saves in the Steam Cloud".'
if ($Cfg.InstallDirs.Count) {
    Write-Host '  3. Uninstall it in Steam.'
    if ((Read-Host 'Type UNINSTALL to open the Steam uninstall window, or press Enter if you did it yourself (or want this tool to remove the folder)') -eq 'UNINSTALL') {
        foreach ($id in $AppIds) {
            if (@(Get-SteamLibraries @(Get-SteamRoots) | Where-Object { [IO.File]::Exists([IO.Path]::Combine($_, 'steamapps', "appmanifest_$id.acf")) }).Count) {
                try { Start-Process "steam://uninstall/$id" -ErrorAction Stop } catch { Write-Warning 'Could not open Steam. Uninstall it there yourself.' }
            }
        }
        Read-Host 'Finish the uninstall in Steam, then press Enter' | Out-Null
    }
} else { Read-Host 'Press Enter when done' | Out-Null }

while (Get-Process $steamProcs -ErrorAction SilentlyContinue) {
    if ((Read-Host 'Steam is running. Exit Steam and press Enter, or type KILL to force-close it') -eq 'KILL') {
        Get-Process $steamProcs -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 2
    }
}

$profiles = @(Get-UserProfiles)
$mounted  = @()
$start    = Get-Date
try {
    $mounted = @(Mount-UserHives $profiles)

    $old = @(Get-BackupRoots)
    if ($old.Count) {
        Write-Host ''
        Write-Host "A safety backup from an earlier run exists: $($old -join ', ')" -ForegroundColor Yellow
        $a = Read-Host 'UNDO = put everything back | DELETE-BACKUP = delete it for good | Enter = keep it and continue'
        if ($a -eq 'UNDO') {
            $u = Restore-Backup $old
            Write-Host "Put back: $($u.Restored)   Could not put back: $($u.Failed)" -ForegroundColor Cyan
            Write-Host 'Services, firewall rules and Defender exclusions are not in this backup. If there is a Windows restore point called "Before Game Cleanup", it covers services and firewall rules.'
            Stop-Pause; return
        }
        if ($a -eq 'DELETE-BACKUP') { Clear-Backup $old; Write-Host 'Backup deleted.' -ForegroundColor Green }
    }

    Write-Host ''
    Write-Host 'Scanning (read-only). Large drives can take 10-40 minutes...' -ForegroundColor Cyan
    $Scan = Invoke-FullScan $profiles

    Write-Host ''
    Write-Host ("Scan finished in {0:N0} min. Found {1} item(s). Could not read: {2} folder(s), {3} registry key(s)." -f ((Get-Date) - $start).TotalMinutes, (Get-TraceCount $Scan), $Scan.Unreadable, $Scan.RegUnreadable) -ForegroundColor Cyan
    if ($Scan.Kept.Count) {
        Write-Host ''
        Write-Host 'Left alone - entries of other programs that only mention the game:'
        foreach ($x in $Scan.Kept) { Write-Host "  $x" -ForegroundColor DarkGray }
    }

    $point = $null
    if (Get-TraceCount $Scan) {
        Write-Host ''
        Write-Host 'Safety backup: deleted items are kept until you say so, and everything can be undone.' -ForegroundColor Cyan
        if ((Read-Host 'Enter = make a backup (recommended) | NO = delete permanently right away') -ne 'NO') {
            $Cfg.BackupId = (Get-Date).ToString('yyyyMMdd-HHmmss')
            try { $run = Get-SystemRunDir } catch { Write-Warning "Cannot create the backup: $($_.Exception.Message). Nothing was deleted."; Stop-Pause; return }
            Write-Host 'Creating a Windows restore point...'
            $point = New-RestorePoint
            if ($point) { Add-BackupRecord $run @{ Type = 'point'; From = 'Before Game Cleanup'; Item = "$point" }; Write-Host 'Restore point created.' -ForegroundColor Green }
            else { Write-Host 'Windows could not make a restore point (System Restore is probably off). Files and registry are still backed up.' -ForegroundColor Yellow }
        }
    }
    Write-Host ''
    Write-Host 'Review each list. Skip anything that is not ROB RUN.' -ForegroundColor Yellow

    $noUndo = if ($point) { 'UNDO cannot restore these; the Windows restore point can.' } else { 'These cannot be undone.' }
    Invoke-Review 'Running game processes' $Scan.Procs { param($p) "$($p.ProcessName) (PID $($p.Id)) $($p.Path)" } {
        param($p) try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { Write-Warning "    Could not stop $($p.ProcessName)" } } '' { param($p) "$($p.Path)\$($p.ProcessName).exe" }
    Invoke-Review 'Services' $Scan.Services { param($svc) "$($svc.Name) - $($svc.DisplayName)" } {
        param($svc) Stop-Service -Name $svc.Name -Force -ErrorAction SilentlyContinue
        & sc.exe delete $svc.Name | Out-Null
        if ($LASTEXITCODE -eq 0) { $Stats.Removed++ } else { $Stats.Failed++; Write-Warning "    Could not delete service $($svc.Name)" } } $noUndo { param($svc) "\$($svc.Name) $($svc.PathName)" }
    Invoke-Review 'Scheduled tasks' $Scan.Tasks { param($t) "$($t.TaskPath)$($t.TaskName)" } {
        param($t) try {
            if ($Cfg.BackupId) {
                $name = New-BackupName 't'; $dir = Get-SystemRunDir
                [IO.File]::WriteAllText([IO.Path]::Combine($dir, $name), (Export-ScheduledTask -TaskName $t.TaskName -TaskPath $t.TaskPath -ErrorAction Stop), [Text.Encoding]::Unicode)
                Add-BackupRecord $dir @{ Type = 'task'; From = "$($t.TaskPath)$($t.TaskName)"; Item = $name }
            }
            Unregister-ScheduledTask -TaskName $t.TaskName -TaskPath $t.TaskPath -Confirm:$false -ErrorAction Stop; $Stats.Removed++ } catch { $Stats.Failed++; Write-Warning "    $($_.Exception.Message)" } } '' { param($t) "$($t.TaskPath)$($t.TaskName) $(@($t.Actions | ForEach-Object { "$($_.Execute) $($_.Arguments)" }) -join ' ')" }
    Invoke-Review 'Firewall rules' $Scan.Firewall { param($r) "$($r.DisplayName)  [$($r.Name)]" } {
        param($r) try { Remove-NetFirewallRule -Name $r.Name -ErrorAction Stop; $Stats.Removed++ } catch { $Stats.Failed++; Write-Warning "    $($_.Exception.Message)" } } $noUndo {
        param($r) "\$($r.DisplayName) $(($r | Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue).Program)" }
    Invoke-Review 'Defender exclusions' $Scan.Defender { param($x) $x } {
        param($x) Remove-MpPreference -ExclusionPath $x -ErrorAction SilentlyContinue; Remove-MpPreference -ExclusionProcess $x -ErrorAction SilentlyContinue; $Stats.Removed++ } 'Not covered by UNDO.' { param($x) $x }
    Invoke-Review 'Files and folders named after the game' $Scan.Names { param($h) if ([IO.Directory]::Exists($h.Path)) { "$($h.Path)   [folder + everything in it]" } else { $h.Path } } { param($h) Remove-Tree $h.Path }
    Invoke-Review 'Recycle Bin items' $Scan.Bin { param($b) "Recycle Bin: $($b.Original)" } { param($b) Remove-Tree $b.R; Remove-Tree $b.I } '' { param($b) $b.Original }
    Invoke-Review 'Shortcuts that point to the game' $Scan.Lnk { param($h) $h.Path } { param($h) Remove-Tree $h.Path }
    Invoke-Review 'Easy Anti-Cheat log folders for the game' $Scan.EacLogs { param($p) $p } { param($p) Remove-Tree $p }
    Invoke-Review 'Log/config files that mention the game' $Scan.Text { param($h) "$($h.Path)`n        ...$($h.Snippet)..." } { param($h) Remove-Tree $h.Path } 'Read the snippet. These files can belong to other apps (Steam, NVIDIA, Discord). PICK is safest.'
    $stopExplorer = { if (-not $Cfg.ExplorerStopped) { Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep 2; $Cfg.ExplorerStopped = $true } }   # Explorer rewrites history from memory
    Invoke-Review 'Jump lists that mention the game' $Scan.Jump { param($h) $h.Path } { param($h) & $stopExplorer; Remove-Tree $h.Path } 'Each file is one app''s full recent-items list (e.g. Steam). Windows rebuilds it. Explorer restarts.'
    Invoke-Review 'Prefetch files and crash reports for the game''s .exe files' $Scan.ExeFiles { param($h) $h.Path } { param($h) Remove-Tree $h.Path }
    Invoke-Review 'Registry keys' $Scan.RegKeys { param($k) $k.Key } { param($k) Remove-RegKey $k.Key }
    Invoke-Review 'Registry values' $Scan.RegValues { param($v) $v.Label } { param($v) Remove-RegValue $v }
    Invoke-Review 'Explorer history lists that mention the game' $Scan.Mru { param($k) $k } { param($k) & $stopExplorer; Remove-RegKey $k } 'Whole list is cleared (recent files / folder views). Windows rebuilds it. Explorer restarts.'
    if ($Cfg.ExplorerStopped) { Start-Process explorer.exe; $Cfg.ExplorerStopped = $false }
    if ($Scan.Vdf.Count -and (Get-Process $steamProcs -ErrorAction SilentlyContinue)) {
        Write-Warning 'Steam was reopened - skipping Steam config cleanup (it would overwrite the files). Close Steam and run again.'
        $Scan.Vdf = @()
    }
    Invoke-Review 'Steam config entries (playtime, launch options, library list)' $Scan.Vdf { param($c) $c.Path } { param($c) Write-VdfCandidate $c } 'Only the ROB RUN entries are removed from each file. Steam must stay closed.'

    Remove-EmptyDevParents $profiles

    # ---------------- Optional deep clean ----------------
    Write-Host ''
    Write-Host '=== Optional deep clean (shared items) ===' -ForegroundColor Cyan

    $eacSvc  = @(Get-CimInstance Win32_Service -Filter "Name LIKE 'EasyAntiCheat%'" -ErrorAction SilentlyContinue)
    $eacDirs = @("${env:ProgramFiles(x86)}\EasyAntiCheat_EOS", "${env:ProgramFiles(x86)}\EasyAntiCheat", "$env:ProgramFiles\EasyAntiCheat_EOS", "$env:ProgramFiles\EasyAntiCheat") |
               Where-Object { $_ -and [IO.Directory]::Exists($_) }
    if ($eacSvc.Count -or $eacDirs.Count) {
        $others = @(foreach ($l in $Scan.SteamLibs) { Get-ChildItem -LiteralPath "$l\steamapps\common" -Directory -ErrorAction SilentlyContinue |
                    Where-Object { $_.Name -notmatch $Pattern -and (Test-Path -LiteralPath "$($_.FullName)\EasyAntiCheat") } | ForEach-Object { $_.Name } })
        Write-Host 'Easy Anti-Cheat (installed by ROB RUN) is still on this PC.' -ForegroundColor Yellow
        if ($others.Count) { Write-Host "  Other games here also use it: $($others -join ', '). They will reinstall it on next launch." -ForegroundColor Yellow }
        if (Confirm-Step 'Remove Easy Anti-Cheat service, files and logs?') {
            foreach ($svc in $eacSvc) {
                Stop-Service -Name $svc.Name -Force -ErrorAction SilentlyContinue
                & sc.exe delete $svc.Name | Out-Null
                if ($LASTEXITCODE -eq 0) { $Stats.Removed++ } else { $Stats.Failed++ }
            }
            foreach ($d in $eacDirs) { Remove-Tree $d }
            foreach ($pr in $profiles) { $d = "$($pr.Path)\AppData\Roaming\EasyAntiCheat"; if ([IO.Directory]::Exists($d)) { Remove-Tree $d } }
        }
    }

    $caches = @(foreach ($sr in $Scan.SteamRoots) { "$sr\appcache", "$sr\logs", "$sr\depotcache", "$sr\dumps", "$sr\config\htmlcache" }) +
              @($profiles | ForEach-Object { "$($_.Path)\AppData\Local\Steam\htmlcache" }) | Where-Object { [IO.Directory]::Exists($_) }
    if ($caches.Count -and (Confirm-Step 'Clear Steam caches and logs (app info, store/web cache, download logs)? Steam rebuilds them.')) {
        foreach ($c in $caches) { foreach ($e in [IO.Directory]::GetFileSystemEntries($c)) { Remove-Tree $e } }
    }

    $gpu = @(foreach ($pr in $profiles) { foreach ($sub in 'NVIDIA\DXCache', 'NVIDIA\GLCache', 'AMD\DxCache', 'AMD\DxcCache', 'AMD\VkCache', 'AMD\GLCache', 'Intel\ShaderCache', 'D3DSCache') {
             "$($pr.Path)\AppData\Local\$sub" } }) + @("$env:ProgramData\NVIDIA Corporation\NV_Cache") | Where-Object { [IO.Directory]::Exists($_) }
    if ($gpu.Count -and (Confirm-Step 'Clear GPU/DirectX shader caches (all games; rebuilt automatically, first launches may stutter)?')) {
        foreach ($c in $gpu) { foreach ($e in [IO.Directory]::GetFileSystemEntries($c)) { Remove-Tree $e } }
    }

    if (Confirm-Step 'Clear Windows thumbnail + icon caches (can hold game icons/screenshots)? Explorer restarts.') {
        Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep 2
        foreach ($pr in $profiles) {
            $d = "$($pr.Path)\AppData\Local\Microsoft\Windows\Explorer"
            if ([IO.Directory]::Exists($d)) { foreach ($f in [IO.Directory]::GetFiles($d)) { $n = [IO.Path]::GetFileName($f); if ($n -like 'thumbcache_*.db' -or $n -like 'iconcache_*.db') { Remove-Tree $f } } }
            $ic = "$($pr.Path)\AppData\Local\IconCache.db"; if ([IO.File]::Exists($ic)) { Remove-Tree $ic }
        }
        Start-Process explorer.exe
    }

    $acts = @(foreach ($pr in $profiles) { $d = "$($pr.Path)\AppData\Local\ConnectedDevicesPlatform"
              if ([IO.Directory]::Exists($d)) { Get-ChildItem -LiteralPath $d -Recurse -Force -File -Filter 'ActivitiesCache.db*' -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName } } })
    if ($acts.Count -and (Confirm-Step 'Delete Windows activity history (Timeline database: which apps you used and when)?')) { foreach ($a in $acts) { Remove-Tree $a } }

    if (Confirm-Step 'Reset Windows Search index (it can list game file names; rebuilds in the background)?') {
        Stop-Service WSearch -Force -ErrorAction SilentlyContinue
        $sd = "$env:ProgramData\Microsoft\Search\Data\Applications\Windows"
        if ([IO.Directory]::Exists($sd)) { foreach ($e in [IO.Directory]::GetFileSystemEntries($sd)) { Remove-Tree $e } }
        Set-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows Search' -Name SetupCompletedSuccessfully -Value 0 -ErrorAction SilentlyContinue
        Start-Service WSearch -ErrorAction SilentlyContinue
    }

    if (Confirm-Step 'Search Application/System event logs for the game (takes a few minutes)?') {
        foreach ($log in 'Application', 'System') {
            $n = 0
            try { Get-WinEvent -LogName $log -ErrorAction Stop | ForEach-Object { if ($_.ToXml() -match $Pattern) { $n++ } } } catch {}
            if ($n -gt 0) {
                Write-Host "  $log log: $n event(s) mention the game. Windows cannot delete single events." -ForegroundColor Yellow
                if (Confirm-Step "  Clear the ENTIRE $log log?" 'CLEAR') { & wevtutil.exe cl $log; if ($LASTEXITCODE -eq 0) { $Stats.Removed++ } else { $Stats.Failed++ } }
            } else { Write-Host "  $log log: nothing found." }
        }
    }

    # ---------------- Finish: drop the backup, or keep it ----------------
    if ($Cfg.BackupId -and $Cfg.BackupN -eq 0) {                              # nothing was deleted: leave no empty backup behind
        Clear-Backup @($run)
        foreach ($x in @(Get-BackupRoots)) { if (@([IO.Directory]::GetFileSystemEntries($x)).Count -eq 0) { Remove-TreeCore $x } }
        $Cfg.BackupId = $null; $Stats.Removed = 0
    }
    $roots = @(Get-BackupRoots)
    if ($roots.Count) {
        Write-Host ''
        Write-Host "=== Safety backup: $($roots -join ', ') ===" -ForegroundColor Cyan
        Write-Host 'The deleted items are still in there. The PC is not trace-free until the backup is deleted.' -ForegroundColor Yellow
        if ((Read-Host 'DELETE-BACKUP = delete it for good, no undo after this | Enter = keep it (run this again later for UNDO or DELETE-BACKUP)') -eq 'DELETE-BACKUP') {
            $count = $Stats.Removed; Clear-Backup $roots; $Stats.Removed = $count
            $Cfg.BackupId = $null
            foreach ($x in $Cfg.Pending) { Remove-TreeCore $x }
            $Cfg.Pending.Clear()
            $roots = @(Get-BackupRoots)
        }
    }
    if ($Cfg.Pending.Count) {
        Write-Host "$($Cfg.Pending.Count) item(s) were in use and are still there. Restart, then run this again:" -ForegroundColor Yellow
        foreach ($x in $Cfg.Pending) { Write-Host "  $x" }
    }

    $shadows = @(Get-CimInstance Win32_ShadowCopy -ErrorAction SilentlyContinue)
    if ($roots.Count) { Write-Host 'Restore points and the free-space wipe are skipped while the backup exists.' -ForegroundColor Yellow }
    elseif ($shadows.Count) {
        Write-Host "$($shadows.Count) restore point(s)/shadow copies can hold old copies of game files." -ForegroundColor Yellow
        if (Confirm-Step 'Delete ALL restore points? You can no longer roll Windows back to them.' 'DELETE-RESTORE-POINTS') {
            & vssadmin.exe delete shadows /all /quiet | Out-Null
            if ($LASTEXITCODE -eq 0) { $Stats.Removed++ } else { $Stats.Failed++; Write-Warning '    vssadmin failed' }
        }
    }

    if (-not $roots.Count -and $Stats.OnReboot -eq 0 -and (Confirm-Step 'Wipe free space on all drives so deleted files cannot be recovered? Takes HOURS.')) {
        foreach ($d in $Scan.Drives) { Write-Host "  Wiping free space on $d ..."; & cipher.exe "/w:$d" }
    } elseif ($Stats.OnReboot -gt 0) {
        Write-Host 'Free-space wipe skipped: some files delete at reboot. Reboot, run again, then choose the wipe.' -ForegroundColor Yellow
    }

    # ---------------- Verify ----------------
    if (Confirm-Step 'Run a verification scan now (same full scan, no deleting)?') {
        $Check = Invoke-FullScan $profiles -Quiet
        $left = Get-TraceCount $Check
        if ($left -eq 0) { Write-Host $(if ($roots.Count) { 'VERIFIED: no traces outside the safety backup.' } else { 'VERIFIED: no traces found.' }) -ForegroundColor Green }
        else {
            Write-Host "$left item(s) still found:" -ForegroundColor Yellow
            foreach ($k in $TraceKinds) {
                if (@($Check[$k]).Count) { Write-Host ("  {0,-10} {1}" -f $k, @($Check[$k]).Count) }
            }
            Write-Host '  Items you skipped, locked items (reboot) or shared files will show here.'
        }
    }
}
finally {
    Dismount-UserHives $mounted
}

Write-Host ''
Write-Host '=== Done ===' -ForegroundColor Cyan
Write-Host ("Deleted: {0}   At reboot: {1}   Failed: {2}   Protected/skipped: {3}" -f $Stats.Removed, $Stats.OnReboot, $Stats.Failed, $Stats.Skipped)
Write-Host 'Next: restart Windows, then run this again. Clean = verification shows 0.'
Write-Host ''
Write-Host 'Outside this PC''s reach:' -ForegroundColor Yellow
Write-Host ' - Steam account (license, playtime, cloud saves): help.steampowered.com > ROB RUN > remove from account.'
Write-Host ' - Kefir game account/server data: contact Kefir support.'
Write-Host ' - Windows internal logs that cannot be edited safely: Amcache, ShimCache, SRUM (age out over time).'
Write-Host ' - Backups, OneDrive, other PCs, browser history, Discord activity.'
Stop-Pause
}
