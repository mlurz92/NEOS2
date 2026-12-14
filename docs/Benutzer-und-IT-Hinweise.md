# NEOS – Betriebs-, Installations- und IT-Hinweise

**NEOS – Neuroradiologisches Organisations- und Ressourcen-System**
Klinik für Neuroradiologie · Klinikum St. Georg Leipzig · Version 1.0.0

> **TESTBETRIEB.** Bis zur erfolgreichen Sicherheitsprüfung und schriftlichen Freigabe durch die zuständige Klinik-IT sowie zur fachlichen Abnahme dürfen **ausschließlich fiktive Patientendaten** verwendet werden. Ein Produktivbetrieb ohne diese Freigabe ist nicht zulässig. Test- und Produktivdatenbestände sind vollständig getrennt zu halten (eigener Programm-/Datenordner, eigenes Peer-Netz).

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

## 3. Erststart und Zugangsdaten
- Beim ersten Start wird die Datenbank angelegt. Die Erststart-Zugangsdaten werden **zufällig erzeugt und nur einmal angezeigt** (keine im Quellcode hinterlegten Zugangsdaten). Das Administratorpasswort muss bei der ersten Anmeldung geändert werden.
- Im Testbetrieb werden zusätzlich fiktive Testbenutzer (arzt, planung, auswertung, export, lesen) und fiktive Demodaten angelegt. Steuerung in `NEOS.config.json`: `DemoDataOnFirstStart`, `TestUsersOnFirstStart` (für einen späteren Produktivdatenbestand beide auf `false`).
- Passwörter werden mit PBKDF2-SHA256 gespeichert; nach 5 Fehlversuchen innerhalb von 15 min wird das Konto an diesem Client für 5 min gesperrt (jeder Fehlversuch wird protokolliert); die Sitzung sperrt nach einstellbarer Inaktivität (Standard 30 min).

## 4. Dezentraler Peer-Betrieb (kein Server)

### 4.1 Prinzip
- Jeder Client hält eine **vollständige lokale Kopie** der gemeinsamen Datenbank und arbeitet auch ohne Netzwerk uneingeschränkt.
- Während NEOS geöffnet ist, gleichen sich die Clients **direkt** untereinander ab (beim Start, laufend, nach Wiederverbindung). Nach vollständigem Beenden findet **keine** Kommunikation statt.
- Es gibt keinen zentralen NEOS-Server, Datenbankserver, Relay oder Hintergrunddienst.
- Transport: TCP mit **TLS 1.2/1.3** und **gegenseitiger Geräteauthentifizierung** (selbst erzeugtes Gerätezertifikat je Client, Prüfung über den SHA-256-Fingerabdruck). Nur ausdrücklich eingetragene und freigegebene Clients werden akzeptiert.
- Änderungen werden als Journal (hybride logische Uhr, feldweise Versionen) übertragen und deterministisch zusammengeführt. Gleichzeitige Änderungen desselben Feldes werden als **Konflikt** mit beiden Werten, Herkunft und Zeitstempel aufbewahrt, auf allen Clients identisch angezeigt und durch berechtigte Benutzer protokolliert aufgelöst (Einstellungen › Konfliktübersicht).
- Löschungen werden über Löschmarker repliziert; eine spätere Neuanlage desselben Datensatzes wird deterministisch behandelt.
- Clients mit abweichendem Datenbankschema bzw. Protokoll tauschen keine Daten aus; ihre Änderungen bleiben lokal erhalten und werden nach der Aktualisierung übertragen.

### 4.2 Einrichtung
1. **Erster Client:** Einstellungen › Datenbank und Peer-Synchronisation › „Neues NEOS-Netz gründen“ (Administrator). Der lokale Datenbestand wird Ausgangsstand.
2. **Jeder weitere Client:** Bezeichnung, Rechnername, Port und Fingerabdruck des neuen Geräts (Anzeige in derselben Ansicht) auf einem teilnehmenden Client unter „Client eintragen“ hinterlegen.
3. Auf dem neuen Client „Einem bestehenden NEOS-Netz beitreten“: Eine vollständige, geprüfte Kopie wird übernommen; der bisherige lokale Bestand wird vorher gesichert.
4. Alle Clients **gegenseitig** eintragen (jeder Client muss in jedem anderen eingetragen und freigegeben sein). Fingerabdrücke stets über einen zweiten Kanal vergleichen.
5. „Alle prüfen“ testet Erreichbarkeit, gegenseitige Registrierung und Authentifizierung.

### 4.3 Netzwerk-/Firewall-Freigaben (durch die Klinik-IT)
| Richtung | Protokoll/Port | Zweck |
|---|---|---|
| eingehend | TCP **47120** (konfigurierbar) | Peer-Verbindungen anderer NEOS-Clients |
| ausgehend | TCP 47120 zu den eingetragenen Clients | Abgleich |

- Freigabe auf das interne Kliniknetz bzw. die Adressen der NEOS-Clients beschränken.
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
**Durchgeführt (automatisiert, Linux-Buildumgebung, ausschließlich fiktive Daten):**
- Build aller Projekte; Integrationstest (Bootstrap, Anmeldung, Kernfunktionen).
- Mehrknotentest mit 3 Clients: Netzgründung, Beitritt per Vollkopie, gegenseitige mTLS-Registrierung, gleichzeitige konkurrierende Änderungen und Löschungen über 30 s, transitive Weiterleitung, anschließender Nachlauf → **identischer fachlicher Datenstand (Digest) inkl. identischer Konfliktliste auf allen Clients, keine zurückgestellten Einträge**.
- Headless-Oberflächentest: Öffnen aller 11 Module, aller Einstellungsabschnitte und aller Auswertungsansichten ohne Laufzeitfehler (Screenshots).

**Nicht durchgeführt (vor Produktivfreigabe erforderlich):**
- Test auf Windows-10/11-Zielrechnern der Klinik (inkl. Installer, Verknüpfungen, Firewall, Proxy, Virenschutz).
- Last-/Langzeittest mit > 3 Clients und > 100 000 Interventionen; Ausfallsimulation (Stromausfall, Netzunterbrechung während Vollkopie).
- Penetrationstest/Sicherheitsprüfung, Datenschutz-Folgenabschätzung, Barrierefreiheitsprüfung.
- Fachliche Abnahme durch die Klinik für Neuroradiologie.

## 9. Fehlerdiagnose
- Einstellungen › Systeminformationen: Version, Schema, Peer-Protokoll, Datenbankgröße, Integritätsprüfung, Fehlerprotokoll (lokal, ohne Patientendaten; `Data/Logs`).
- Einstellungen › Konfliktübersicht und Datenqualität: offene Konflikte, zurückgestellte Synchronisationseinträge.
