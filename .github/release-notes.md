**NEOS 1.0.0** – Neuroradiologisches Organisations- und Ressourcen-System (Windows 10/11, 64 Bit)

> **Testbetrieb:** Bis zur Sicherheitsprüfung und schriftlichen Freigabe durch die Klinik-IT sowie zur fachlichen Abnahme ausschließlich fiktive Patientendaten verwenden.

### Downloads
| Datei | Beschreibung |
|---|---|
| `NEOS-Setup-1.0.0.exe` | Installer: Benutzerinstallation ohne Administratorrechte, Desktop- und Startmenü-Verknüpfung, Update mit Datenerhalt, Deinstallation. Unbeaufsichtigt: `/S [/D=Ziel] [/nodesktop]` |
| `NEOS_Portable_1.0.0_win-x64.zip` | Portable Version: entpacken, `NEOS.exe` starten |
| `SHA256SUMS.txt` | Prüfsummen |

Keine .NET-Installation erforderlich (self-contained). Kein Server, kein Hintergrunddienst, kein Internet, keine Telemetrie.

### Erststart
Die Erststart-Zugangsdaten werden zufällig erzeugt und **einmalig** angezeigt; das Administratorpasswort muss bei der ersten Anmeldung geändert werden.

### Peer-Betrieb
Eingehender TCP-Port 47120 (konfigurierbar) muss für den Peer-Betrieb von der Klinik-IT freigegeben werden. Einrichtung: Einstellungen › Datenbank und Peer-Synchronisation.

### Bekannte Einschränkungen
Keine anwendungsseitige Datenbank-/Sicherungsverschlüsselung (Betriebssystemverschlüsselung erforderlich), EXE/Installer nicht code-signiert (SmartScreen-Hinweis möglich), nicht auf Windows-Zielrechnern der Klinik getestet. Vollständige Liste: `LIESMICH.md` bzw. `docs/Benutzer-und-IT-Hinweise.md`.
