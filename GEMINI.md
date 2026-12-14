# Projekt-Spezifika: `gemini-quota-monitor`

*(Globale Clean-Code-, Security- und Git-Regeln gelten über `~/.gemini/config/GEMINI.md`.)*

## Build- & Release-Workflow (bei Code-/Funktionsänderungen)
1. **Version synchron erhöhen:** `VERSION` und `UpdateManager.DefaultAppVersion` in `GeminiQuotaMonitor.cs` konsistent anpassen (Format z. B. `1.1` → `1.2`); bei UI-/Funktionsänderungen auch `README.md` aktualisieren.
2. **Neu kompilieren & neu starten:** Laufende `GeminiQuotaMonitor.exe` in `GeminiQuotaMonitor.exe.old` umbenennen, `build.bat` ausführen, alten Prozess beenden, prüfen ob die neue `.exe` läuft (sonst starten) und `.exe.old` löschen (bei Build-Fehler `.exe.old` zurückbenennen).
3. **Commit & Tag:** Inkl. `GeminiQuotaMonitor.exe` und `VERSION` committen (`Release <Version>: ...`), Git-Tag **ohne `v`-Präfix** erstellen (z. B. `1.2`) und zusammen mit `main` pushen.
