# Project Rules: `gemini-quota-monitor`

## Release Workflow (code/feature changes)
1. **Bump version:** Update `VERSION` (single source of truth; `build.bat` embeds it into the `.exe`, format e.g. `1.5` -> `1.6`); update `README.md` for visible changes.
2. **Rebuild & restart:** Rename running `GeminiQuotaMonitor.exe` to `.old`, run `build.bat`, stop the old process, verify the new `.exe` is running (start if needed), and delete `.old` (restore `.old` if the build fails).
3. **Commit & tag:** Commit (`Release <Version>: ...`) including `GeminiQuotaMonitor.exe` and `VERSION`, create a Git tag **without `v` prefix** (e.g. `1.6`), and push `main` and the tag.
