# DISPOSABLE MACHINES ONLY. Runs the shipped .exe on the real disk and answers Enter to every question: it must finish and delete nothing.
if (-not $env:GITHUB_ACTIONS) { throw 'Only for the GitHub test machine.' }
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dir = "$env:USERPROFILE\AppData\LocalLow\Kefir\ROB RUN"; New-Item -ItemType Directory $dir -Force | Out-Null; Set-Content "$dir\Player.log" 'x'
New-Item 'HKCU:\Software\Kefir\ROB RUN' -Force | Out-Null
$psi = New-Object Diagnostics.ProcessStartInfo "$root\GameCleanup.exe"
$psi.UseShellExecute = $false; $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
$sw = [Diagnostics.Stopwatch]::StartNew()
$p = [Diagnostics.Process]::Start($psi)
$err = $p.StandardError.ReadToEndAsync()
for ($i = 0; $i -lt 200; $i++) { $p.StandardInput.WriteLine('') }; $p.StandardInput.Close()
$out = $p.StandardOutput.ReadToEnd(); $p.WaitForExit()
$out; '--- stderr ---'; $err.Result; "--- exit $($p.ExitCode) after $([int]$sw.Elapsed.TotalSeconds) s ---"
$bad = @()
if ($p.ExitCode -ne 0) { $bad += "exit code $($p.ExitCode)" }
if ($out -notmatch '=== Done ===') { $bad += 'did not finish' }
if ($out -notmatch 'LocalLow\\Kefir\\ROB RUN') { $bad += 'did not find the planted folder' }
if ($out -notmatch 'Deleted: 0 ') { $bad += 'deleted something' }
if ($out -match 'frob_run') { $bad += 'false match: frob_runme' }
if (Test-Path C:\GameCleanupBackup) { $bad += 'left an empty backup folder' }
if ($err.Result.Trim()) { $bad += 'wrote errors' }
if (-not (Test-Path "$dir\Player.log")) { $bad += 'planted file is gone' }
if (-not (Test-Path "$root\GameCleanup.exe")) { $bad += 'exe is gone' }
if (Get-ChildItem $env:TEMP -Filter 'gc_*' -Directory) { $bad += 'left temp files' }
if ($bad) { $bad | ForEach-Object { Write-Host "FAIL $_" }; exit 1 }
'EXE TEST PASSED'
