# NEOS – Sicherheitsprüfung nach OWASP Top 10:2025

**Prüfgegenstand:** NEOS 1.2.0 (Quellcode, Build- und Release-Kette), Korrekturen umgesetzt in **NEOS 1.2.1**, ergänzt in 1.2.2 (Test der Geräteschlüssel-Ablage, aktualisierte GitHub Actions)
**Prüfdatum:** 30.12.2026 · **Methode:** manuelles Code-Review aller sicherheitsrelevanten Pfade, Paketprüfung (NuGet-Audit), automatisierte Sicherheitstests (`tests/NEOS.Tests/SecurityTests.cs`), Mehrknoten-Synchronisationstest, Headless-Oberflächentest – ausschließlich mit fiktiven Daten.

## 1. Einordnung

Die OWASP Top 10 beschreiben Risiken von Webanwendungen. NEOS ist eine **native Windows-Anwendung ohne Webserver, Browser oder Cloud**. Die Kategorien wurden deshalb auf die tatsächliche Angriffsfläche übertragen:

| Angriffsfläche | Beschreibung |
|---|---|
| Peer-Port TCP 47120 | einziger Netzwerkdienst; TLS 1.2/1.3 mit gegenseitiger Zertifikatsprüfung (SHA-256-Fingerabdruck) |
| Dienstschicht `NeosService` | sämtliche Lese-/Schreibvorgänge der Oberfläche, Rechteprüfung, Validierung, Protokoll |
| Lokale Dateien | `Data\neos.db`, Gerätezertifikat, Sicherungen, Pseudonymtabelle, Fehlerprotokoll, `NEOS.config.json` |
| Ein-/Ausgabe | Excel-/CSV-/PDF-Export, Zwischenablage, CSV-Import von Stammdaten, Wiederherstellung, Beitritt per Datenkopie |
| Lieferkette | NuGet-Pakete, GitHub-Actions-Workflow, Installer |

**Vertrauensmodell:** Eingetragene und freigegebene Clients (Fingerabdruck) sind vertrauenswürdige Mitglieder desselben NEOS-Netzes; Administratoren sind vertrauenswürdig. Wer Schreibzugriff auf den Datenordner eines Arbeitsplatzes hat, liegt außerhalb dessen, was eine Anwendung allein schützen kann (Betriebssystem: NTFS-Rechte, BitLocker).

## 2. Ergebnis je Kategorie

| # | Kategorie | Bewertung vorher | Befunde / Maßnahmen in 1.2.1 | Ergebnis |
|---|---|---|---|---|
| A01 | Broken Access Control | **Mängel** | (1) Änderungsverlauf lieferte alte/neue Feldwerte von Patienten, Terminen, Fällen, Aufklärungen und Material an jeden angemeldeten Benutzer → jetzt Recht „Patientenbezogene Planungsdaten einsehen“, Benutzerverlauf nur Administratoren. (2) Filter nach Patienten-ID/Fallnummer (auch im erweiterten Abfragegenerator und in gemeinsam genutzten Abfragen) war nur in der Oberfläche gesperrt → serverseitig erzwungen; ebenso bei pseudonymisierten/aggregierten Exporten (Re-Identifizierung über den Filter). (3) Sortieren prüfte das Recht nur am ersten Datensatz → jeder Datensatz geprüft. (4) Pflicht-Passwortwechsel nur in der Oberfläche → serverseitig erzwungen. | behoben |
| A02 | Security Misconfiguration | **Mängel** | (1) Schlüsselpasswort des Gerätezertifikats lag im Klartext neben dem Zertifikat → **DPAPI-Verschlüsselung** (Bereich „lokaler Computer“); bestehende Dateien werden beim ersten Start automatisch umgestellt; Kopie des Datenordners auf einen anderen Rechner ergibt keine verwendbare Geräteidentität. (2) Ungenutzter Code für ein zweites Serverzertifikat entfernt. (3) Port-Eingaben auf 1024–65535 geprüft. Keine Debug-Ausgaben, kein Webserver, keine Standardpasswörter (Erststart-Passwort zufällig, einmalig angezeigt). | behoben |
| A03 | Software Supply Chain Failures | **Mängel** | (1) NuGet-Schwachstellenwarnungen NU1902/NU1903 waren global unterdrückt → aufgehoben; NuGet-Audit für alle (auch transitive) Pakete, **hohe/kritische Schwachstellen brechen den Build ab**; zusätzliche Paketprüfung im Release-Workflow. (2) GitHub Actions auf unveränderliche **Commit-SHAs** fixiert (seit 1.2.2 aktuelle Hauptversionen mit Node-24-Laufzeit: checkout 7.0.1, setup-dotnet 6.1.0, action-gh-release 3.1.1, Herkunft der SHAs gegen die offiziellen Tags geprüft), `persist-credentials: false`, minimale Rechte (`contents: write`). (3) Dependabot für NuGet und Actions. Aktueller Stand: **keine bekannten verwundbaren Pakete** (`dotnet list package --vulnerable --include-transitive`). | behoben |
| A04 | Cryptographic Failures | **Mängel** | (1) PBKDF2-HMAC-SHA256 mit 210 000 Iterationen → **600 000** (OWASP-Empfehlung); vorhandene Hashes werden bei der nächsten Anmeldung automatisch neu berechnet. (2) Gespeicherte Iterationszahl wird auf 100 000–5 000 000 begrenzt (manipulierte Werte, z. B. 1, werden abgewiesen). (3) Schlüsselablage siehe A02. Unverändert korrekt: TLS 1.2/1.3, RSA 3072, SHA-256-Pinning, `RandomNumberGenerator` für alle Geheimnisse und Pseudonyme, zeitkonstanter Hash-Vergleich. | behoben |
| A05 | Injection | ohne Befund | SQL durchgehend parametrisiert; Tabellen-/Spaltennamen ausschließlich über feste Whitelists bzw. das lokale Schema; replizierte Einträge mit Tabellen-Regex, Ausschluss lokaler und `sqlite_*`-Systemtabellen (neu ergänzt) und Spaltenabgleich; Stichwortsuche als Parser mit Parametern; CSV-Export neutralisiert Formeln (`= + - @`), Excel-Zellen werden als Text/Zahl/Datum geschrieben, nie als Formel. | ohne Befund (Härtung ergänzt) |
| A06 | Insecure Design | **Mangel** | Peer-Port: Nicht eingetragene Gegenstellen konnten nach dem TLS-Handshake eine Nachricht bis 64 MiB senden, bevor sie abgewiesen wurden; keine Verbindungsbegrenzung, 10 min Zeitlimit → **Speicher-/Verbindungs-DoS ohne Authentifizierung**. Jetzt: Abweisung unmittelbar nach dem Handshake ohne Lesen einer Anfrage, Handshake-Zeitlimit 20 s, höchstens 32 gleichzeitige Verbindungen. Weiterhin: gegenseitige Eintragung, TOFU-Fingerabdruck mit ausdrücklicher Vergleichsaufforderung, Netzkennung, Versionsprüfung. | behoben |
| A07 | Authentication Failures | **Mängel** | (1) Unbekannte Benutzernamen antworteten schneller (kein Hash) → gleicher Rechenaufwand, keine Benutzernamen-Ermittlung über die Antwortzeit. (2) Kontosperre wird nun als eigenes Ereignis „Konto vorübergehend gesperrt“ protokolliert. (3) Neues Passwort darf nicht dem alten entsprechen. (4) Automatische Windows-Anmeldung nur noch mit **Domänenkonto** (lokale Konten gleichen Namens werden ignoriert). Unverändert: Mindestlänge 10 mit Buchstaben und Ziffer/Sonderzeichen, 5 Fehlversuche/15 min → 5 min Sperre, automatische Bildschirmsperre. | behoben |
| A08 | Software or Data Integrity Failures | **Mangel** | Eine wiederhergestellte Sicherung oder eine beim Beitritt übernommene Datenkopie konnte eigene SQLite-Trigger enthalten, die bei späteren Schreibvorgängen unbemerkt ausgeführt würden, bzw. den Schreibschutz des Änderungsprotokolls entfernen. Jetzt entfernt NEOS bei **jedem Start und jeder Wiederherstellung alle Trigger** und legt Schreibschutz und Replikationstrigger aus dem Programmcode neu an. Unverändert: hash-verkettetes, schreibgeschütztes Änderungsprotokoll mit Integritätsprüfung, Prüfung jeder Sicherung, SHA-256-Prüfsummen der Release-Dateien, Installer mit Pfadprüfung (Zip-Slip) – Manifest-Löschungen jetzt ebenfalls auf den Installationsordner begrenzt. | behoben |
| A09 | Security Logging & Alerting Failures | geringfügig | Protokolliert werden Anmeldung, Fehlversuch, **Kontosperre (neu)**, Abmeldung, Passwortänderung/-rücksetzung, Rechte-/Benutzeränderungen, Exporte (personenbezogen gesondert), Sicherung, Wiederherstellung, Peer-Konfiguration, Konfliktauflösung; abgewiesene Peer-Verbindungen im lokalen Fehlerprotokoll. Protokoll unveränderlich und an alle Clients synchronisiert. Kein Versand an externe Systeme (keine Telemetrie – gewollt). | behoben |
| A10 | Mishandling of Exceptional Conditions | ohne Befund | Fehlerbehandlung „fail closed“: Rechteprüfung vor jeder Aktion, Abweisung bei Netz-/Versionsabweichung, unvollständige Datenkopien werden verworfen, Ausnahmen in der Peer-Verarbeitung beenden nur die Verbindung, globale Ausnahmebehandlung schreibt ins lokale Fehlerprotokoll ohne Feldwerte (Datenminimierung). Leere/ungültige Peer-Nachrichten werden jetzt ausdrücklich abgewiesen. | ohne Befund (Härtung ergänzt) |

## 3. Restrisiken (bewusst, transparent)

| Risiko | Bewertung / Maßnahme |
|---|---|
| Keine anwendungsseitige Verschlüsselung von Datenbank und Sicherungen | BitLocker/EFS des Arbeitsplatzes und verschlüsselter, zugriffsbeschränkter Sicherungsort (IT) |
| Eingetragene Clients und Administratoren sind vollständig vertrauenswürdig (Datenkopie, Replikation aller fachlichen Tabellen einschließlich Benutzerkonten) | systembedingt bei serverloser Replikation; Eintragung nur nach Fingerabdruckvergleich, Sperren/Entfernen protokolliert |
| Zwischenablage (Strg+C) überträgt Zellinhalte unverändert; in Excel eingefügte Texte, die mit „=“ beginnen, werden dort als Formel interpretiert | nur bei manuellem Einfügen fremder Inhalte; Exporte sind neutralisiert |
| Freitextfelder (Diagnose, Bemerkungen) können identifizierende Angaben enthalten und erscheinen in pseudonymisierten Exporten | pseudonymisierte Exporte sind als personenbezogen gekennzeichnet und protokolliert; Freitextspalten bei Bedarf abwählen |
| EXE und Installer nicht code-signiert | Signatur mit klinikeigenem Zertifikat empfohlen |
| Kein externer Penetrationstest, keine Prüfung auf den Klinik-Zielrechnern | durch Klinik/IT vor bzw. bei Inbetriebnahme |

## 4. Prüfnachweise

| Prüfung | Ergebnis |
|---|---|
| `dotnet test` (38 Tests, davon 13 Sicherheitstests: Geräteschlüssel-Ablage mit Umstellung alter Klartextdateien – auf dem Windows-Build-Rechner mit echter DPAPI –, Pflicht-Passwortwechsel, Hash-Neuberechnung, manipulierte Iterationszahl, Fehlversuch-/Sperrprotokoll, Verlaufsrechte, identifizierende Filter, Schreibrechte, Trigger-Bereinigung, Replikation von Systemtabellen, Abweisung fremder Peers, Portprüfung, CSV-Formelschutz) | 38/38 bestanden (Linux und Windows) |
| `dotnet list package --vulnerable --include-transitive` | keine verwundbaren Pakete |
| Mehrknotentest (3 Clients, über PC-Namen) nach Umbau des Peer-Protokolls | identischer Datenstand inkl. Konfliktliste auf allen Clients |
| Headless-Oberflächentest aller Module und Einstellungsbereiche | ohne Laufzeitfehler |

**Nicht durchgeführt:** externer Penetrationstest, Test der DPAPI-Schlüsselumstellung auf einem realen Windows-Klinikrechner (automatisiert nur auf dem Windows-Build-Rechner von GitHub), Fuzzing des Peer-Protokolls, Prüfung der Netzwerksegmentierung/Firewall im Kliniknetz.
