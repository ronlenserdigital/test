# HWID Checker changelog

## 1.4.1 (December 2026)
1.4.0 was never released; its Cleaner was replaced by this one.
- New Cleaner page for games:
  - Finds games from Steam (library and app manifests), Epic (.item manifests), GOG, and the Windows app list (Ubisoft, EA, Battle.net, Riot, Rockstar and others).
  - Caches, logs and crash files, install folder remains, workshop mods, unfinished downloads and dead shortcuts. Each shows why it matched.
  - Saves, settings and data folders are a separate group and are never selected by default.
  - Leftovers of games already removed from Steam, only when every Steam library could be read.
  - Items move to a backup on the same drive with a manifest. Backups can be restored or deleted.
  - Anti-cheat software and protected system folders are never offered.
- Security fixes:
  - Windows tools are started by full path, so a planted copy next to the app can't run as administrator.
  - Updates are downloaded to, and the startup task runs from, `Program Files\HWID Checker`, which only administrators can change.
  - Locking the app closes open windows such as the BitLocker recovery key.
- Fixes:
  - Changes already announced are remembered separately, so clearing or trimming history doesn't announce them again.
  - Identifiers added by an app update join the existing baseline instead of showing as new hardware.
  - One failed Windows query no longer reports hardware as removed.
  - The TPM key is read every 30 minutes instead of starting PowerShell on every scan.
  - Turning on memory integrity also turns on virtualization-based security, which it needs.
  - Only one copy of the app runs at a time. Settings and history are written safely.

## 1.3.0 (December 2026)
- New Security page:
  - Firmware status: TPM 2.0, Secure Boot and boot mode.
  - Switches for Memory integrity, virtualization-based security, the Hyper-V hypervisor and test signing (bcdedit), all applied after a restart.
  - Windows Firewall switch for each network type (netsh); policy-managed settings show as Locked.
  - BitLocker: status, pause for one restart (manage-bde) and recovery key (WMI, shown only after confirming).
  - Read only: Credential Guard, Smart App Control and DMA protection.
- A restart banner appears when changes are waiting for a restart. Turning a protection off asks you to confirm first.

## 1.2.0 (December 2026)
- Security section on the System page: Boot mode, Secure Boot, TPM 2.0 and TPM version, with green/red status dots.
- "Turn on or off" guide and a "Restart to UEFI settings" button (`shutdown /r /fw`). Windows doesn't allow apps to toggle TPM or Secure Boot directly.
- TPM/Secure Boot changes are compared against the baseline and logged.

## 1.1.1 (December 2026)
- Help & support rewritten in plain language; dashes removed from app text.
- New help answer: How do updates work?

## 1.1.0 (December 2026)
- Automatic updates from the public `hwid-checker-releases` repo via `latest.json`. HWID Checker checks at launch and every 6 hours, downloads in the background, and installs when it next starts. You can also choose "Restart and update".
- Every download is checked against the SHA-256 in `latest.json` and must be a Windows executable. Anything that doesn't match is discarded. If an install fails, the old version is restored.
- Patch notes appear in the update dialog (from `latest.json`) and once after an update ("What's new").
- A title-bar indicator shows when an update is available, downloading or ready.
- New in Settings › General: update status, Check now, and "Download updates automatically".
- Developer attribution added to About and to the file properties.

## 1.0.0 (December 2026)

**Brand**
- Two-tone stacked-layer logo (cyan top layer, blue lower layers) used in the title bar, sign-in screens and About.
- Multi-resolution Windows icon `app.ico` (16–256 px, heavier strokes at small sizes) embedded in the exe; also used for the taskbar and tray.
- Version, build stamp and architecture read from the assembly. Developer/copyright line and support link are empty until provided (`AppInfo.cs`).

**Icons**
- Distinct component icons: BIOS ROM chip, circuit board, CPU, dual-fan GPU, storage, Wi-Fi, widescreen monitor, desktop tower. Used in the sidebar, group headers and changed rows.

**Design system**
- All colours live in `Theme.cs` (dark and light palettes). Accents: primary #2563EB, cyan #38BDF8, success #34D399, changed #FBBF24, new #60A5FA, removed #F87171, unavailable #94A3B8.
- Unchanged rows stay neutral. Status colour is used only for New, Changed and Removed items.

**Sidebar**
- The primary page keeps its filled blue selection. Components, Help and Settings use a navy background with a 3 px blue indicator.
- Hover fades of about 135 ms.
- New Help & support item above Settings.

**Help & support (new)**
- Searchable FAQ with 7 questions.
- Diagnostic summary that excludes identifiers, fingerprints, account and machine names, and file paths.
- Troubleshooting guide.
- About section with release notes.
- Bug and feature rows appear only once a support link is configured.

**Settings**
- Sections: Account & security, General, Monitoring, Appearance, Privacy.
- New options:
  - Launch with Windows (scheduled task) and minimise to tray.
  - Remember window placement.
  - Desktop notifications.
  - Dark, light or system theme; compact density; interface scaling; reduced motion.
  - Mask sensitive identifiers on screen.
  - Clipboard auto-clear.
  - New recovery code.
  - Clear history (asks for confirmation).

**Comparison table**
- Current and Baseline columns always have equal widths.
- Monospace truncation is by character count, so matching values cut at the same character. Both columns reserve the same copy slot.
- Changed characters are highlighted, including a highlighted "…" when the difference is past the cut.
- Draggable column dividers (double-click to reset). Expand all / Collapse all.
- Rows can be selected with Up/Down. Enter opens a details dialog with the full values; Ctrl+C copies the selected value.
- Right-click menus on rows, groups and change-log entries.
- Tooltips show full values; empty states offer actions.
- "Removed" replaces "Missing", and blank values show as "Unavailable".

**Interaction**
- In-app confirmation dialogs replace Windows message boxes, including before overwriting the baseline.
- A "Copied!" bubble appears at the copy button.
- The refresh icon rotates while scanning; the Rescan and Scanning buttons are the same width.
- Keyboard focus rings: Tab, Shift+Tab, Enter and Space.
- Shortcuts:

  | Shortcut | Action |
  | --- | --- |
  | Ctrl+K | Search |
  | F5 | Rescan |
  | Ctrl+C | Copy selected value |
  | Ctrl+E | Export |
  | Ctrl+S | Save baseline |
  | Ctrl+, | Settings |
  | F1 | Help |
  | Esc | Close menu or dialog |

**Engine**
- Collector records WMI errors (class name and error code only) for the diagnostic summary.
- The animation timer runs only while something is moving. Repaints happen only on hover or row changes.
- Hardware collection is unchanged and remains read-only.
