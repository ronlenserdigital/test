# Revo Uninstaller: how it works, and what our cleaner should copy

Researched 27 Dec 2026. Current versions: Pro 5.5.6 (1 Dec 2026), Free 2.7.x.

**Method.** Revo's licence forbids reverse engineering, decompiling and disassembling, so none of its programs were opened.
This comes from its manual, website, shipped licence and interface text, user reports, one hands-on test, and the source code of
Bulk Crap Uninstaller (BCU), an open-source tool that does the same job.

Labels: **[Official]** Revo says so. **[Tested]** someone measured it. **[User]** forum report. **[Inferred]** our reading, not confirmed.

## 1. The process

[Official] Analyze -> restore point + full registry backup -> run the program's own uninstaller -> scan -> user reviews -> delete -> summary.

- It analyzes the program **before** removing it.
- If the built-in uninstaller fails, it goes straight to the scan.
- Locked files are deleted at the next restart. An interrupted uninstall can resume.

## 2. Two ways it finds leftovers

| | Trace log | Scan |
|---|---|---|
| How | Records changes while a program installs | Searches after removal, using name and install path |
| Source | Your own logs, or Revo's online database (67,360 logs, 12,616 programs) | Built-in scanner |
| Accuracy | Best. Revo claims 100% clean | Can miss items or list other programs' items |

ROB RUN and Kefir are **not** in the online list. Steam and Unity (the editor) are.

## 3. Scan modes

| Mode | [Official] | [Tested] Opera GX, one PC, Free 2.7.2 |
|---|---|---|
| Safe | Items safe to delete. Fastest | 835 of 897 files left |
| Moderate | + the most common places. Recommended | 0 files left |
| Advanced | + deep scan. Pro can include all Windows accounts | 0 files left |

Same test: every mode missed 3 Opera registry keys and 49 Epic log files. Even Revo does not get everything.

## 4. How it decides what is safe

- [Official] **Bold** = created by the program, can be deleted. **Plain** = shown for context only, never deleted. **Red** = on the exclude list.
- [Official] It hides items it thinks could harm Windows, so it knowingly misses some.
- [Official] Forced Uninstall needs the exact name. A partial name ("Office") causes false matches.
- [Official] It warns when two programs share an install folder, because it finds leftovers from both.
- Exact matching rules are not published.

### How BCU scores a match (from its source)

| Evidence | Points |
|---|---|
| It is the program's uninstall key | +20 |
| Direct link (path or .exe), or publisher matches | +4 |
| Exact name | +2 |
| Loose name match, or used by a similarly named app | -2 |
| Publisher still has other programs installed | -4 |
| Folder still used by another program | -7 |

Below 0 = bad, 0-1 = questionable, 2-4 = good, 5+ = very good. Names of 4 letters or fewer are never matched by name.

## 5. Known problems

- **Can wipe other Steam games.** [User, 2017] Uninstalling one game removed them all. Version and mode not stated; the only readable
  first-hand report. [Inferred] Fits the shared-folder weakness in section 4.
- **False positives in Advanced.** [Official + User]
- **Driver flaw, CVE-2026-12193.** `RevoDetector.sys` in versions 2.5.x-2.6.x lets a local user attack the Windows kernel. Exploit code is
  public. Fixed in 2.7.0. Those numbers match the Free edition [Inferred]. No vendor advisory found.
- **Leaves its own copies.** [Official] By default files go to the Recycle Bin and registry items to a backup folder, plus a restore point
  and an uninstall history. Bad for "no trace" unless cleared afterwards.

## 6. Our cleaner compared

**Already equal or better:** name + app ID search on every fixed drive, all user accounts, never follows links, delete at reboot, Steam config
files, Easy Anti-Cheat, Explorer history, built-in verification scan. It matches by name and never by "same folder as", so it avoids
Revo's Steam problem.

**Problems found in ours.** All six are fixed as of 27 Dec 2026 and tested on Windows (`tests/`):

| # | Problem | Fix |
|---|---|---|
| 1 | **Bug:** another program's uninstall entry is offered for deletion if it merely mentions ROB RUN (e.g. a stats tool) | Only take the whole entry when its name, ID or install path is ROB RUN's |
| 2 | Volume-mixer entry: removes the value, leaves an empty key | Remove the whole key |
| 3 | **No undo.** Everything is deleted permanently | Offer a restore point + registry backup first, and a "delete the backup" step at the end |
| 4 | It tells you to uninstall first, which destroys the .exe names and install path it could have used | Scan first, remember them, then uninstall |
| 5 | Lists do not say why an item matched | Show the reason and a confidence level; list weak matches separately |
| 6 | Network-tracing and memory-diagnostic entries are only found when the .exe is named after the game | Search by the remembered .exe names |

## 7. Limits

- 479 official pages were downloaded; 330 are translated copies. Of the 149 English pages, the manual, how-to, options, FAQ,
  command-line and history pages were read. General Windows blog posts were not.
- Blocked and not read: Tom's Hardware, ElevenForum, TenForums, EightForums, Softpedia. Searches found no Reddit threads.
- The scan test is one person, one PC, three programs.

## Sources

- [Pro 5 manual (PDF)](https://www.revouninstaller.com/wp-content/themes/revo/files/RevoUninstallerProUserManual.pdf),
  [online manual](https://www.revouninstaller.com/online-manual/uninstaller/),
  [version history](https://www.revouninstaller.com/revo-uninstaller-pro-full-version-history/),
  [how-to](https://www.revouninstaller.com/how-to/uninstall-a-program-with-revo-uninstaller-pro/)
- Licence and interface text: `LicenseAgreement.txt` and `english.ini` in the official Free portable download
- [Scan mode test](https://techonramen.com/how-to-use-revo-uninstaller/), [failure test](https://techonramen.com/revo-uninstaller-not-working/)
- [Steam thread](https://steamcommunity.com/discussions/forum/1/1471967615876634185/), [MalwareTips thread](https://malwaretips.com/threads/which-free-uninstaller-iobit-vs-geek-vs-revo.90679/page-13)
- [CVE-2026-12193](https://app.opencve.io/cve/CVE-2026-12193)
- [Bulk Crap Uninstaller source](https://github.com/Klocman/bulk-crap-uninstaller) (commit 30da609)
