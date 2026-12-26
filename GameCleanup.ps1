#Requires -Version 5.1
<#
  ROB RUN Cleaner  -  removes local traces of ROB RUN (Steam app 4262460, Playtest 4917110, developer Kefir).
  Windows 10/11, Windows PowerShell 5.1+.

  RUN (Admin PowerShell):
    powershell -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\Desktop\GameCleanup.ps1"

  FLOW:  read-only scan  ->  review each category (ALL / PICK / Enter=skip)  ->  optional deep clean  ->  verify scan.
  SAFETY:
    - Nothing is deleted until you answer ALL or PICK for that category.
    - Never follows junctions/symlinks (removes the link only). Never deletes drive roots, Windows,
      Program Files, ProgramData or user-profile root folders, or this script itself.
    - Shared things (Easy Anti-Cheat, caches, logs, restore points, event logs) are separate opt-in steps.
    - Locked files are scheduled for deletion at next reboot.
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
$Cfg   = @{}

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
$Pattern    = '(?i)rob[ ._-]*run|(?<!\d)(?:' + $idAlt + ')(?!\d)' + (-join @($extra | ForEach-Object { '|' + [regex]::Escape($_) }))
$RotPattern = '(?i)ebo[ ._-]*eha' + (-join @($extra | ForEach-Object { '|' + [regex]::Escape((ConvertTo-Rot13 $_)) }))   # UserAssist is ROT13
$RegTerms   = @('rob*run', 'ebo*eha') + $AppIds + $extra + @($extra | ForEach-Object { ConvertTo-Rot13 $_ })
$TextExt    = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$Cfg.RegTerms = $RegTerms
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
    Add-Type -Namespace RobRunCleaner -Name Native -MemberDefinition '[DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool MoveFileEx(string lpExistingFileName, string lpNewFileName, int dwFlags);'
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
    Remove-TreeCore $Path
}

# ============================== CONTENT HELPERS ===============================
function Get-BytesText([byte[]]$b) {
    if (-not $b -or $b.Length -lt 2) { return '' }
    $u = [Text.Encoding]::Unicode
    $u.GetString($b) + "`n" + $u.GetString($b, 1, $b.Length - 1) + "`n" + [Text.Encoding]::GetEncoding(28591).GetString($b)
}

function Get-FileMention([string]$Path, [long]$MaxBytes = 8MB) {
    # Returns a short snippet around the first match, or $null.
    try {
        $fi = New-Object IO.FileInfo $Path
        if (-not $fi.Exists -or $fi.Length -eq 0 -or $fi.Length -gt $MaxBytes) { return $null }
        $t = Get-BytesText ([IO.File]::ReadAllBytes($Path))
    } catch { return $null }
    $m = [regex]::Match($t, $Pattern)
    if (-not $m.Success) { return $null }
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
        $snip = Get-FileMention $p $Max
        if ($snip) { [pscustomobject]@{ Path = $p; Snippet = $snip } }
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

function Get-PrefetchHits([string[]]$NameHits, [string]$PrefetchDir) {
    $generic = @('unitycrashhandler64.exe', 'unitycrashhandler32.exe', 'crashreportclient.exe', 'vc_redist.x64.exe',
                 'vc_redist.x86.exe', 'dxsetup.exe', 'easyanticheat_eos_setup.exe', 'easyanticheat_setup.exe')
    $exe = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($h in $NameHits) {
        if ($h -like '*.exe') { [void]$exe.Add([IO.Path]::GetFileName($h)) }
        elseif ([IO.Directory]::Exists($h)) {
            try { foreach ($f in [IO.Directory]::EnumerateFiles($h, '*.exe', [IO.SearchOption]::AllDirectories)) { [void]$exe.Add([IO.Path]::GetFileName($f)) } } catch {}
        }
    }
    [void]$exe.Add('start_protected_game.exe')                                # EAC launcher used by ROB RUN
    $prefixes = @($exe | Where-Object { $generic -notcontains $_.ToLowerInvariant() } | ForEach-Object {
        $u = $_.ToUpperInvariant(); if ($u.Length -gt 29) { $u.Substring(0, 29) } else { $u } })
    if (-not $PrefetchDir -or -not [IO.Directory]::Exists($PrefetchDir)) { return }
    foreach ($pf in [IO.Directory]::GetFiles($PrefetchDir, '*.pf')) {
        $n = [IO.Path]::GetFileName($pf)
        if ($n -match $Pattern) { continue }                                  # already in name hits
        foreach ($pre in $prefixes) { if ($n.StartsWith("$pre-", $OIC)) { $pf; break } }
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
        [IO.File]::WriteAllText($c.Path, $c.NewText, (New-Object Text.UTF8Encoding($c.Bom)))
        $Stats.Removed++; Write-Host "    Cleaned: $($c.Path)" -ForegroundColor Green
    } catch { $Stats.Failed++; Write-Warning "    Could not write: $($c.Path) - $($_.Exception.Message)" }
}

# ============================== REGISTRY ======================================
$SkipKeyRx  = '(?i)\\Schedule\\TaskCache\\|\\Windows Defender\\|\\FirewallPolicy\\FirewallRules$'
$PromoteRx  = '(?i)^(.*\\GameConfigStore\\Children\\[^\\]+)$|^(.*\\CurrentVersion\\Uninstall\\[^\\]+)$|^(.*\\Valve\\Steam\\Apps\\[^\\]+)$'

function ConvertFrom-RegQuery([string[]]$Lines, $Keys, $Values) {
    $key = $null
    foreach ($line in $Lines) {
        if ($line -match '^HKEY_') {
            $key = $line.TrimEnd()
            if ($key -match $SkipKeyRx) { continue }
            $leaf = ($key -split '\\')[-1]
            if ($leaf -match $Pattern -or ($key -match '\\UserAssist\\' -and $leaf -match $RotPattern)) { [void]$Keys.Add($key) }
            continue
        }
        if (-not $key -or $key -match $SkipKeyRx) { continue }
        if ($line -notmatch '^ {4}(.+?) {4}(REG_[A-Z_]+)(?: {4}(.*))?$') { continue }
        $name = $Matches[1]; $data = $Matches[3]
        if ($name -eq 'PendingFileRenameOperations') { continue }             # never touch pending OS file operations
        $isUA = $key -match '\\UserAssist\\'
        if (-not ("$name $data" -match $Pattern -or ($isUA -and $name -match $RotPattern))) { continue }
        if ($key -match $PromoteRx) { [void]$Keys.Add($key); continue }       # whole entry belongs to the game
        if ($name -eq '(Default)') { $name = '' }
        $id = "$key|$name"
        if (-not $Values.ContainsKey($id)) {
            $shown = if ($isUA) { ConvertTo-Rot13 $name } elseif ($name -eq '') { '(Default)' } else { $name }
            $Values[$id] = [pscustomobject]@{ Key = $key; Name = $name; Label = "$key -> $shown" }
        }
    }
}

function Initialize-RegTerms {
    # Self-test: confirm reg.exe honours the * wildcard; otherwise fall back to literal spellings.
    $k = 'HKCU\Software\RRC_SelfTest'
    & reg.exe add $k /v t /t REG_SZ /d 'x ROB RUN x' /f 2>$null | Out-Null
    $hit = @(& reg.exe query $k /s /f 'rob*run' 2>$null) -match 'ROB RUN'
    & reg.exe delete $k /f 2>$null | Out-Null
    if (-not $hit) {
        Write-Host '  reg.exe wildcard not supported here - using literal spellings (slower).' -ForegroundColor Yellow
        $Cfg.RegTerms = @('rob run', 'robrun', 'rob_run', 'rob-run', 'rob.run', 'ebo eha', 'eboeha', 'ebo_eha') + @($RegTerms | Where-Object { $_ -notlike '*`**' })
    }
}

function Get-TopKeys($Keys) {
    $top = New-Object System.Collections.Generic.List[string]
    foreach ($k in @($Keys | Sort-Object Length)) {
        $covered = $false
        foreach ($t in $top) { if ($k.Equals($t, $OIC) -or $k.StartsWith("$t\", $OIC)) { $covered = $true; break } }
        if (-not $covered) { $top.Add($k) }
    }
    $top
}

function Get-OrphanValues($Values, $TopKeys) {
    foreach ($v in $Values) {
        $covered = $false
        foreach ($t in $TopKeys) { if ($v.Key.Equals($t, $OIC) -or $v.Key.StartsWith("$t\", $OIC)) { $covered = $true; break } }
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
        if ($c) { $c.Close(); $k.DeleteSubKeyTree($leaf, $false); $Stats.Removed++; Write-Host "    Removed key: $Full" -ForegroundColor Green }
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
            if ($k.GetValueNames() -contains $V.Name) { $k.DeleteValue($V.Name); $Stats.Removed++; Write-Host "    Removed value: $($V.Label)" -ForegroundColor Green }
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
    $skip   = @("$env:SystemRoot\WinSxS", "$env:SystemRoot\servicing", "$env:SystemRoot\Installer")
    $fs     = Invoke-FileScan -Roots $drives -TextZones $zones -SkipDirs $skip -Quiet:$Quiet
    if (-not $Quiet) { Write-Host '  Reading shortcuts, jump lists, Recycle Bin and log/config files...' }

    $S = [ordered]@{}
    $S.Drives     = $drives
    $S.Unreadable = $fs.Unreadable
    $S.Names      = @($fs.Names | Sort-Object)
    $S.Lnk        = @(Get-ContentHits $fs.Lnk 2MB)
    $S.Jump       = @(Get-ContentHits $fs.Jump 32MB)
    $S.Bin        = @(Get-BinHits $fs.Bin)
    $S.Text       = @(Get-ContentHits $fs.Text 8MB)
    $S.Prefetch   = @(Get-PrefetchHits $S.Names "$env:SystemRoot\Prefetch")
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

    $keys = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $vals = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($root in @('HKLM\SOFTWARE', 'HKLM\SYSTEM\CurrentControlSet', 'HKU')) {
        foreach ($term in $Cfg.RegTerms) {
            if (-not $Quiet) { Write-Host "  Registry $root : '$term'" }
            ConvertFrom-RegQuery @(& reg.exe query $root /s /f $term 2>$null) $keys $vals
        }
    }
    $S.RegKeys   = @(Get-TopKeys $keys)
    $S.RegValues = @(Get-OrphanValues @($vals.Values) $S.RegKeys)
    if (-not $Quiet) { Write-Host '  Checking Explorer history lists...' }
    $S.Mru       = @(Get-MruHits)

    $S.SteamRoots = @(Get-SteamRoots)
    $S.SteamLibs  = @(Get-SteamLibraries $S.SteamRoots)
    $S.Vdf        = @(Get-VdfCandidates $S.SteamRoots $S.SteamLibs)
    $S
}

function Get-TraceCount($S) {
    $n = 0
    foreach ($k in 'Names', 'Lnk', 'Jump', 'Bin', 'Text', 'Prefetch', 'EacLogs', 'Procs', 'Services', 'Tasks', 'Firewall', 'Defender', 'RegKeys', 'RegValues', 'Mru', 'Vdf') { $n += @($S[$k]).Count }
    $n
}

# ============================== UI ============================================
function Invoke-Review([string]$Title, $Items, [scriptblock]$Label, [scriptblock]$Action, [string]$Note) {
    $Items = @($Items | Where-Object { $null -ne $_ })
    if ($Items.Count -eq 0) { return }
    Write-Host ''
    Write-Host "=== $Title ($($Items.Count)) ===" -ForegroundColor Cyan
    if ($Note) { Write-Host "  $Note" -ForegroundColor Yellow }
    $n = 0
    foreach ($it in $Items) { $n++; Write-Host ('  [{0}] {1}' -f $n, (& $Label $it)) }
    $a = Read-Host 'ALL = delete all listed | PICK = one by one | Enter = skip'
    if ($a -eq 'ALL') { foreach ($it in $Items) { & $Action $it } }
    elseif ($a -eq 'PICK') { foreach ($it in $Items) { if ((Read-Host "  Delete: $(& $Label $it)  (YES / Enter)") -eq 'YES') { & $Action $it } } }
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

Write-Host ''
Write-Host 'Before you continue:' -ForegroundColor Yellow
Write-Host '  1. Steam > ROB RUN > Properties > General: turn OFF "Keep game saves in the Steam Cloud".'
Write-Host '  2. Steam > ROB RUN > Manage > Uninstall (recommended; this tool also removes the folder).'
Write-Host '  3. Close the game.'
Read-Host 'Press Enter when done' | Out-Null

$steamProcs = 'steam', 'steamwebhelper', 'steamservice'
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
    Initialize-RegTerms
    Write-Host ''
    Write-Host 'Scanning (read-only). Large drives can take 10-40 minutes...' -ForegroundColor Cyan
    $S = Invoke-FullScan $profiles

    Write-Host ''
    Write-Host ("Scan finished in {0:N0} min. Found {1} item(s). Unreadable folders skipped: {2}" -f ((Get-Date) - $start).TotalMinutes, (Get-TraceCount $S), $S.Unreadable) -ForegroundColor Cyan
    Write-Host 'Review each list. Skip anything that is not ROB RUN.' -ForegroundColor Yellow

    Invoke-Review 'Running game processes' $S.Procs { param($p) "$($p.ProcessName) (PID $($p.Id)) $($p.Path)" } {
        param($p) try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; $Stats.Removed++ } catch { $Stats.Failed++ } }
    Invoke-Review 'Services' $S.Services { param($s) "$($s.Name) - $($s.DisplayName)" } {
        param($s) Stop-Service -Name $s.Name -Force -ErrorAction SilentlyContinue
        & sc.exe delete $s.Name | Out-Null
        if ($LASTEXITCODE -eq 0) { $Stats.Removed++ } else { $Stats.Failed++; Write-Warning "    Could not delete service $($s.Name)" } }
    Invoke-Review 'Scheduled tasks' $S.Tasks { param($t) "$($t.TaskPath)$($t.TaskName)" } {
        param($t) try { Unregister-ScheduledTask -TaskName $t.TaskName -TaskPath $t.TaskPath -Confirm:$false -ErrorAction Stop; $Stats.Removed++ } catch { $Stats.Failed++; Write-Warning "    $($_.Exception.Message)" } }
    Invoke-Review 'Firewall rules' $S.Firewall { param($r) "$($r.DisplayName)  [$($r.Name)]" } {
        param($r) try { Remove-NetFirewallRule -Name $r.Name -ErrorAction Stop; $Stats.Removed++ } catch { $Stats.Failed++; Write-Warning "    $($_.Exception.Message)" } }
    Invoke-Review 'Defender exclusions' $S.Defender { param($x) $x } {
        param($x) Remove-MpPreference -ExclusionPath $x -ErrorAction SilentlyContinue; Remove-MpPreference -ExclusionProcess $x -ErrorAction SilentlyContinue; $Stats.Removed++ }
    Invoke-Review 'Files and folders named after the game' $S.Names { param($p) if ([IO.Directory]::Exists($p)) { "$p   [folder + everything in it]" } else { $p } } { param($p) Remove-Tree $p }
    Invoke-Review 'Recycle Bin items' $S.Bin { param($b) "Recycle Bin: $($b.Original)" } { param($b) Remove-Tree $b.R; Remove-Tree $b.I }
    Invoke-Review 'Shortcuts that point to the game' $S.Lnk { param($h) $h.Path } { param($h) Remove-Tree $h.Path }
    Invoke-Review 'Easy Anti-Cheat log folders for the game' $S.EacLogs { param($p) $p } { param($p) Remove-Tree $p }
    Invoke-Review 'Log/config files that mention the game' $S.Text { param($h) "$($h.Path)`n        ...$($h.Snippet)..." } { param($h) Remove-Tree $h.Path } 'Read the snippet. These files can belong to other apps (Steam, NVIDIA, Discord). PICK is safest.'
    $stopExplorer = { if (-not $Cfg.ExplorerStopped) { Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep 2; $Cfg.ExplorerStopped = $true } }   # Explorer rewrites history from memory
    Invoke-Review 'Jump lists that mention the game' $S.Jump { param($h) $h.Path } { param($h) & $stopExplorer; Remove-Tree $h.Path } 'Each file is one app''s full recent-items list (e.g. Steam). Windows rebuilds it. Explorer restarts.'
    Invoke-Review 'Prefetch entries for the game''s .exe files' $S.Prefetch { param($p) $p } { param($p) Remove-Tree $p } 'Matched by .exe name. START_PROTECTED_GAME is used by every Easy Anti-Cheat game.'
    Invoke-Review 'Registry keys' $S.RegKeys { param($k) $k } { param($k) Remove-RegKey $k }
    Invoke-Review 'Registry values' $S.RegValues { param($v) $v.Label } { param($v) Remove-RegValue $v }
    Invoke-Review 'Explorer history lists that mention the game' $S.Mru { param($k) $k } { param($k) & $stopExplorer; Remove-RegKey $k } 'Whole list is cleared (recent files / folder views). Windows rebuilds it. Explorer restarts.'
    if ($Cfg.ExplorerStopped) { Start-Process explorer.exe; $Cfg.ExplorerStopped = $false }
    if ($S.Vdf.Count -and (Get-Process $steamProcs -ErrorAction SilentlyContinue)) {
        Write-Warning 'Steam was reopened - skipping Steam config cleanup (it would overwrite the files). Close Steam and run again.'
        $S.Vdf = @()
    }
    Invoke-Review 'Steam config entries (playtime, launch options, library list)' $S.Vdf { param($c) $c.Path } { param($c) Write-VdfCandidate $c } 'Only the ROB RUN entries are removed from each file. Steam must stay closed.'

    Remove-EmptyDevParents $profiles

    # ---------------- Optional deep clean ----------------
    Write-Host ''
    Write-Host '=== Optional deep clean (shared items) ===' -ForegroundColor Cyan

    $eacSvc  = @(Get-CimInstance Win32_Service -Filter "Name LIKE 'EasyAntiCheat%'" -ErrorAction SilentlyContinue)
    $eacDirs = @("${env:ProgramFiles(x86)}\EasyAntiCheat_EOS", "${env:ProgramFiles(x86)}\EasyAntiCheat", "$env:ProgramFiles\EasyAntiCheat_EOS", "$env:ProgramFiles\EasyAntiCheat") |
               Where-Object { $_ -and [IO.Directory]::Exists($_) }
    if ($eacSvc.Count -or $eacDirs.Count) {
        $others = @(foreach ($l in $S.SteamLibs) { Get-ChildItem -LiteralPath "$l\steamapps\common" -Directory -ErrorAction SilentlyContinue |
                    Where-Object { $_.Name -notmatch $Pattern -and (Test-Path -LiteralPath "$($_.FullName)\EasyAntiCheat") } | ForEach-Object { $_.Name } })
        Write-Host 'Easy Anti-Cheat (installed by ROB RUN) is still on this PC.' -ForegroundColor Yellow
        if ($others.Count) { Write-Host "  Other games here also use it: $($others -join ', '). They will reinstall it on next launch." -ForegroundColor Yellow }
        if (Confirm-Step 'Remove Easy Anti-Cheat service, files and logs?') {
            foreach ($s in $eacSvc) {
                Stop-Service -Name $s.Name -Force -ErrorAction SilentlyContinue
                & sc.exe delete $s.Name | Out-Null
                if ($LASTEXITCODE -eq 0) { $Stats.Removed++ } else { $Stats.Failed++ }
            }
            foreach ($d in $eacDirs) { Remove-Tree $d }
            foreach ($pr in $profiles) { $d = "$($pr.Path)\AppData\Roaming\EasyAntiCheat"; if ([IO.Directory]::Exists($d)) { Remove-Tree $d } }
        }
    }

    $caches = @(foreach ($s in $S.SteamRoots) { "$s\appcache", "$s\logs", "$s\depotcache", "$s\dumps", "$s\config\htmlcache" }) +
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

    $shadows = @(Get-CimInstance Win32_ShadowCopy -ErrorAction SilentlyContinue)
    if ($shadows.Count) {
        Write-Host "$($shadows.Count) restore point(s)/shadow copies can hold old copies of game files." -ForegroundColor Yellow
        if (Confirm-Step 'Delete ALL restore points? You can no longer roll Windows back to them.' 'DELETE-RESTORE-POINTS') {
            & vssadmin.exe delete shadows /all /quiet | Out-Null
            if ($LASTEXITCODE -eq 0) { $Stats.Removed++ } else { $Stats.Failed++; Write-Warning '    vssadmin failed' }
        }
    }

    if ($Stats.OnReboot -eq 0 -and (Confirm-Step 'Wipe free space on all drives so deleted files cannot be recovered? Takes HOURS.')) {
        foreach ($d in $S.Drives) { Write-Host "  Wiping free space on $d ..."; & cipher.exe "/w:$d" }
    } elseif ($Stats.OnReboot -gt 0) {
        Write-Host 'Free-space wipe skipped: some files delete at reboot. Reboot, run again, then choose the wipe.' -ForegroundColor Yellow
    }

    # ---------------- Verify ----------------
    if (Confirm-Step 'Run a verification scan now (same full scan, no deleting)?') {
        $V = Invoke-FullScan $profiles -Quiet
        $left = Get-TraceCount $V
        if ($left -eq 0) { Write-Host 'VERIFIED: no traces found.' -ForegroundColor Green }
        else {
            Write-Host "$left item(s) still found:" -ForegroundColor Yellow
            foreach ($k in 'Names', 'Lnk', 'Jump', 'Bin', 'Text', 'Prefetch', 'EacLogs', 'Procs', 'Services', 'Tasks', 'Firewall', 'Defender', 'RegKeys', 'RegValues', 'Mru', 'Vdf') {
                if (@($V[$k]).Count) { Write-Host ("  {0,-10} {1}" -f $k, @($V[$k]).Count) }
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
