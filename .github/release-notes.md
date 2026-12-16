**NEOS 1.2.0** – Neuroradiologisches Organisations- und Ressourcen-System (Windows 10/11, 64 Bit)

> **Produktivbetrieb im Kliniknetz** – durch die Klinik-IT freigegeben. Clients kommunizieren direkt über ihre Windows-PC-Namen (TLS 1.2/1.3, gegenseitige Geräteauthentifizierung). Kein Server, keine Cloud, kein Internet, keine Telemetrie.

### Neu in 1.2.0
- **Stammdaten › Mitarbeiter:** Funktion jetzt als Auswahlliste inkl. **Chefarzt / Chefärztin**, Kommissarischer Chefarzt/Kommissarische Chefärztin, Leitender Oberarzt/Leitende Oberärztin, Oberarzt/Oberärztin, Funktionsoberarzt/-ärztin, Facharzt/Fachärztin, Assistenzarzt/-ärztin, Arzt/Ärztin in Weiterbildung, MTR/MTRA/Leitende MTR, Pflege, Pflegefachkraft Angiographie, Sekretariat, Medizinphysik, Studienassistenz (eigene Bezeichnungen bleiben möglich). Benutzer › Funktion ebenfalls als Auswahl.
- **Wochenplanvorlage exakt nach Pflichtenheft 15.3/15.4:** Dienstarzt NRAD (2718) und sechs frei beschriftbare Zeilen „Sonstiges“; Schulungsbestand mit gefülltem Wochenplan der aktuellen und folgenden Woche.
- **Deutsche Zeitstempel und Begriffe überall:** `TT.MM.JJJJ hh:mm:ss` in Änderungsprotokoll, Benutzerliste, Termindetails, Peer-Liste, Sicherungen, Konflikten, gespeicherten Abfragen; Aktionen („angelegt“, „geändert“, „Anmeldung“ …) und Bereiche („Termine/Interventionen“, „Benutzer“ …) statt technischer Namen, auch im Protokollfilter.
- **Adaptive Oberfläche:** Tabellen verteilen Platz gleichmäßig auf breite Textspalten, Überschriften bleiben lesbar; Wochenplan passt auch bei 1280 × 800 vollständig auf den Bildschirm; Kennzahl-Kacheln der Auswertungen ordnen sich ein- oder zweizeilig an; Stichwortsuche bleibt auch bei eingeklapptem Filterbereich bedienbar.
- **Darstellungskorrekturen:** aktiver Stammdaten-Reiter lesbar, Symbolspalten zeigen Zeilensymbole, Dienstmatrix zeigt Konflikte als rote Zelle mit vollständigem Tooltip, Diagrammlegenden mit Anzahl und Anteil, leere Textfarbe ohne Farbfläche, Filterleisten umbrechen sauber.
- **Tests:** Referenzdatensatz der Auswertungslogik (Doppelzählung, Alter zum Interventionszeitpunkt, Device-Bedingungen, Stichwortsuche, Deskriptivstatistik, Zählebenen) – 25/25 bestanden.
- **README** vollständig neu als ausführliche Anwendungsbeschreibung.

### Downloads
| Datei | Beschreibung |
|---|---|
| `NEOS-Setup-1.2.0.exe` | Installer: Benutzerinstallation ohne Administratorrechte, Desktop- und Startmenü-Verknüpfung, Update mit Datenerhalt, Deinstallation. Unbeaufsichtigt: `/S [/D=Ziel] [/nodesktop]` |
| `NEOS_Portable_1.2.0_win-x64.zip` | Portable Version: entpacken, `NEOS.exe` starten |
| `NEOS_Screenshots_1.2.0.zip` | Alle Bildschirmansichten (Module, Auswertungen, Einstellungen, Peer-Netz, Ersteinrichtung) |
| `SHA256SUMS.txt` | Prüfsummen |

### Aktualisierung von 1.1.0
Installer ausführen (oder Programmdateien der portablen Version ersetzen). Datenordner `Data` und `NEOS.config.json` bleiben erhalten; alle Clients im Netz auf dieselbe Version bringen.

### Bekannte Einschränkungen
Keine anwendungsseitige Datenbank-/Sicherungsverschlüsselung (BitLocker/EFS erforderlich), EXE/Installer nicht code-signiert (SmartScreen-Hinweis möglich), Inbetriebnahmetest auf den Klinik-Zielrechnern, Last- und Penetrationstest durch Klinik/IT. Vollständige Liste: `LIESMICH.md` bzw. `docs/Benutzer-und-IT-Hinweise.md`.
