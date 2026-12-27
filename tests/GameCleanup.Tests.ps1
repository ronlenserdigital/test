BeforeAll {
    $script:ScriptPath = if ($env:GC_SCRIPT) { $env:GC_SCRIPT } else { [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../GameCleanup.ps1')) }
    $src = Get-Content -Raw $script:ScriptPath
    $start = $src.IndexOf("& {") + 3
    $end = $src.IndexOf('#region MAIN')
    $defs = $src.Substring($start, $end - $start)
    . ([scriptblock]::Create($defs))

    function New-Tree([string]$root) {
        if (Test-Path $root) { Remove-Item $root -Recurse -Force }
        New-Item -ItemType Directory -Path $root -Force | Out-Null
    }
    function New-File([string]$path, $content = 'x') {
        New-Item -ItemType Directory -Path (Split-Path $path) -Force | Out-Null
        if ($content -is [byte[]]) { [IO.File]::WriteAllBytes($path, $content) } else { [IO.File]::WriteAllText($path, $content) }
    }
    function ConvertFrom-RegText([string[]]$Lines, $Keys, $Values, $Kept) {   # registry listing (reg.exe layout) -> Add-RegHit calls
        $key = $null
        foreach ($line in $Lines) {
            if ($line -match '^HKEY_') {
                $key = $line; $leaf = ($key -split '\\')[-1]
                if ($leaf -match $Pattern -or ($key -match 'UserAssist' -and $leaf -match $RotPattern)) { Add-RegHit $key $null '' $Keys $Values $Kept }
            } elseif ($line -match '^ {4}(.+?) {4}(REG_[A-Z_]+)(?: {4}(.*))?$') {
                $name = $Matches[1]; $data = $Matches[3]; if ($name -eq '(Default)') { $name = '' }
                if ("$name $data" -match $Pattern -or ($key -match 'UserAssist' -and $name -match $RotPattern)) { Add-RegHit $key $name "$data" $Keys $Values $Kept }
            }
        }
    }
    function New-RecycleI([string]$path, [string]$original, [int]$ver = 2) {
        if ($ver -eq 2) {
            $b = [byte[]]::new(28 + ($original.Length + 1) * 2)
            [BitConverter]::GetBytes([long]2).CopyTo($b, 0)
            [BitConverter]::GetBytes([int]($original.Length + 1)).CopyTo($b, 24)
            [Text.Encoding]::Unicode.GetBytes($original).CopyTo($b, 28)
        } else {
            $b = [byte[]]::new(24 + 520)
            [BitConverter]::GetBytes([long]1).CopyTo($b, 0)
            [Text.Encoding]::Unicode.GetBytes($original).CopyTo($b, 24)
        }
        New-File $path $b
    }
    $script:Tmp = Join-Path ([IO.Path]::GetTempPath()) ("gc-tests-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Path $script:Tmp | Out-Null
}
AfterAll { Remove-Item $script:Tmp -Recurse -Force -ErrorAction SilentlyContinue }

Describe 'Script structure' {
    It 'parses with zero errors' {
        $e = $null; $t = $null
        [void][Management.Automation.Language.Parser]::ParseFile($ScriptPath, [ref]$t, [ref]$e)
        $e.Count | Should -Be 0
    }
    It 'is paste-safe: the whole body is one & { } block (nothing runs until the last brace)' {
        $e = $null; $t = $null
        $ast = [Management.Automation.Language.Parser]::ParseFile($ScriptPath, [ref]$t, [ref]$e)
        $ast.EndBlock.Statements.Count | Should -Be 1
        $ast.EndBlock.Statements[0].Extent.Text | Should -Match '^& \{'
    }
    It 'contains no exit (would close a pasted console window)' {
        $e = $null; $t = $null
        $ast = [Management.Automation.Language.Parser]::ParseFile($ScriptPath, [ref]$t, [ref]$e)
        @($ast.FindAll({ $args[0] -is [Management.Automation.Language.ExitStatementAst] }, $true)).Count | Should -Be 0
    }
    It 'contains no Invoke-Expression / iex / downloads' {
        $src = Get-Content -Raw $ScriptPath
        $src | Should -Not -Match '(?i)\bInvoke-Expression\b|\biex\b|DownloadString|Invoke-WebRequest|Net\.WebClient'
    }
    It 'every deletion of files goes through Remove-Tree / Remove-TreeCore (no Remove-Item)' {
        (Get-Content -Raw $ScriptPath) | Should -Not -Match '\bRemove-Item\b'
    }
}

Describe 'Matching pattern' {
    It 'matches <s>' -ForEach @(
        @{ s = 'ROB RUN' }, @{ s = 'RobRun.exe' }, @{ s = 'rob_run' }, @{ s = 'Rob-Run' }, @{ s = 'rob.run' },
        @{ s = 'appmanifest_4262460.acf' }, @{ s = '4262460_header.jpg' }, @{ s = 'UserGameStats_123_4262460.bin' },
        @{ s = 'steam://rungameid/4262460' }, @{ s = 'appmanifest_4917110.acf' }, @{ s = 'ROB  RUN' }, @{ s = 'KefirRobRun' }, @{ s = 'x_robrun' }
    ) { $s -match $Pattern | Should -BeTrue }
    It 'does not match <s>' -ForEach @(
        @{ s = 'Roblox' }, @{ s = 'RobloxPlayerBeta runtime' }, @{ s = '14262460' }, @{ s = '42624601' },
        @{ s = 'rob runner' -replace 'rob runner', 'robert run' }, @{ s = 'Steam App 426246' }, @{ s = 'Kefir' },
        @{ s = 'director_frob_runme.py' }, @{ s = 'probrunner.txt' }
    ) { $s -match $Pattern | Should -BeFalse }
    It 'ROT13 pattern finds UserAssist-encoded game paths' {
        (ConvertTo-Rot13 'C:\Games\ROB RUN\RobRun.exe') -match $RotPattern | Should -BeTrue
        ConvertTo-Rot13 (ConvertTo-Rot13 'Hello ROB RUN 123') | Should -Be 'Hello ROB RUN 123'
    }
}

Describe 'Safety guard' {
    It 'refuses drive roots, protected folders and folders containing this script' {
        $SelfPaths = @("$Tmp/rob run tools/GameCleanup.ps1")
        [void]$Protected.Add("$Tmp/protected")
        Test-SafeTarget 'C:\' | Should -BeFalse
        Test-SafeTarget 'D:' | Should -BeFalse
        Test-SafeTarget "$Tmp/protected" | Should -BeFalse
        Test-SafeTarget "$Tmp/rob run tools" | Should -BeFalse
        Test-SafeTarget "$Tmp/rob run tools/GameCleanup.ps1" | Should -BeFalse
        Test-SafeTarget "$Tmp/ROB RUN" | Should -BeTrue
        Test-SafeTarget '' | Should -BeFalse
    }
}

Describe 'Remove-Tree (delete engine)' {
    BeforeEach { $Stats.Removed = 0; $Stats.Failed = 0; $Stats.Skipped = 0; $SelfPaths = @() }

    It 'deletes a nested tree including read-only and hidden files' {
        $r = Join-Path $Tmp 'del1'; New-Tree $r
        New-File "$r/ROB RUN/a/b/c.txt"; New-File "$r/ROB RUN/.hidden"; New-File "$r/ROB RUN/ro.txt"
        (Get-Item "$r/ROB RUN/ro.txt").Attributes = 'ReadOnly'
        & chmod 444 "$r/ROB RUN/ro.txt"
        Remove-Tree "$r/ROB RUN"
        Test-Path "$r/ROB RUN" | Should -BeFalse
        $Stats.Failed | Should -Be 0
    }
    It 'PEN TEST: never follows a symlink inside the target (victim files survive)' {
        $r = Join-Path $Tmp 'del2'; New-Tree $r
        New-File "$r/victim/important.doc" 'keep me'; New-File "$r/victim/ROB RUN keep.txt" 'keep me too'
        New-File "$r/ROB RUN/save.dat"
        New-Item -ItemType SymbolicLink -Path "$r/ROB RUN/evil-link" -Target "$r/victim" | Out-Null
        Remove-Tree "$r/ROB RUN"
        Test-Path "$r/ROB RUN" | Should -BeFalse
        Get-Content "$r/victim/important.doc" | Should -Be 'keep me'
        Test-Path "$r/victim/ROB RUN keep.txt" | Should -BeTrue
    }
    It 'PEN TEST: a top-level symlink named like the game only removes the link' {
        $r = Join-Path $Tmp 'del3'; New-Tree $r
        New-File "$r/victim/system.ini" 'keep'
        New-Item -ItemType SymbolicLink -Path "$r/ROB RUN" -Target "$r/victim" | Out-Null
        Remove-Tree "$r/ROB RUN"
        Test-Path "$r/ROB RUN" | Should -BeFalse
        Get-Content "$r/victim/system.ini" | Should -Be 'keep'
    }
    It 'removes broken symlinks' {
        $r = Join-Path $Tmp 'del4'; New-Tree $r
        New-Item -ItemType SymbolicLink -Path "$r/ROB RUN.lnk" -Target "$r/does-not-exist" | Out-Null
        Remove-Tree "$r/ROB RUN.lnk"
        @(Get-ChildItem $r -Force).Count | Should -Be 0
    }
    It 'skips protected paths and leaves them untouched' {
        $r = Join-Path $Tmp 'del5'; New-Tree $r
        New-File "$r/prot/file.txt"; [void]$Protected.Add("$r/prot")
        Remove-Tree "$r/prot" 3>$null
        Test-Path "$r/prot/file.txt" | Should -BeTrue
        $Stats.Skipped | Should -Be 1
    }
    It 'does nothing for paths that no longer exist' {
        { Remove-Tree "$Tmp/nope/ROB RUN" } | Should -Not -Throw
        $Stats.Failed | Should -Be 0
    }
    It 'handles wildcard characters in names literally' {
        $r = Join-Path $Tmp 'del6'; New-Tree $r
        New-File "$r/ROB RUN [x]*?.txt" 'a'; New-File "$r/ROB RUN [y].txt" 'b'
        Remove-Tree "$r/ROB RUN [x]*?.txt"
        Test-Path -LiteralPath "$r/ROB RUN [y].txt" | Should -BeTrue
        Test-Path -LiteralPath "$r/ROB RUN [x]*?.txt" | Should -BeFalse
    }
}

Describe 'Content detection' {
    It 'finds ASCII and UTF-16 mentions and returns a readable snippet' {
        $r = Join-Path $Tmp 'c1'; New-Tree $r
        New-File "$r/a.log" 'Launching C:\Games\ROB RUN\RobRun.exe now'
        New-File "$r/u.lnk" ([Text.Encoding]::Unicode.GetBytes("xx C:\SteamLibrary\steamapps\common\ROB RUN\RobRun.exe"))
        $odd = [byte[]](@(0) + [Text.Encoding]::Unicode.GetBytes('..ROB RUN..'))
        New-File "$r/odd.bin" $odd
        New-File "$r/clean.log" 'nothing here 14262460'
        Get-FileMention "$r/a.log" | Should -Match 'ROB RUN'
        Get-FileMention "$r/u.lnk" | Should -Match 'ROB RUN'
        Get-FileMention "$r/odd.bin" | Should -Match 'ROB RUN'
        Get-FileMention "$r/clean.log" | Should -BeNullOrEmpty
    }
    It 'respects the size limit' {
        $r = Join-Path $Tmp 'c2'; New-Tree $r
        New-File "$r/big.log" (('a' * 2000) + ' ROB RUN')
        Get-FileMention "$r/big.log" 1000 | Should -BeNullOrEmpty
        Get-FileMention "$r/big.log" 5000 | Should -Not -BeNullOrEmpty
    }
    It 'decodes Recycle Bin $I files (Win10 v2 and Win7 v1)' {
        $r = Join-Path $Tmp 'c3'; New-Tree $r
        New-RecycleI "$r/`$IAB12CD.txt" 'C:\Games\ROB RUN\notes.txt' 2
        New-RecycleI "$r/`$IZZ99.txt" 'C:\Users\u\Desktop\ROB RUN.url' 1
        Get-RecycleOriginal "$r/`$IAB12CD.txt" | Should -Be 'C:\Games\ROB RUN\notes.txt'
        Get-RecycleOriginal "$r/`$IZZ99.txt" | Should -Be 'C:\Users\u\Desktop\ROB RUN.url'
        $h = @(Get-BinHits @("$r/`$IAB12CD.txt"))
        $h.Count | Should -Be 1
        $h[0].R | Should -BeLike '*$RAB12CD.txt'
    }
    It 'ignores corrupt $I files' {
        $r = Join-Path $Tmp 'c4'; New-Tree $r
        New-File "$r/`$Ibad" ([byte[]](1, 2, 3))
        Get-RecycleOriginal "$r/`$Ibad" | Should -BeNullOrEmpty
    }
}

Describe 'Steam VDF scrubber' {
    BeforeAll {
        $script:LocalConfig = @'
"UserLocalConfigStore"
{
	"Software"
	{
		"Valve"
		{
			"Steam"
			{
				"apps"
				{
					"730"
					{
						"LastPlayed"		"1700000000"
						"Playtime"		"999"
					}
					"4262460"
					{
						"LastPlayed"		"1767000000"
						"Playtime"		"1234"
						"LaunchOptions"		"-window { weird } \"quoted\""
						"cloud"
						{
							"last_sync_state"		"synchronized"
						}
					}
					"4917110"
					{
						"Playtime"		"5"
					}
				}
			}
		}
	}
	"apptickets"
	{
		"4262460"		"AAAABBBB"
		"730"		"CCCC"
	}
}
'@
        $script:LibFolders = @'
"libraryfolders"
{
	"0"
	{
		"path"		"C:\\Program Files (x86)\\Steam"
		"apps"
		{
			"228980"		"123"
			"4262460"		"21474836480"
		}
	}
}
'@
    }
    It 'removes ROB RUN + Playtest blocks and key/values, keeps everything else' {
        $new = Remove-VdfKeys $LocalConfig $AppIds
        $new | Should -Not -BeNullOrEmpty
        $new | Should -Not -Match '4262460|4917110|1234|weird'
        $new | Should -Match '"730"'
        $new | Should -Match '"CCCC"'
        Get-VdfBalance ($new -split '\r?\n') | Should -Be 0
    }
    It 'cleans libraryfolders.vdf app list' {
        $new = Remove-VdfKeys $LibFolders $AppIds
        $new | Should -Not -Match '4262460'
        $new | Should -Match '"228980"'
        $new | Should -Match 'Program Files'
    }
    It 'preserves CRLF line endings' {
        $crlf = $LibFolders -replace '\r?\n', "`r`n"
        $new = Remove-VdfKeys $crlf $AppIds
        $new | Should -Match "`r`n"
        ($new -replace "`r`n", '') | Should -Not -Match "`n"
    }
    It 'returns $null when nothing to change' {
        Remove-VdfKeys "`"a`"`n{`n`t`"730`"`t`t`"1`"`n}" $AppIds | Should -BeNullOrEmpty
    }
    It 'refuses to edit malformed files (unclosed block)' {
        Remove-VdfKeys "`"a`"`n{`n`t`"4262460`"`n`t{`n`t`t`"x`" `"y`"`n" $AppIds | Should -BeNullOrEmpty
    }
    It 'does not touch the id when it is only a value or part of a longer number' {
        $t = "`"a`"`n{`n`t`"appid`"`t`t`"4262460`"`n`t`"14262460`"`t`t`"1`"`n}"
        Remove-VdfKeys $t $AppIds | Should -BeNullOrEmpty
    }
    It 'end-to-end: finds and rewrites files under a mock Steam folder, keeps BOM, skips binary VDF' {
        $s = Join-Path $Tmp 'steam'; New-Tree $s
        New-File ([IO.Path]::Combine($s, 'userdata', '123', 'config', 'localconfig.vdf')) $LocalConfig
        $bom = [byte[]](@(0xEF, 0xBB, 0xBF) + [Text.Encoding]::UTF8.GetBytes($LibFolders))
        New-File ([IO.Path]::Combine($s, 'steamapps', 'libraryfolders.vdf')) $bom
        New-File ([IO.Path]::Combine($s, 'config', 'config.vdf')) "`"InstallConfigStore`"`n{`n}"
        New-File ([IO.Path]::Combine($s, 'userdata', '123', 'config', 'shortcuts.vdf')) ([byte[]](@(0, 1, 2) + [Text.Encoding]::ASCII.GetBytes('"4262460"')))
        $c = @(Get-VdfCandidates @($s) @($s))
        $c.Count | Should -Be 2
        foreach ($x in $c) { Write-VdfCandidate $x }
        $lf = [IO.File]::ReadAllBytes([IO.Path]::Combine($s, 'steamapps', 'libraryfolders.vdf'))
        $lf[0..2] | Should -Be @(0xEF, 0xBB, 0xBF)
        @(Get-VdfCandidates @($s) @($s)).Count | Should -Be 0
    }
}

Describe 'Registry output parser (reg.exe query format)' {
    It 'classifies keys/values, promotes, skips dangerous ones and de-duplicates' {
        $lines = @(
            'HKEY_USERS\S-1-5-21-1\Software\Kefir\ROB RUN'
            '    Screenmanager Resolution Width_h182942802    REG_DWORD    0x780'
            ''
            'HKEY_USERS\S-1-5-21-1\Software\Kefir\ROB RUN\sub'
            '    x    REG_SZ    ROB RUN'
            'HKEY_USERS\S-1-5-21-1\Software\Valve\Steam\Apps\4262460'
            'HKEY_USERS\S-1-5-21-1\Software\Valve\Steam\Apps\730'
            '    Name    REG_SZ    ROB RUN'
            'HKEY_USERS\S-1-5-21-1\Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD}\Count'
            ('    ' + (ConvertTo-Rot13 'C:\Games\ROB RUN\RobRun.exe') + '    REG_BINARY    00000000')
            '    HRZR_PGYFRFFVBA    REG_BINARY    00000000'
            'HKEY_USERS\S-1-5-21-1\System\GameConfigStore\Children\0a1b2c3d'
            '    MatchedExeFullPath    REG_SZ    C:\Games\ROB RUN\RobRun.exe'
            'HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 4262460'
            'HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OtherTool'
            '    DisplayName    REG_SZ    ROB RUN Stats Overlay'
            '    Comments    REG_SZ    Overlay for ROB RUN'
            'HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{1234}'
            '    Publisher    REG_SZ    mentions ROB RUN'
            '    DisplayName    REG_SZ    ROB RUN'
            'HKEY_USERS\S-1-5-21-1\Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore\abc_0'
            '    (Default)    REG_SZ    {2}.\\?\hdaudio|\Device\HarddiskVolume3\Steam\steamapps\common\ROB RUN\RobRun.exe%b{0}'
            'HKEY_USERS\S-1-5-21-1_Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache'
            '    C:\Games\ROB RUN\RobRun.exe.FriendlyAppName    REG_SZ    ROB RUN'
            '    C:\Windows\notepad.exe.FriendlyAppName    REG_SZ    Notepad'
            'HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager'
            '    PendingFileRenameOperations    REG_MULTI_SZ    \??\C:\Games\ROB RUN\x.dll\0\0'
            'HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree\ROB RUN Updater'
            'HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules'
            '    TCP Query User{ABC}    REG_SZ    v2.31|App=C:\Games\ROB RUN\RobRun.exe|'
            'HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\bam\State\UserSettings\S-1-5-21-1'
            '    \Device\HarddiskVolume3\Games\ROB RUN\RobRun.exe    REG_BINARY    0011'
            'HKEY_USERS\S-1-5-21-1\Software\Foo'
            '    (Default)    REG_SZ    rob run'
            '    size    REG_DWORD    14262460'
            'End of search: 9 match(es) found.'
        )
        $keys = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase); $kept = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
        $vals = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
        ConvertFrom-RegText $lines $keys $vals $kept
        $topObj = @(Get-TopKeys $keys); $top = @($topObj.Key)
        $orph = @(Get-OrphanValues @($vals.Values) $topObj)

        $top | Should -Contain 'HKEY_USERS\S-1-5-21-1\Software\Kefir\ROB RUN'
        $top | Should -Not -Contain 'HKEY_USERS\S-1-5-21-1\Software\Kefir\ROB RUN\sub'      # covered by parent
        $top | Should -Contain 'HKEY_USERS\S-1-5-21-1\Software\Valve\Steam\Apps\4262460'
        $top | Should -Contain 'HKEY_USERS\S-1-5-21-1\Software\Valve\Steam\Apps\730'       # Steam Apps entry named ROB RUN -> whole key
        $top | Should -Contain 'HKEY_USERS\S-1-5-21-1\System\GameConfigStore\Children\0a1b2c3d'
        $top | Should -Contain 'HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 4262460'
        ($top -join "`n") | Should -Not -Match 'TaskCache'
        # FIX 1: another program's uninstall entry is never offered; the game's own one is
        $top | Should -Not -Contain 'HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OtherTool'
        $orph.Key | Should -Not -Contain 'HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OtherTool'
        $kept.ContainsKey('HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\OtherTool') | Should -BeTrue
        $top | Should -Contain 'HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{1234}'
        # FIX 2: the volume-mixer entry goes as a whole key
        $top | Should -Contain 'HKEY_USERS\S-1-5-21-1\Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore\abc_0'
        @($topObj | Where-Object { -not $_.Reason.Sure }).Count | Should -Be 0

        $labels = $orph.Label -join "`n"
        $labels | Should -Match 'UserAssist.*C:\\Games\\ROB RUN\\RobRun.exe'
        $labels | Should -Match 'MuiCache -> C:\\Games\\ROB RUN\\RobRun.exe.FriendlyAppName'
        $labels | Should -Match 'bam'
        $labels | Should -Match 'Foo -> \(Default\)'
        $labels | Should -Not -Match 'notepad|PendingFileRename|FirewallRules|HRZR_PGYFRFFVBA|size'
        ($orph | Where-Object { $_.Key -like '*\Foo' }).Name | Should -Be ''
    }
}

Describe 'File system scan (mock disk)' {
    BeforeAll {
        $script:D = Join-Path $Tmp 'disk'; New-Tree $D
        $u = "$D/Users/u"
        New-File "$u/AppData/LocalLow/Kefir/ROB RUN/player_prefs/prefs.dat"
        New-File "$u/AppData/LocalLow/Kefir/ROB RUN/Player.log" 'log'
        New-File "$u/AppData/LocalLow/Kefir/ROB RUN/com.unity.addressables/catalog.json"
        New-File "$u/AppData/Local/Temp/Kefir/ROB RUN/Crashes/crash.dmp"
        New-File "$u/AppData/Local/CrashDumps/RobRun.exe.4412.dmp"
        New-File "$u/AppData/Roaming/SomeTool/session.log" 'started C:\Games\ROB RUN\RobRun.exe'
        New-File "$u/AppData/Roaming/SomeTool/clean.log" 'nothing'
        New-File "$u/AppData/Local/Google/Chrome/User Data/Default/ext.json" 'ROB RUN'
        New-File "$u/AppData/Roaming/Microsoft/Windows/Recent/AutomaticDestinations/abc.automaticDestinations-ms" ([Text.Encoding]::Unicode.GetBytes('..ROB RUN..'))
        New-File "$u/AppData/Roaming/Microsoft/Windows/Recent/AutomaticDestinations/def.automaticDestinations-ms" ([Text.Encoding]::Unicode.GetBytes('..notepad..'))
        New-File "$u/Desktop/Play.url" "[InternetShortcut]`nURL=steam://rungameid/4262460"
        New-File "$u/Desktop/Other.url" "[InternetShortcut]`nURL=steam://rungameid/14262460"
        New-File "$u/Desktop/keep.txt" 'mentions ROB RUN but outside AppData'
        New-File "$u/Videos/Captures/ROB RUN 2026-12-01.mp4"
        New-File "$u/Documents/unrelated.docx"
        New-File "$D/Steam/steamapps/appmanifest_4262460.acf"
        New-File "$D/Steam/steamapps/appmanifest_730.acf"
        New-File "$D/Steam/steamapps/common/ROB RUN/RobRun.exe"
        New-File "$D/Steam/steamapps/common/ROB RUN/UnityCrashHandler64.exe"
        New-File "$D/Steam/steamapps/common/ROB RUN/EasyAntiCheat/start_protected_game.exe"
        New-File "$D/Steam/steamapps/common/Counter-Strike/csgo.exe"
        New-File "$D/Steam/steamapps/shadercache/4262460/fozpipelinesv6/x.foz"
        New-File "$D/Steam/userdata/123/4262460/remote/settings/a.dat"
        New-File "$D/Steam/userdata/123/760/remote/4262460/screenshots/1.jpg"
        New-File "$D/Steam/appcache/librarycache/4262460_header.jpg"
        New-File "$D/Steam/appcache/stats/UserGameStats_123_4262460.bin"
        New-RecycleI "$D/`$Recycle.Bin/S-1-5-21-1/`$IQ1W2E3.txt" 'C:\Games\ROB RUN\notes.txt'
        New-File "$D/`$Recycle.Bin/S-1-5-21-1/`$RQ1W2E3.txt" 'old notes'
        New-RecycleI "$D/`$Recycle.Bin/S-1-5-21-1/`$IKEEP1.txt" 'C:\Users\u\Documents\taxes.txt'
        New-File "$D/`$Recycle.Bin/S-1-5-21-1/`$RKEEP1.txt" 'taxes'
        New-File "$D/Windows/Prefetch/ROBRUN.EXE-1A2B3C4D.pf"
        New-File "$D/Windows/Prefetch/START_PROTECTED_GAME.EXE-99887766.pf"
        New-File "$D/Windows/Prefetch/UNITYCRASHHANDLER64.EXE-11111111.pf"
        New-File "$D/Windows/Prefetch/NOTEPAD.EXE-22222222.pf"
        New-File "$D/ProgramData/Microsoft/Windows/WER/ReportArchive/AppCrash_RobRun.exe_abc/Report.wer"
        New-File "$Tmp/outside/ROB RUN secret.txt" 'must never be found via link'
        New-Item -ItemType SymbolicLink -Path "$D/link-to-outside" -Target "$Tmp/outside" | Out-Null
        New-Item -ItemType SymbolicLink -Path "$D/Users/loop" -Target "$D" | Out-Null
        New-File "$D/Tools/rob run cleaner/GameCleanup.ps1" '# self'

        $SelfPaths = @("$D/Tools/rob run cleaner/GameCleanup.ps1")
        $script:zones = @("$u/AppData/", "$D/ProgramData/")
        $script:scan = Invoke-FileScan -Roots @($D) -TextZones $zones -SkipDirs @("$D/Windows/WinSxS") -Quiet
    }
    It 'finds every game-named file/folder at the top-most level only' {
        $n = $scan.Names | ForEach-Object { $_.Substring($D.Length) }
        $expected = @(
            '/Users/u/AppData/LocalLow/Kefir/ROB RUN', '/Users/u/AppData/Local/Temp/Kefir/ROB RUN',
            '/Users/u/AppData/Local/CrashDumps/RobRun.exe.4412.dmp', '/Users/u/Videos/Captures/ROB RUN 2026-12-01.mp4',
            '/Steam/steamapps/appmanifest_4262460.acf', '/Steam/steamapps/common/ROB RUN',
            '/Steam/steamapps/shadercache/4262460', '/Steam/userdata/123/4262460', '/Steam/userdata/123/760/remote/4262460',
            '/Steam/appcache/librarycache/4262460_header.jpg', '/Steam/appcache/stats/UserGameStats_123_4262460.bin',
            '/Windows/Prefetch/ROBRUN.EXE-1A2B3C4D.pf', '/ProgramData/Microsoft/Windows/WER/ReportArchive/AppCrash_RobRun.exe_abc')
        foreach ($e in $expected) { $n | Should -Contain $e }
        $n.Count | Should -Be $expected.Count
    }
    It 'PEN TEST: never enters symlinks (no outside files, no infinite loop)' {
        ($scan.Names -join "`n") | Should -Not -Match 'secret'
    }
    It 'never lists this script or the folder it sits in' {
        ($scan.Names -join "`n") | Should -Not -Match 'cleaner'
    }
    It 'finds content-based traces: shortcut, jump list, log, Recycle Bin' {
        @(Get-ContentHits $scan.Lnk).Path | Should -Be @("$D/Users/u/Desktop/Play.url")
        @(Get-ContentHits $scan.Jump).Path | Should -Be @("$D/Users/u/AppData/Roaming/Microsoft/Windows/Recent/AutomaticDestinations/abc.automaticDestinations-ms")
        @(Get-ContentHits $scan.Text).Path | Should -Be @("$D/Users/u/AppData/Roaming/SomeTool/session.log")
        $b = @(Get-BinHits $scan.Bin)
        $b.Count | Should -Be 1
        $b[0].Original | Should -Be 'C:\Games\ROB RUN\notes.txt'
    }
    It 'Prefetch: flags the EAC launcher as doubtful, ignores generic Unity crash handler and others' {
        $p = @(Get-ExeFileHits "$D/Windows" @() "$D/ProgramData")
        @($p | ForEach-Object { [IO.Path]::GetFileName($_.Path) }) | Should -Be @('START_PROTECTED_GAME.EXE-99887766.pf')
        $p[0].Reason.Sure | Should -BeFalse
    }
    It 'END-TO-END: delete everything found, re-scan = zero traces, unrelated files intact' {
        foreach ($p in $scan.Names) { Remove-Tree $p }
        foreach ($h in @(Get-ContentHits $scan.Lnk) + @(Get-ContentHits $scan.Jump) + @(Get-ContentHits $scan.Text)) { Remove-Tree $h.Path }
        foreach ($b in @(Get-BinHits $scan.Bin)) { Remove-Tree $b.R; Remove-Tree $b.I }
        foreach ($p in @(Get-ExeFileHits "$D/Windows" @() "$D/ProgramData")) { Remove-Tree $p.Path }

        $again = Invoke-FileScan -Roots @($D) -TextZones $zones -SkipDirs @() -Quiet
        @($again.Names).Count | Should -Be 0
        @(Get-ContentHits $again.Lnk).Count | Should -Be 0
        @(Get-ContentHits $again.Jump).Count | Should -Be 0
        @(Get-ContentHits $again.Text).Count | Should -Be 0
        @(Get-BinHits $again.Bin).Count | Should -Be 0

        foreach ($keep in "$Tmp/outside/ROB RUN secret.txt", "$D/link-to-outside", "$D/Users/u/Documents/unrelated.docx", "$D/Steam/steamapps/appmanifest_730.acf",
                          "$D/Steam/steamapps/common/Counter-Strike/csgo.exe", "$D/`$Recycle.Bin/S-1-5-21-1/`$RKEEP1.txt",
                          "$D/Windows/Prefetch/NOTEPAD.EXE-22222222.pf", "$D/Windows/Prefetch/UNITYCRASHHANDLER64.EXE-11111111.pf",
                          "$D/Users/u/Desktop/Other.url", "$D/Users/u/AppData/Roaming/SomeTool/clean.log",
                          "$D/Tools/rob run cleaner/GameCleanup.ps1", "$D/Users/u/AppData/LocalLow/Kefir") {
            Test-Path -LiteralPath $keep | Should -BeTrue -Because $keep
        }
        $Stats.Failed | Should -Be 0
    }
}

Describe 'Review prompt' {
    BeforeEach { $script:done = New-Object System.Collections.Generic.List[string] }
    It 'Enter = skip deletes nothing' {
        Mock Read-Host { '' }
        Invoke-Review 'T' @('a', 'b') { param($x) $x } { param($x) $done.Add($x) } 6>$null
        $done.Count | Should -Be 0
    }
    It 'ALL deletes everything' {
        Mock Read-Host { 'ALL' }
        Invoke-Review 'T' @('a', 'b') { param($x) $x } { param($x) $done.Add($x) } 6>$null
        $done | Should -Be @('a', 'b')
    }
    It 'PICK deletes only YES answers; lowercase yes also accepted, anything else skips' {
        $script:answers = [System.Collections.Generic.Queue[string]]::new([string[]]@('PICK', 'YES', 'no', 'yes'))
        Mock Read-Host { $answers.Dequeue() }
        Invoke-Review 'T' @('a', 'b', 'c') { param($x) $x } { param($x) $done.Add($x) } 6>$null
        $done | Should -Be @('a', 'c')
    }
    It 'empty list never prompts' {
        Mock Read-Host { throw 'should not prompt' }
        { Invoke-Review 'T' @() { param($x) $x } { param($x) } } | Should -Not -Throw
    }
}

Describe 'Variable names' {
    It 'no function or block uses two spellings of one variable ($S and $s are the same in PowerShell)' {
        $e = $null; $tk = $null
        $ast = [Management.Automation.Language.Parser]::ParseFile($ScriptPath, [ref]$tk, [ref]$e)
        $isScope = { param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -or $n -is [Management.Automation.Language.ScriptBlockExpressionAst] }
        $scopeOf = { param($n) $q = $n.Parent; while ($q -and $q -isnot [Management.Automation.Language.FunctionDefinitionAst]) { $q = $q.Parent }; if ($q) { $q.Name } else { 'MAIN' } }
        $bad = $ast.FindAll({ $args[0] -is [Management.Automation.Language.VariableExpressionAst] }, $true) |
            Where-Object { $_.VariablePath.UserPath -notmatch '^(true|false|null|_|env:.*|matches|args|pid|error)$' } |
            Group-Object { "$(& $scopeOf $_)|$($_.VariablePath.UserPath.ToLowerInvariant())" } |
            Where-Object { @($_.Group.VariablePath.UserPath | Sort-Object -Unique -CaseSensitive).Count -gt 1 }
        ($bad.Name -join ', ') | Should -BeNullOrEmpty
    }
}

Describe 'Why did it match' {
    It 'sure: <s>' -ForEach @(
        @{ s = 'D:\Steam\steamapps\common\ROB RUN' }, @{ s = 'C:\Users\u\AppData\LocalLow\Kefir\ROB RUN' },
        @{ s = 'C:\Steam\steamapps\appmanifest_4262460.acf' }, @{ s = 'C:\Steam\userdata\12\760\remote\4262460' },
        @{ s = 'C:\Steam\appcache\stats\UserGameStats_123_4262460.bin' }, @{ s = 'C:\Windows\Prefetch\ROBRUN.EXE-1A2B3C4D.pf' },
        @{ s = 'C:\Users\u\AppData\Local\CrashDumps\RobRun.exe.4412.dmp' }, @{ s = 'C:\Users\u\Desktop\ROB RUN.url' },
        @{ s = 'HKEY_USERS\S-1\Software\Valve\Steam\Apps\4262460' }, @{ s = 'HKEY_LOCAL_MACHINE\SOFTWARE\X\Uninstall\Steam App 4262460' }
    ) { (Get-MatchReason $s).Sure | Should -BeTrue }
    It 'doubtful: <s>' -ForEach @(
        @{ s = 'C:\Tools\ROB RUN Stats Overlay' }, @{ s = 'C:\Users\u\Videos\ROB RUN\clip.mp4' }, @{ s = 'C:\Users\u\Desktop\ROB RUN' },
        @{ s = 'C:\data\invoice_4262460.pdf' }, @{ s = 'C:\x\probrunner.txt' }, @{ s = 'C:\Users\u\Videos\ROB RUN 2026-12-01.mp4' }
    ) { (Get-MatchReason $s).Sure | Should -BeFalse }
}

Describe 'Remember the game before uninstalling' {
    BeforeAll {
        $script:Lib = Join-Path $Tmp 'lib'
        New-File "$Lib/steamapps/appmanifest_4262460.acf" "`"AppState`"`n{`n`t`"installdir`"`t`t`"CrimeCity`"`n}"
        New-File "$Lib/steamapps/common/CrimeCity/Crime.exe"; New-File "$Lib/steamapps/common/CrimeCity/EAC/start_protected_game.exe"
        New-File "$Lib/steamapps/common/CrimeCity/UnityCrashHandler64.exe"
        New-File "$Lib/steamapps/common/OtherGame/other.exe"; New-File "$Lib/steamapps/appmanifest_730.acf" "`"installdir`" `"OtherGame`""
    }
    It 'reads the folder and .exe names from Steam even if the folder is named differently' {
        $f = Get-GameFingerprint @($Lib)
        @($f.Dirs | ForEach-Object { [IO.Path]::GetFileName($_) }) | Should -Be @('CrimeCity')
        ($f.Exes | Sort-Object) -join ',' | Should -Be 'Crime.exe,start_protected_game.exe'
    }
    It 'PEN TEST: refuses path tricks and folders shared with another game' {
        $x = Join-Path $Tmp 'lib2'
        New-File "$x/steamapps/common/keep.txt"
        foreach ($evil in '..', '.', '..\..\Windows', '../../etc', '') {
            New-File "$x/steamapps/appmanifest_4262460.acf" "`"installdir`" `"$evil`""
            @((Get-GameFingerprint @($x)).Dirs).Count | Should -Be 0 -Because "'$evil'"
        }
        New-File "$x/steamapps/appmanifest_4262460.acf" '"installdir" "Shared"'; New-File "$x/steamapps/appmanifest_730.acf" '"installdir" "Shared"'
        @((Get-GameFingerprint @($x)).Dirs).Count | Should -Be 0
    }
    It 'uses the remembered .exe names for Windows diagnostic entries' {
        $n = 'Crime_RASAPI32', 'Crime_RASMANCS', 'chrome_RASAPI32', 'start_protected_game_RASAPI32', 'Crimes_RASAPI32'
        @(Select-ExeEntries $n @('Crime.exe', 'start_protected_game.exe') 'Tracing').Name | Should -Be @('Crime_RASAPI32', 'Crime_RASMANCS', 'start_protected_game_RASAPI32')
        @(Select-ExeEntries @('Crime.exe', 'Crimes.exe') @('Crime.exe') 'Exact').Name | Should -Be @('Crime.exe')
        @(Select-ExeEntries @('AppCrash_Crime.exe_ab12', 'Crime.exe.44.dmp', 'AppCrash_other.exe_1') @('Crime.exe') 'Crash').Count | Should -Be 2
        @(Select-ExeEntries @('Crime_RASAPI32') @('Crime.exe') 'Tracing')[0].Reason.Sure | Should -BeFalse
    }
}

Describe 'Safety backup and undo' {
    BeforeEach {
        $script:Bk = Join-Path $Tmp ('bk' + [guid]::NewGuid().ToString('N').Substring(0, 6)); $script:Orig = "$Bk-orig"
        $Cfg.BackupBase = $Bk; $Cfg.BackupId = 'run1'; $Cfg.BackupN = 0; $Cfg.Pending.Clear(); $Stats.Failed = 0
        New-File "$Orig/Kefir/ROB RUN/a/save.dat" 'my save'; New-File "$Orig/Kefir/ROB RUN/ro.txt" 'ro'; New-File "$Orig/one ROB RUN.log" 'log'
    }
    AfterEach { $Cfg.BackupBase = $null; $Cfg.BackupId = $null }
    It 'UNDO puts files back exactly, then removes the empty backup' {
        Remove-Tree "$Orig/Kefir/ROB RUN"; Remove-Tree "$Orig/one ROB RUN.log"; Remove-Tree "$Orig/Kefir"
        @(Get-ChildItem $Orig -Force).Count | Should -Be 0
        $u = Restore-Backup @($Bk)
        $u.Failed | Should -Be 0
        Get-Content "$Orig/Kefir/ROB RUN/a/save.dat" | Should -Be 'my save'
        Get-Content "$Orig/one ROB RUN.log" | Should -Be 'log'
        Test-Path $Bk | Should -BeFalse
    }
    It 'UNDO never overwrites something new, and keeps that item in the backup' {
        Remove-Tree "$Orig/one ROB RUN.log"; New-File "$Orig/one ROB RUN.log" 'NEW'
        (Restore-Backup @($Bk) 3>$null).Failed | Should -Be 1
        Get-Content "$Orig/one ROB RUN.log" | Should -Be 'NEW'
        Get-Content "$Bk/run1/f00001" | Should -Be 'log'
    }
    It 'PEN TEST: links are moved as links, and UNDO refuses to write through a link' {
        New-File "$Orig/victim/x.txt" 'keep'
        New-Item -ItemType SymbolicLink -Path "$Orig/ROB RUN" -Target "$Orig/victim" | Out-Null
        Remove-Tree "$Orig/ROB RUN"
        Get-Content "$Orig/victim/x.txt" | Should -Be 'keep'
        Remove-Tree "$Orig/Kefir/ROB RUN"; Remove-Item "$Orig/Kefir" -Recurse
        New-Item -ItemType SymbolicLink -Path "$Orig/Kefir" -Target "$Orig/victim" | Out-Null
        [void](Restore-Backup @($Bk) 3>$null)
        Test-Path "$Orig/victim/ROB RUN" | Should -BeFalse
    }
    It 'DELETE-BACKUP leaves nothing behind' {
        Remove-Tree "$Orig/Kefir/ROB RUN"
        Clear-Backup @($Bk)
        Test-Path $Bk | Should -BeFalse
    }
    It 'the backup folder itself is not reported by the scan' {
        Remove-Tree "$Orig/one ROB RUN.log"
        @((Invoke-FileScan -Roots @($Bk) -SkipDirs @($Bk) -Quiet).Names).Count | Should -Be 0
    }
    It 'Steam config files are copied first and can be restored' {
        New-File "$Orig/c.vdf" 'old'
        Write-VdfCandidate ([pscustomobject]@{ Path = "$Orig/c.vdf"; NewText = 'new'; Bom = $false }) 6>$null
        Get-Content "$Orig/c.vdf" | Should -Be 'new'
        [void](Restore-Backup @($Bk)); Get-Content "$Orig/c.vdf" | Should -Be 'old'
    }
    It 'writes correct .reg lines for every value type' {
        ConvertTo-RegLine 'a\b"c' 'String' 'Hi' | Should -Be '"a\\b\"c"=hex(1):48,00,69,00,00,00'
        ConvertTo-RegLine '' 'DWord' -1 | Should -Be '@=dword:ffffffff'
        ConvertTo-RegLine 'q' 'QWord' 1 | Should -Be '"q"=hex(b):01,00,00,00,00,00,00,00'
        ConvertTo-RegLine 'm' 'MultiString' @('A', 'B') | Should -Be '"m"=hex(7):41,00,00,00,42,00,00,00,00,00'
        ConvertTo-RegLine 'b' 'Binary' ([byte[]](1, 255)) | Should -Be '"b"=hex:01,ff'
        { ConvertTo-RegLine 'x' 'Weird' 1 } | Should -Throw
    }
}

Describe 'Doubtful items get their own list' {
    It 'answering ALL on the sure list never deletes a doubtful item' {
        $script:done = New-Object System.Collections.Generic.List[string]
        $script:answers = [System.Collections.Generic.Queue[string]]::new([string[]]@('ALL', ''))
        Mock Read-Host { $answers.Dequeue() }
        $items = @([pscustomobject]@{ Path = 'sure'; Reason = [pscustomobject]@{ Sure = $true; Why = 'x' } }, [pscustomobject]@{ Path = 'maybe'; Reason = [pscustomobject]@{ Sure = $false; Why = 'y' } })
        $out = Invoke-Review 'T' $items { param($x) $x.Path } { param($x) $done.Add($x.Path) } 6>&1 | Out-String
        $done | Should -Be @('sure')
        $out | Should -Match 'why: x'; $out | Should -Match 'CHECK THESE'
    }
}
