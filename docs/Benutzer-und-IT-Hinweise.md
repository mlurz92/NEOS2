# NEOS – Betriebs-, Installations- und IT-Hinweise

**NEOS – Neuroradiologisches Organisations- und Ressourcen-System**
Klinik für Neuroradiologie · Klinikum St. Georg Leipzig · Version 1.2.0

> **PRODUKTIVBETRIEB im Kliniknetz.** Die dezentrale Peer-Architektur und der Betrieb im klinikeigenen Netzwerk sind durch die Klinik-IT freigegeben. Die Clients kommunizieren ausschließlich direkt untereinander über ihre **Windows-PC-Namen**. Schulungs-/Testbestände mit fiktiven Daten werden in **getrennten** Programm-/Datenordnern geführt und sind überall als TESTBETRIEB gekennzeichnet.

---

## 1. Systemvoraussetzungen

| Merkmal | Anforderung |
|---|---|
| Betriebssystem | Windows 10 oder Windows 11, 64 Bit, durch die Klinik-IT freigegeben und gepflegt |
| Laufzeitumgebung | keine – .NET-Laufzeit, Grafik- und Datenbankbibliotheken sind vollständig integriert |
| Rechte | keine Administratorrechte, weder für Installation noch Betrieb |
| Netzwerk | nur internes Kliniknetz; **kein Internet, keine Cloud, keine Telemetrie** |
| Browser | nicht erforderlich (native Anwendung) |
| Speicher | ca. 200 MB Programm, Datenbank je nach Umfang (Erfahrungswert: < 1 GB) |

## 2. Lieferumfang

| Datei | Zweck |
|---|---|
| `NEOS_Portable_<Version>_win-x64.zip` | Portable Version: entpacken, `NEOS.exe` starten. Keine Installation. |
| `NEOS-Setup-<Version>.exe` | Optionaler Installer (Benutzerinstallation, ohne Administratorrechte) |
| `SHA256SUMS.txt` | Prüfsummen zur Integritätskontrolle vor der Verteilung |

### 2.1 Portable Version
- Ordner `NEOS` an einen freigegebenen, lokalen und verschlüsselten Speicherort entpacken (z. B. BitLocker-geschütztes Laufwerk). **Nicht** auf einer Netzwerkfreigabe betreiben; jeder Client besitzt seine eigene lokale Datenbank.
- Alle Nutzdaten liegen im Unterordner `Data` (Datenbank, Sicherungen, Geräteidentität/Zertifikat, Synchronisationshistorie, Pseudonymtabelle, Fehlerprotokoll). Gerätespezifische Einstellungen: `NEOS.config.json`.
- **Aktualisierung:** NEOS schließen, neue Programmdateien über die alten kopieren; `Data` und `NEOS.config.json` bleiben unverändert.

### 2.2 Installer
- Standardziel: `%LOCALAPPDATA%\Programs\NEOS`; Desktop-Verknüpfung und Startmenüeintrag mit dem Original-NEOS-Icon.
- Erkennt eine vorhandene Installation und ersetzt **ausschließlich Programmdateien** (laut Installationsmanifest). `Data` und `NEOS.config.json` werden nie überschrieben oder gelöscht.
- Bricht ab, solange NEOS an diesem Arbeitsplatz geöffnet ist.
- Unbeaufsichtigte Verteilung: `NEOS-Setup-<Version>.exe /S [/D=Zielordner] [/nodesktop]`.
- Deinstallation über „Apps & Features“ bzw. `NEOS-Deinstallation.exe /uninstall [/S]`; die Daten bleiben erhalten, sofern nicht ausdrücklich anders gewählt.
- Keine Dienste, keine geplanten Aufgaben, keine Autostart-Einträge, keine Systemänderungen außerhalb des Benutzerprofils (Registry nur `HKCU\…\Uninstall\NEOS`).

## 3. Erststart, Betriebsart und Zugangsdaten
Beim ersten Start auf einem Rechner fragt der Assistent **„NEOS einrichten“** die Betriebsart ab:

| Auswahl | Ergebnis |
|---|---|
| **Neues NEOS-Netz – Produktivbetrieb** | Erster Rechner der Klinik: leere Datenbank, nur Administrator. Personal, Benutzer und Stammdaten (Arbeitsbereiche, Status, Stationen, Felder, Wochenplanvorlage sind vorbelegt) werden anschließend gepflegt. |
| **Bestehendem NEOS-Netz beitreten – Produktivbetrieb** | Weiterer Rechner: nach Anmeldung mit dem lokalen Administrator unter Einstellungen › Datenbank und Peer-Synchronisation › „Netz beitreten“ den PC-Namen eines vorhandenen Clients angeben; der vollständige Datenbestand wird übernommen. |
| **Schulungs-/Testbestand** | Fiktive Patienten, Mitarbeiter und Testbenutzer (arzt, planung, auswertung, export, lesen); als TESTBETRIEB gekennzeichnet. Nur in einem eigenen Programm-/Datenordner verwenden. |

- Beim Anlegen der Datenbank Die Erststart-Zugangsdaten werden **zufällig erzeugt und nur einmal angezeigt** (keine im Quellcode hinterlegten Zugangsdaten). Das Administratorpasswort muss bei der ersten Anmeldung geändert werden.
- Die Wahl wird in `NEOS.config.json` gespeichert (`SetupDone`, `DemoDataOnFirstStart`, `TestUsersOnFirstStart`; Standard ohne Assistent: Produktivbetrieb ohne fiktive Daten). Für eine unbeaufsichtigte Verteilung kann eine vorbereitete `NEOS.config.json` mit `"SetupDone": true` neben `NEOS.exe` abgelegt werden.
- Passwörter werden mit PBKDF2-SHA256 (600 000 Iterationen) gespeichert; ältere Hashes werden bei der nächsten Anmeldung automatisch neu berechnet. Nach 5 Fehlversuchen innerhalb von 15 min wird das Konto an diesem Client für 5 min gesperrt (jeder Fehlversuch und die Sperre werden protokolliert); die Sitzung sperrt nach einstellbarer Inaktivität (Standard 30 min). Ein verlangter Passwortwechsel wird serverseitig erzwungen.
- Automatische Windows-Anmeldung nur mit Domänenkonto (lokale Windows-Konten gleichen Namens werden ignoriert).
- Das Schlüsselpasswort des Gerätezertifikats (`Data\Zertifikat\client.key`) ist per Windows-DPAPI an den Rechner gebunden. Wird ein Datenordner auf einen anderen PC kopiert, dort den Ordner `Data\Zertifikat` entfernen; NEOS erzeugt eine neue Geräteidentität, deren Fingerabdruck auf den anderen Clients neu eingetragen werden muss.
- Peer-Port: Nicht eingetragene Gegenstellen werden direkt nach dem Verbindungsaufbau abgewiesen; höchstens 32 gleichzeitige Verbindungen.
- Bei jedem Start und nach jeder Wiederherstellung entfernt NEOS alle Datenbank-Trigger und legt nur die eigenen neu an (Schutz vor manipulierten Sicherungen).
- Sicherheitsprüfung nach OWASP Top 10:2025 mit allen Befunden, Maßnahmen und Restrisiken: `docs/Sicherheitspruefung-OWASP-Top10.md` im Quellcode-Repository.

## 4. Dezentraler Peer-Betrieb (kein Server)

### 4.1 Prinzip
- Jeder Client hält eine **vollständige lokale Kopie** der gemeinsamen Datenbank und arbeitet auch ohne Netzwerk uneingeschränkt.
- Während NEOS geöffnet ist, gleichen sich die Clients **direkt** untereinander ab (beim Start, laufend, nach Wiederverbindung). Nach vollständigem Beenden findet **keine** Kommunikation statt.
- Es gibt keinen zentralen NEOS-Server, Datenbankserver, Relay oder Hintergrunddienst.
- Transport: TCP mit **TLS 1.2/1.3** und **gegenseitiger Geräteauthentifizierung** (selbst erzeugtes Gerätezertifikat je Client, Prüfung über den SHA-256-Fingerabdruck). Nur ausdrücklich eingetragene und freigegebene Clients werden akzeptiert.
- Änderungen werden als Journal (hybride logische Uhr, feldweise Versionen) übertragen und deterministisch zusammengeführt. Gleichzeitige Änderungen desselben Feldes werden als **Konflikt** mit beiden Werten, Herkunft und Zeitstempel aufbewahrt, auf allen Clients identisch angezeigt und durch berechtigte Benutzer protokolliert aufgelöst (Einstellungen › Konfliktübersicht).
- Löschungen werden über Löschmarker repliziert; eine spätere Neuanlage desselben Datensatzes wird deterministisch behandelt.
- Clients mit abweichendem Datenbankschema bzw. Protokoll tauschen keine Daten aus; ihre Änderungen bleiben lokal erhalten und werden nach der Aktualisierung übertragen.

### 4.2 Adressierung über PC-Namen
- Clients werden über ihren **Windows-PC-Namen** eingetragen (z. B. `NR-ARZT-01`) oder – falls die Kurznamenauflösung im Netz nicht greift – über den vollqualifizierten Namen (`nr-arzt-01.<domäne>`). IP-Adressen sind ebenfalls möglich, aber bei DHCP nicht empfehlenswert.
- Eingaben wie `\\NR-ARZT-01`, Kleinschreibung oder Leerzeichen werden bereinigt; ungültige Namen werden abgewiesen.
- Die Namensauflösung erfolgt bei **jedem** Verbindungsaufbau neu (DNS des Kliniknetzes). Wechselt die IP-Adresse eines Rechners, verbindet NEOS automatisch mit der neuen Adresse. IPv4 wird bevorzugt; alle aufgelösten Adressen werden nacheinander versucht.
- Die Identität eines Clients hängt **nicht** am Namen, sondern am Gerätezertifikat (Fingerabdruck). Ein umbenannter oder ersetzter Rechner wird nur akzeptiert, wenn sein Fingerabdruck eingetragen ist.
- Einstellungen › Datenbank und Peer-Synchronisation › **Dieses Gerät** zeigt PC-Name, vollqualifizierten Namen, IPv4-Adressen, Port und Fingerabdruck; „Fingerabdruck kopieren“ überträgt alle Angaben in die Zwischenablage.

### 4.3 Einrichtung
1. **Erster Client:** Einstellungen › Datenbank und Peer-Synchronisation › „Neues NEOS-Netz gründen“ (Administrator).
2. **Weitere Clients eintragen** (auf einem teilnehmenden Client, Administrator):
   - **„Client eintragen“**: PC-Namen eingeben › „PC-Name prüfen und Fingerabdruck abrufen“. NEOS zeigt die aufgelöste(n) Adresse(n), prüft, ob NEOS dort antwortet, und übernimmt den Fingerabdruck.
   - **„Mehrere PCs eintragen“**: Liste von PC-Namen (eine je Zeile) einfügen › „PC-Namen prüfen“. Alle Rechner werden parallel aufgelöst und abgefragt; Ergebnis je Rechner (nicht auflösbar / NEOS antwortet nicht / bereits eingetragen / Fingerabdruck). Eingetragen werden nur angehakte Rechner.
   - Den Fingerabdruck **immer** mit der Anzeige am jeweiligen Rechner vergleichen (Schutz vor vertauschten oder untergeschobenen Geräten).
3. Auf dem neuen Client „Einem bestehenden NEOS-Netz beitreten“ mit dem PC-Namen eines teilnehmenden Clients: Eine vollständige, geprüfte Kopie wird übernommen; der bisherige lokale Bestand wird vorher gesichert.
4. Alle Clients **gegenseitig** eintragen (jeder Client muss in jedem anderen eingetragen und freigegeben sein).
5. PC-Name, Port und Bezeichnung bleiben in der Tabelle „Eingetragene Clients“ direkt bearbeitbar (Doppelklick); jede Änderung wird protokolliert.
6. **„Alle prüfen“** testet alle Clients parallel: Namensauflösung (PC-Name → IP), Erreichbarkeit, Authentifizierung, gegenseitige Registrierung, Netzkennung und Version – mit konkreter Fehlerursache (z. B. „PC-Name nicht auflösbar“, „NEOS dort nicht geöffnet / Firewall“).

### 4.4 Netzwerk-/Firewall-Freigaben (durch die Klinik-IT)
| Richtung | Protokoll/Port | Zweck |
|---|---|---|
| eingehend | TCP **47120** (konfigurierbar) | Peer-Verbindungen anderer NEOS-Clients |
| ausgehend | TCP 47120 zu den eingetragenen Clients | Abgleich |

- Freigabe auf das interne Kliniknetz bzw. die Adressen der NEOS-Clients beschränken.
- **Namensauflösung:** Die PC-Namen der NEOS-Clients müssen untereinander auflösbar sein (DNS mit dynamischer Registrierung der Domänenrechner; Test: `Resolve-DnsName NR-ARZT-01` bzw. `ping NR-ARZT-01`).
- Die Windows-Firewall fragt beim ersten Start ggf. nach; die Freigabe für Benutzer ohne Administratorrechte muss durch die IT (z. B. per Gruppenrichtlinie für `NEOS.exe`) erfolgen.
- Statusleiste: Einzelplatz-/Peer-Betrieb, erreichbare Clients, nur lokal gespeicherte und noch nicht überall bestätigte Änderungen.

## 5. Datensicherung und Wiederherstellung
- Jeder Client sichert seine vollständige Kopie (inkl. noch nicht replizierter Änderungen) automatisch im eingestellten Intervall, solange NEOS geöffnet ist; jede Sicherung wird nach dem Schreiben geprüft. Vor Schemamigrationen und Wiederherstellungen erfolgt immer eine zusätzliche Sicherung.
- **Sicherungsziel:** ein von der Klinik-IT freigegebener, verschlüsselter, zugriffsbeschränkter und versionierter Speicherort (Einstellung „Sicherungsverzeichnis“). Die Replikation ersetzt keine Datensicherung.
- Wiederherstellung nur durch Administratoren. Im Peer-Betrieb erhält der wiederhergestellte Client eine neue Client-ID; neuere Änderungen anderer Clients werden beim nächsten Abgleich automatisch wieder übernommen.

## 6. Datenschutz
- Keine Übermittlung an externe Server, keine Telemetrie, keine automatische Aktualisierung über das Internet.
- Rollen- und Berechtigungskonzept (u. a. getrennte Rechte für aggregierte, pseudonymisierte und identifizierende Auswertungen/Exporte).
- Unveränderliches, je Client hash-verkettetes Änderungsprotokoll; personenbezogene Exporte werden protokolliert.
- Pseudonymisierte Exporte verwenden stabile projektbezogene Pseudonyme; die Zuordnungstabelle bleibt getrennt lokal gespeichert und wird nicht exportiert oder repliziert. Pseudonymisierte Daten bleiben personenbezogene Daten im Sinne der DSGVO.
- Temporäre Druckdateien werden nach zwei Tagen automatisch gelöscht.

## 7. Bekannte Einschränkungen (transparent)
| Bereich | Einschränkung |
|---|---|
| Verschlüsselung ruhender Daten | Keine anwendungsseitige Datenbankverschlüsselung. Schutz über die Betriebssystemverschlüsselung des freigegebenen Arbeitsplatzes (BitLocker/EFS) und Zugriffsrechte des Datenordners. |
| Sicherungen | geprüft, aber nicht anwendungsseitig verschlüsselt → nur auf freigegebenem, verschlüsseltem Speicherort ablegen. |
| Pseudonymtabelle | bewusst nicht repliziert (je Client lokal); gleiche Pseudonyme projektübergreifend nur innerhalb desselben Clients. |
| Konflikterkennung | über hybride logische Zeitstempel; nacheinander auf getrennten Clients ohne zwischenzeitlichen Abgleich vorgenommene Änderungen desselben Feldes werden ebenfalls als Konflikt aufbewahrt (eher zu viele als zu wenige Konflikte). |
| Aktualität | Ein global neuester Stand ist nur innerhalb des tatsächlich nachgewiesenen Abgleichstands garantiert; geschlossene/offline Clients erhalten Änderungen erst beim nächsten gemeinsamen Online-Zeitraum. |
| Code-Signatur | `NEOS.exe` und Installer sind nicht signiert → Windows SmartScreen kann warnen; Signatur mit klinikeigenem Zertifikat empfohlen. |
| Windows-Anmeldung | automatische Anmeldung über den Windows-Benutzernamen nur, wenn einem NEOS-Benutzer ausdrücklich zugeordnet. |

## 8. Durchgeführte und nicht durchgeführte Prüfungen
**Durchgeführt (automatisiert, ausschließlich fiktive Daten):**
- Build aller Projekte; Integrationstest (Bootstrap, Anmeldung, Kernfunktionen) unter Linux **und** im Release-Build auf Windows (GitHub Actions, windows-latest).
- PC-Namen: Bereinigung/Validierung (`\\NAME`, FQDN, IPv4/IPv6, ungültige Eingaben), Auflösung des eigenen PC-Namens, verständliche Meldung bei nicht auflösbaren Namen (Unit-Tests).
- Mehrknotentest mit 3 Clients, **adressiert über den PC-Namen** (Namensauflösung bei jedem Verbindungsaufbau): Netzgründung, Beitritt per Vollkopie, gegenseitige mTLS-Registrierung, gleichzeitige konkurrierende Änderungen und Löschungen über 30 s, transitive Weiterleitung, anschließender Nachlauf → **identischer fachlicher Datenstand (Digest) inkl. identischer Konfliktliste auf allen Clients, keine zurückgestellten Einträge**.
- Referenzdatensatz der Auswertungslogik (fiktiv, xUnit): keine Doppelzählung bei mehreren Prozeduren/Devices/Beteiligten, Alter zum Interventionszeitpunkt inkl. Geburtstagsgrenze, Device-Ein-/Ausschluss und Device-Kombinationen, Stichwortsuche (UND/ODER/NICHT, Phrase, Platzhalter), Deskriptivstatistik mit fehlenden Werten, Zählebenen (Intervention/Patient/Materialposition). Gesamt 25/25 Tests bestanden.
- Headless-Oberflächentest: Öffnen aller 11 Module, aller 17 Einstellungsabschnitte, aller Auswertungsansichten, Peer-Dialoge, Tastaturkürzel und Versionsinformationen ohne Laufzeitfehler, visuell geprüft bei **1600 × 940** und **1280 × 800** (Screenshots).

**Nicht durchgeführt (bei Inbetriebnahme durch Klinik/IT vorzunehmen):**
- Inbetriebnahmetest auf den Windows-10/11-Zielrechnern im Kliniknetz (Installer, Verknüpfungen, Firewall-Regel, DNS-Auflösung der PC-Namen, Virenschutz) – Checkliste: Abschnitt 4.3/4.4, „Alle prüfen“ muss für jeden Client „OK“ melden.
- Last-/Langzeittest mit > 3 Clients und > 100 000 Interventionen; Ausfallsimulation (Stromausfall, Netzunterbrechung während Vollkopie).
- Penetrationstest/Sicherheitsprüfung, Datenschutz-Folgenabschätzung, Barrierefreiheitsprüfung.
- Darstellung bei Windows-Anzeigeskalierung 125–200 % auf realer Hardware (headless nur 100 %).
- Fachliche Abnahme durch die Klinik für Neuroradiologie.

## 9. Fehlerdiagnose
- Einstellungen › Systeminformationen: Version, Schema, Peer-Protokoll, Datenbankgröße, Integritätsprüfung, Fehlerprotokoll (lokal, ohne Patientendaten; `Data/Logs`).
- Einstellungen › Konfliktübersicht und Datenqualität: offene Konflikte, zurückgestellte Synchronisationseinträge.
