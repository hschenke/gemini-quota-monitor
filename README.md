# Gemini Quota Monitor (Kompaktes Desktop-Widget)

Ein ultrakompaktes, natives Windows-Desktop-Widget (WPF), das alle aktuellen Antigravity-Quotas aus **View Usage** (z. B. **Gemini Models** sowie **Claude and GPT models** mit jeweils 5-Stunden- und Wochenlimit) dynamisch in Echtzeit anzeigt.

## Neuerungen & Features
- **Antigravity 2.x Daemon-Discovery:**
  - Erkennt laufende Antigravity-Instanzen zuverlässig über die Daemon-Discovery-Dateien (`~/.gemini/antigravity/daemon/*.json`) inklusive automatischem Fallback auf Kommandozeilen-Parameter (`--csrf_token`).
- **Automatische GitHub-Update-Prüfung & Direkt-Update:**
  - Zentrale Versionsnummer in der Datei [`VERSION`](VERSION).
  - Prüft beim Start (im Hintergrund nach 3 Sekunden) sowie regelmäßig alle 6 Stunden auf GitHub (`hschenke/gemini-quota-monitor`), ob eine neuere Version vorliegt (primär per Git mit automatischem HTTP-Fallback auf `raw.githubusercontent.com` / GitHub Tags API).
  - Über den **`⬆`-Button** in der Titelleiste lässt sich jederzeit manuell nach Updates suchen; bei verfügbarem Update leuchtet der Button grün und in der Kompakt-Ansicht erscheint zusätzlich ein klickbares Update-Banner.
  - Nach Bestätigung wird die neue Version atomar heruntergeladen/gezogen und die Anwendung startet automatisch in der aktualisierten Version neu (lokale Einstellungen in `update_config.local.json` bleiben vollständig erhalten).
- **Alle Usage-Gruppen aus Antigravity „View Usage“:**
  - Liest sämtliche vom Antigravity Language Server gemeldeten Gruppen und Buckets dynamisch aus (`RetrieveUserQuotaSummary`), aktuell z. B. **Gemini Models** und **Claude and GPT models** mit jeweils **Five Hour Limit Remaining** und **Weekly Limit Remaining**.
  - Tooltips auf Gruppen- und Limit-Zeilen zeigen die zugehörigen Modelle und Detailbeschreibungen an.
- **Zwei Ansichtsmodi (Kompaktkarte & Einzeiler):**
  - **Kompakt-Karten-Ansicht (Standard):** Vertikales Widget (244px), das alle vorhandenen Usage-Gruppen übersichtlich mit Trennlinien und jeweils 5h- und Wochenlimit darstellt.
  - **Lange Zeilen-Ansicht (Ticker / Statusleiste):** Flacher, eleganter Einzeiler (~32px hoch), in dem alle Usage-Gruppen nebeneinander stehen (`Gemini 5h 94% ◯ 4h 49m · Wk 6% ◯ 2d 8h | Claude/GPT 5h 21% ◯ 4h 52m · Wk 61% ◯ 6d 23h`).
- **Mit der Maus langziehbar (Interaktives Resizing):**
  - Am rechten Rand befindet sich ein dezenter Zieh-Griff (`❙`), der beim Drüberfahren aufleuchtet (`↔`).
  - Zieht man das Widget nach rechts auf, wechselt es ab ~320px automatisch in die flache Einzeiler-Ansicht.
  - Zieht man es wieder nach links zusammen, springt es automatisch in die kompakte Kartenform zurück.
  - **Doppelklick** auf die obere Titelleiste / Zeilenleiste, **Doppelklick** auf den Zieh-Griff oder Klick auf den **`↔`-Button** schaltet sofort zwischen beiden Modi um.
  - Der untere Rand bleibt beim Umschalten automatisch am Bildschirm verankert.
- **Automatischer Start & Beenden mit Antigravity (Zero-Config Sidecar):**
  - Registriert sich beim ersten Start (z. B. per Doppelklick auf `GeminiQuotaMonitor.exe`) **vollautomatisch selbst** als nativer Google Antigravity Sidecar unter `~/.gemini/config/sidecars/gemini-quota-monitor/sidecar.json` – ganz ohne manuelles Skript oder Pfadanpassung.
  - Wird der Projektordner später verschoben, aktualisiert das Widget den Sidecar-Pfad beim nächsten Start automatisch mit.
  - Startet **automatisch**, sobald Antigravity gestartet wird.
  - Beendet sich **sofort automatisch**, sobald das **letzte** Antigravity-Fenster geschlossen wird (unabhängig von eventuell weiterlaufenden Hintergrund-/Sidecar-Prozessen).
  - Eingebauter Single-Instance-Mutex: Verhindert Mehrfachstarts oder überlappende Fenster.
- **Läuft komplett OHNE PowerShell & Batch:**
  - Als native, eigenständige Windows-Anwendung kompiliert ([`GeminiQuotaMonitor.exe`](GeminiQuotaMonitor.exe)) inklusive passendem Custom-Icon ([`app.ico`](app.ico)).
  - Kein PowerShell-Prozess im Task-Manager, kein aufflackerndes Konsolenfenster, keine Batch-Dateien im Betrieb erforderlich.
- **Topmost & Drag-and-Drop:**
  - Kann überall auf dem dunklen Hintergrund per Linksklick verschoben werden.
  - Pin-Button (`📌`): Heftet das Widget im Vordergrund an oder löst es.
  - Update-Button (`⬆`): Prüft auf Updates bzw. installiert ein verfügbares Update direkt.
  - Refresh-Button (`🔄`): Manuelles Sofort-Update der Quota-Werte.
  - Toggle-Button (`↔`): Wechselt zwischen Zeilen- und Kompakt-Ansicht.
  - Schließen (`✕`): Beendet das Widget manuell.
- **Automatische Aktualisierung:** Aktualisiert die Quota-Werte alle 30 Sekunden im Hintergrund, ohne die Oberfläche zu blockieren.

---

## Konfiguration (Online-Update)

Analog zu `Backup-HOLLI` sucht die Anwendung beim Update-Check in folgender Priorität:
1. **`update_config.local.json`** (rein lokal, wird durch `.gitignore` ignoriert und beim Update nicht überschrieben)
2. **`update_config.<PC-NAME>.json`** (rechnerspezifisch)
3. **`update_config.json`** (Standardkonfiguration für `hschenke/gemini-quota-monitor`, Branch `main`)

---

## Einrichtung auf einem weiteren PC (ohne Skript)

1. Repository klonen oder als ZIP herunterladen (z. B. nach `%USERPROFILE%\projects\gemini-quota-monitor`).
2. [`GeminiQuotaMonitor.exe`](GeminiQuotaMonitor.exe) **einmal per Doppelklick starten**.
   - Das Widget trägt sich automatisch als Antigravity-Sidecar unter `%USERPROFILE%\.gemini\config\sidecars\gemini-quota-monitor\sidecar.json` ein.
3. Antigravity neu starten – ab sofort startet und schließt das Widget automatisch mit Antigravity.

*(Optional für automatisierte/Headless-Setups ohne GUI-Start: [`install_sidecar.ps1`](install_sidecar.ps1) ausführen.)*

---

## Starten & Build

- **Automatisch:** Startet und schließt sich synchron mit Google Antigravity (via Sidecar-Konfiguration).
- **Manuell:** Kann jederzeit per Doppelklick auf [`GeminiQuotaMonitor.exe`](GeminiQuotaMonitor.exe) gestartet werden.
- **Selbst kompilieren:** [`build.bat`](build.bat) kompiliert [`GeminiQuotaMonitor.cs`](GeminiQuotaMonitor.cs) mit dem integrierten .NET Framework 4.x Compiler (`csc.exe`) ohne zusätzliche SDK-Abhängigkeiten neu.

## Enthaltene Dateien
- [`GeminiQuotaMonitor.cs`](GeminiQuotaMonitor.cs): C# / WPF-Quelltext inklusive `AntigravityClient` und `UpdateManager`.
- [`GeminiQuotaMonitor.exe`](GeminiQuotaMonitor.exe): Kompilierte Windows-Anwendung.
- [`VERSION`](VERSION): Zentrale Versionsnummer.
- [`update_config.json`](update_config.json): Konfiguration für den GitHub-Update-Check.
- [`build.bat`](build.bat): Build-Skript für `csc.exe`.
- [`app.ico`](app.ico): Anwendungs-Icon.
- [`install_sidecar.ps1`](install_sidecar.ps1): Optionales PowerShell-Skript für die Headless-Registrierung des Antigravity-Sidecars.
- [`AntigravityQuotaMonitor.ps1`](AntigravityQuotaMonitor.ps1): Optionale PowerShell-GUI-Variante.
