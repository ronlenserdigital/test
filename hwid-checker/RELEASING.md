# Publishing an update

HWID Checker updates itself from the **latest release** of the public GitHub repo set in `AppInfo.UpdateRepo` (`ronlenserdigital/hwid-checker`).

## One-time setup
1. Create a **public** GitHub repository named `hwid-checker` under the `ronlenserdigital` account. It can stay empty; only Releases are used.

## Every release
1. Raise `<Version>` and `<FileVersion>` in `HwidChecker.csproj` and add the notes to `AppInfo.ReleaseNotes` and `CHANGELOG.md`.
2. Build: `dotnet publish -c Release -o out`
3. Create the checksum file next to the exe:
   - PowerShell: `(Get-FileHash out\HWIDChecker.exe -Algorithm SHA256).Hash.ToLower() | Set-Content out\HWIDChecker.exe.sha256 -NoNewline`
4. On GitHub, open the repo, then Releases › Draft a new release.
   - Tag: `v1.2.0`. It must be higher than the installed version.
   - Title: `HWID Checker 1.2.0`
   - Description: the patch notes in Markdown. Users see these in the update dialog.
   - Attach **exactly** `HWIDChecker.exe` and `HWIDChecker.exe.sha256`.
5. Click Publish. Running copies find the release within 6 hours, or straight away with Settings › General › Check now.

If a release has no checksum file, or the checksum doesn't match the exe, apps refuse to install it.
