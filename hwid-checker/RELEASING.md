# Publishing an update

HWID Checker updates itself from the public repo **ronlenserdigital/hwid-checker-releases** (`AppInfo.UpdateRepo`).
That repo holds release files only; the source stays private in `ronlenserdigital/hwid-checker`.
The app reads `latest.json` from that repo's `main` branch.

## Every release
1. Raise `<Version>` and `<FileVersion>` in `HwidChecker.csproj`. Add the notes to `AppInfo.ReleaseNotes` and `CHANGELOG.md`.
2. Build: `dotnet publish -c Release -o out`
3. In the releases repo:
   - add a folder named after the version (e.g. `1.2.0/`) containing `HWIDChecker.exe` and `RELEASE-NOTES.md`;
   - update `latest.json`:
     ```json
     {
       "version": "1.2.0",
       "url": "https://raw.githubusercontent.com/ronlenserdigital/hwid-checker-releases/main/1.2.0/HWIDChecker.exe",
       "sha256": "<lowercase SHA-256 of the exe>",
       "size": 71901429,
       "notes": "<Markdown patch notes>"
     }
     ```
   - PowerShell checksum: `(Get-FileHash HWIDChecker.exe -Algorithm SHA256).Hash.ToLower()`
4. Commit and push to `main`. Running copies pick the update up within 6 hours, or straight away with Settings › General › Check now.

The app refuses to install a download whose SHA-256 doesn't match `latest.json`, or that isn't a Windows executable.
Each file must stay under GitHub's 100 MB limit.
