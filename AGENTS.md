# Project workflow

When the user says "上传github", "上传 GitHub", or asks to upload/push this project to GitHub, run this command from the project root:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\development\scripts\Upload.ps1
```

Use `-Message "..."` for a concise commit message that describes the changes when appropriate. This request authorizes the script's build, package, commit, and push to the current branch of the configured `origin`. Continue without asking for the same authorization again.

Use -CheckOnly for local preflight checks without building, committing, or pushing.

Respect `.gitignore`. Keep local VPN apps, settings, logs, backups, credentials, and generated packages out of commits. Tracked directory placeholders and the apps note remain part of the source tree.

Report success only after pushing and verifying the remote branch against the local commit. If sandbox permissions or credentials prevent execution, explain the failure and give the user the same PowerShell command to run locally.
