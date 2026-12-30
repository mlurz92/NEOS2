**NEOS 1.2.1** – Neuroradiologisches Organisations- und Ressourcen-System (Windows 10/11, 64 Bit)

> **Sicherheitsaktualisierung nach OWASP Top 10:2025.** Für alle Clients empfohlen. Kein Server, keine Cloud, kein Internet, keine Telemetrie.

### Sicherheit (OWASP Top 10:2025)
| Kategorie | Maßnahme |
|---|---|
| A01 Zugriffskontrolle | Änderungsverlauf patientenbezogener Daten nur mit Recht „Patientenbezogene Planungsdaten einsehen“, Benutzerverlauf nur Administratoren · Filter nach Patienten-ID/Fallnummer serverseitig nur mit Recht „Identifizierende Daten in Auswertungen“ (kein Re-Identifizieren über Filter, auch nicht in pseudonymisierten Exporten) · Sortieren prüft jeden Datensatz · Pflicht-Passwortwechsel serverseitig erzwungen |
| A02 Fehlkonfiguration | Schlüsselpasswort des Gerätezertifikats per **Windows-DPAPI** an den Rechner gebunden (automatische Umstellung, Fingerabdruck bleibt gleich) · Portprüfung 1024–65535 · ungenutzter Zertifikatscode entfernt |
| A03 Lieferkette | NuGet-Schwachstellenprüfung aktiv (hohe/kritische Befunde brechen den Build ab), GitHub Actions auf Commit-SHAs fixiert, Dependabot |
| A04 Kryptografie | PBKDF2-SHA256 mit **600 000 Iterationen**, automatische Neuberechnung bei der Anmeldung, Plausibilitätsprüfung gespeicherter Parameter |
| A06 Unsicheres Design | Peer-Port: unbekannte Gegenstellen werden sofort nach dem TLS-Handshake abgewiesen, Handshake-Zeitlimit 20 s, max. 32 gleichzeitige Verbindungen |
| A07 Authentifizierung | gleiche Antwortzeit für unbekannte Benutzernamen · Kontosperre wird protokolliert · neues Passwort ≠ altes · Windows-Anmeldung nur mit Domänenkonto |
| A08 Integrität | alle Datenbank-Trigger werden bei Start und Wiederherstellung entfernt und nur aus dem Programmcode neu angelegt (Schutz vor manipulierten Sicherungen/Datenkopien) · Installer begrenzt Löschungen auf den Installationsordner |
| A05/A09/A10 | ohne Befund; zusätzlich Ausschluss von SQLite-Systemtabellen in der Replikation, Protokollierung der Kontosperre, ausdrückliche Abweisung leerer Peer-Nachrichten |

Vollständiger Prüfbericht mit Restrisiken: `docs/Sicherheitspruefung-OWASP-Top10.md` im Quellcode.

### Tests
37/37 automatisierte Tests bestanden (davon 12 neue Sicherheitstests), Mehrknotentest mit 3 Clients (identischer Datenstand), Paketprüfung ohne verwundbare Pakete, Headless-Oberflächentest ohne Laufzeitfehler – ausschließlich fiktive Daten.
**Nicht durchgeführt:** externer Penetrationstest, Fuzzing des Peer-Protokolls, Test der DPAPI-Umstellung auf den Klinik-Zielrechnern.

### Downloads
| Datei | Beschreibung |
|---|---|
| `NEOS-Setup-1.2.1.exe` | Installer: Benutzerinstallation ohne Administratorrechte, Desktop- und Startmenü-Verknüpfung, Update mit Datenerhalt, Deinstallation. Unbeaufsichtigt: `/S [/D=Ziel] [/nodesktop]` |
| `NEOS_Portable_1.2.1_win-x64.zip` | Portable Version: entpacken, `NEOS.exe` starten |
| `NEOS_Screenshots_1.2.1.zip` | Alle Bildschirmansichten (Module, Auswertungen, Einstellungen, Peer-Netz, Ersteinrichtung) |
| `SHA256SUMS.txt` | Prüfsummen |

### Aktualisierung von 1.2.0
Installer ausführen (oder Programmdateien der portablen Version ersetzen). Datenordner `Data` und `NEOS.config.json` bleiben erhalten; Gerätezertifikate und Fingerabdrücke bleiben unverändert. Alle Clients im Netz auf dieselbe Version bringen. **Hinweis:** Wer automatisch per Windows-Anmeldung angemeldet wurde und ein lokales (Nicht-Domänen-)Konto nutzt, meldet sich künftig mit NEOS-Benutzername und Passwort an.

### Bekannte Einschränkungen
Keine anwendungsseitige Datenbank-/Sicherungsverschlüsselung (BitLocker/EFS erforderlich), EXE/Installer nicht code-signiert (SmartScreen-Hinweis möglich), eingetragene Clients und Administratoren sind vollständig vertrauenswürdig, Inbetriebnahmetest auf den Klinik-Zielrechnern durch Klinik/IT. Vollständige Liste: `LIESMICH.md` bzw. `docs/Benutzer-und-IT-Hinweise.md`.
