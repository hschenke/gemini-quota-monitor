# Projektregeln: Gemini Quota Monitor

## Automatischer Build- & Release-Workflow

Nach jeder abgeschlossenen Code- oder Funktionsänderung in diesem Repository sind folgende Schritte **immer selbstständig und ohne vorherige Rückfrage** auszuführen:

1. **Version erhöhen:**
   - Versionsnummer in `VERSION` und `UpdateManager.DefaultAppVersion` in `GeminiQuotaMonitor.cs` konsistent erhöhen (Format z. B. `1.1` → `1.2`).
   - Bei sichtbaren UI- oder Funktionsänderungen auch `README.md` aktualisieren.
2. **Neu kompilieren & neu starten:**
   - Falls `GeminiQuotaMonitor.exe` läuft (und ggf. vom Antigravity-Sidecar automatisch neu gestartet wird): bestehende `GeminiQuotaMonitor.exe` in `GeminiQuotaMonitor.exe.old` umbenennen, `build.bat` ausführen, alten Prozess beenden, prüfen ob die neue `GeminiQuotaMonitor.exe` läuft (sonst starten) und `GeminiQuotaMonitor.exe.old` entfernen.
   - Nur bei erfolgreicher Kompilierung fortfahren (bei Fehler `GeminiQuotaMonitor.exe.old` zurückbenennen).
3. **Git Commit, Tag & Push auf GitHub:**
   - Alle relevanten Projektdateien (inkl. `GeminiQuotaMonitor.exe` und `VERSION`, niemals Secrets oder `*.local.json`) stagen und mit einer klaren Commit-Nachricht (`Release <Version>: ...`) committen.
   - Einen Git-Tag mit der reinen Versionsnummer ohne `v`-Präfix erstellen (z. B. `1.1`).
   - Sowohl den Branch (`main`) als auch den neuen Tag direkt auf `origin` pushen (`git push origin main --follow-tags` bzw. `git push origin main <Version>`).
