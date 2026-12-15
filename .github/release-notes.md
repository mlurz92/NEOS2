**NEOS 1.1.0** – Neuroradiologisches Organisations- und Ressourcen-System (Windows 10/11, 64 Bit)

> **Produktivbetrieb im Kliniknetz** – durch die Klinik-IT freigegeben. Clients kommunizieren direkt über ihre Windows-PC-Namen (TLS 1.2/1.3, gegenseitige Geräteauthentifizierung). Kein Server, keine Cloud, kein Internet, keine Telemetrie.

### Neu in 1.1.0
- **Ersteinrichtungs-Assistent:** „Neues NEOS-Netz – Produktivbetrieb“ (leere Datenbank, nur Administrator, keine fiktiven Daten), „Bestehendem Netz beitreten“ oder getrennter Schulungs-/Testbestand.
- **Peer-Adressierung per PC-Name:** Namensauflösung bei jedem Verbindungsaufbau (IP-Wechsel/DHCP unkritisch), IPv4 bevorzugt, alle Adressen werden versucht; Eingaben wie `\\NR-ARZT-01` oder FQDN werden bereinigt und geprüft.
- **Einstellungen › Datenbank und Peer-Synchronisation:** PC-Name, vollqualifizierter Name und IPv4-Adressen dieses Geräts; „Client eintragen“ mit *PC-Name prüfen und Fingerabdruck abrufen*; **„Mehrere PCs eintragen“** (Liste von PC-Namen, parallele Prüfung, Ergebnis je Rechner, Eintragung nur nach Bestätigung); PC-Name/Port direkt in der Tabelle bearbeitbar.
- **Diagnose:** „Alle prüfen“ parallel mit konkreter Ursache (PC-Name nicht auflösbar · NEOS antwortet nicht/Firewall · Fingerabdruck · nicht gegenseitig eingetragen · Version).
- Dokumentation für Inbetriebnahme im Kliniknetz (DNS, Firewall, Verteilung mit vorbereiteter `NEOS.config.json`).
- Umfangreiche UI/UX-Screenshots (`NEOS_Screenshots_1.1.0.zip`).

### Downloads
| Datei | Beschreibung |
|---|---|
| `NEOS-Setup-1.1.0.exe` | Installer: Benutzerinstallation ohne Administratorrechte, Desktop- und Startmenü-Verknüpfung, Update mit Datenerhalt, Deinstallation. Unbeaufsichtigt: `/S [/D=Ziel] [/nodesktop]` |
| `NEOS_Portable_1.1.0_win-x64.zip` | Portable Version: entpacken, `NEOS.exe` starten |
| `NEOS_Screenshots_1.1.0.zip` | Alle Bildschirmansichten (Module, Auswertungen, Einstellungen, Peer-Netz, Ersteinrichtung) |
| `SHA256SUMS.txt` | Prüfsummen |

### Inbetriebnahme (Kurzfassung)
1. Erster Rechner: Assistent › „Neues NEOS-Netz“ › als Administrator anmelden (Passwort wird einmalig angezeigt und muss geändert werden) › Einstellungen › Datenbank und Peer-Synchronisation › „Neues NEOS-Netz gründen“.
2. Weitere Rechner: Assistent › „Bestehendem NEOS-Netz beitreten“; auf dem ersten Rechner per **PC-Name** eintragen, dann auf dem neuen Rechner beitreten.
3. Eingehender TCP-Port **47120** (konfigurierbar) im Kliniknetz freigeben; PC-Namen müssen per DNS auflösbar sein.

### Bekannte Einschränkungen
Keine anwendungsseitige Datenbank-/Sicherungsverschlüsselung (BitLocker/EFS erforderlich), EXE/Installer nicht code-signiert (SmartScreen-Hinweis möglich), Inbetriebnahmetest auf den Klinik-Zielrechnern durch die IT. Vollständige Liste: `LIESMICH.md` bzw. `docs/Benutzer-und-IT-Hinweise.md`.
