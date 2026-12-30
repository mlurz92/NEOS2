**NEOS 1.2.2** – Neuroradiologisches Organisations- und Ressourcen-System (Windows 10/11, 64 Bit)

> **Pflege- und Qualitätsaktualisierung** auf Basis von 1.2.1 (Sicherheitsprüfung nach OWASP Top 10:2025). Kein Server, keine Cloud, kein Internet, keine Telemetrie.

### Neu in 1.2.2
- **Zukunftssichere Oberflächen-Schnittstellen:** Zwischenablage (Einfügen per Strg+V) und Ziehen und Ablegen (Termine und Aufklärungen in Tabellen, Monatskalender) nutzen die aktuelle Avalonia-Schnittstelle statt veralteter, zur Entfernung vorgesehener Funktionen. Verhalten unverändert; **Build ohne Warnungen**.
- **Korrekte Build-Angabe:** „Einstellungen › Aktualisierungen und Freigabeinformationen“ zeigt den fest im Programm hinterlegten Build-Zeitpunkt statt des Dateidatums (das sich durch Kopieren oder Installation ändern kann).
- **Lieferkette:** Build- und Release-Workflow mit aktuellen GitHub Actions (checkout 7.0.1, setup-dotnet 6.1.0, action-gh-release 3.1.1; Node-24-Laufzeit), weiterhin auf geprüfte Commit-SHAs fixiert. Wöchentliche Prüfung auf Aktualisierungen per Dependabot.
- **Tests:** zusätzlicher Sicherheitstest der Geräteschlüssel-Ablage (Windows-DPAPI, automatische Umstellung alter Klartextdateien, unveränderter Zertifikats-Fingerabdruck) – im Windows-Release-Build mit echter DPAPI ausgeführt. **38/38 bestanden.**

### Sicherheit (seit 1.2.1, OWASP Top 10:2025)
Rechteprüfung für Änderungsverlauf und identifizierende Filter, serverseitiger Pflicht-Passwortwechsel, PBKDF2 mit 600 000 Iterationen, DPAPI-geschützter Geräteschlüssel, Abweisung fremder Gegenstellen am Peer-Port vor jeder Anfrage, Entfernung fremder Datenbank-Trigger, NuGet-Schwachstellenprüfung im Build. Prüfbericht: `docs/Sicherheitspruefung-OWASP-Top10.md`.

### Prüfungen
38/38 automatisierte Tests, Mehrknotentest mit 3 Clients (identischer Datenstand), Paketprüfung ohne verwundbare Pakete, Headless-Oberflächentest ohne Laufzeitfehler – ausschließlich fiktive Daten.
**Nicht durchgeführt:** Ziehen und Ablegen mit der Maus auf realem Windows (Datenformat automatisiert geprüft), externer Penetrationstest, Inbetriebnahmetest auf den Klinik-Zielrechnern.

### Downloads
| Datei | Beschreibung |
|---|---|
| `NEOS-Setup-1.2.2.exe` | Installer: Benutzerinstallation ohne Administratorrechte, Desktop- und Startmenü-Verknüpfung, Update mit Datenerhalt, Deinstallation. Unbeaufsichtigt: `/S [/D=Ziel] [/nodesktop]` |
| `NEOS_Portable_1.2.2_win-x64.zip` | Portable Version: entpacken, `NEOS.exe` starten |
| `NEOS_Screenshots_1.2.2.zip` | Alle Bildschirmansichten (Module, Auswertungen, Einstellungen, Peer-Netz, Ersteinrichtung) |
| `SHA256SUMS.txt` | Prüfsummen |

### Aktualisierung von 1.2.0/1.2.1
Installer ausführen (oder Programmdateien der portablen Version ersetzen). Datenordner `Data` und `NEOS.config.json` bleiben erhalten; Gerätezertifikate und Fingerabdrücke bleiben unverändert. Alle Clients im Netz auf dieselbe Version bringen. Bei Aktualisierung von 1.2.0: automatische Windows-Anmeldung nur noch mit Domänenkonto.

### Bekannte Einschränkungen
Keine anwendungsseitige Datenbank-/Sicherungsverschlüsselung (BitLocker/EFS erforderlich), EXE/Installer nicht code-signiert (SmartScreen-Hinweis möglich), eingetragene Clients und Administratoren sind vollständig vertrauenswürdig, Inbetriebnahmetest auf den Klinik-Zielrechnern durch Klinik/IT. Vollständige Liste: `LIESMICH.md` bzw. `docs/Benutzer-und-IT-Hinweise.md`.
