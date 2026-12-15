# NEOS – Neuroradiologisches Organisations- und Ressourcen-System

Native Windows-Anwendung (Windows 10/11, 64 Bit) der Klinik für Neuroradiologie, Klinikum St. Georg Leipzig.
.NET 10 · Avalonia 11 · SQLite (lokal je Client) · dezentrale Peer-Synchronisation ohne Server.

> **Produktivbetrieb im Kliniknetz** (durch die Klinik-IT freigegeben): Clients kommunizieren direkt über ihre Windows-PC-Namen – ohne Server, Cloud, Internet oder Telemetrie. Schulungsbestände mit fiktiven Daten nur in getrennten Ordnern.

## Module
Übersicht · Tagesplanung · Monatsplanung · Interventionen · Patienten · Aufklärungen · Wochenplan · Dienstplanung · Aufgaben · Auswertungen · Einstellungen (inkl. Stammdaten, Benutzer/Rechte, Peer-Netz, Datensicherung, Änderungsprotokoll, Konfliktübersicht, Systeminformationen, Import, Freigabeinformationen).


## Bildschirmansichten

| | |
|---|---|
| ![Ersteinrichtung](docs/screenshots/00_setup_assistent.png) Ersteinrichtung | ![Übersicht](docs/screenshots/02_overview.png) Übersicht |
| ![Tagesplanung](docs/screenshots/03_day.png) Tagesplanung | ![Monatsplanung](docs/screenshots/04_month.png) Monatsplanung |
| ![Interventionen](docs/screenshots/05_interventions.png) Interventionen | ![Dienstplanung](docs/screenshots/09_duties.png) Dienstplanung |
| ![Auswertungen](docs/screenshots/20_analysis_results.png) Auswertungen | ![Diagramme](docs/screenshots/21_analysis_tab_charts.png) Diagramme |
| ![Peer-Netz](docs/screenshots/30_settings_peer.png) Peer-Netz per PC-Name | ![Mehrere PCs](docs/screenshots/32_peer_mehrere_pcs.png) Mehrere PCs eintragen |

Alle Ansichten: [`docs/screenshots`](docs/screenshots) bzw. `NEOS_Screenshots_<Version>.zip` im Release.

## Architektur
| Schicht | Inhalt |
|---|---|
| `src/NEOS.Core` | Datenmodell, Schema/Migrationen, Fachlogik (`NeosService`), Abfrage-Engine und Statistik (`Query`), Export (xlsx/csv/pdf), Replikation (`Sync`: Journal, HLC, feldweises LWW, Löschmarker, Konflikte, Versionsvektoren, mTLS-Peers) |
| `src/NEOS.App` | Avalonia-Oberfläche: Shell, Excel-artiges Tabellen-Control (`SheetGrid`), Module, Diagramme |
| `tools/NEOS.Setup` | Installer (Benutzerinstallation, Verknüpfungen, Update mit Datenerhalt, Deinstallation) |
| `tools/NEOS.SyncTest` | Mehrknoten-Konvergenztest der Peer-Replikation |
| `tools/NEOS.Screens` | Headless-Oberflächentest mit Screenshots |
| `tests/NEOS.Tests` | Integrationstest |

Kein zentraler Server, kein Hintergrunddienst, kein Internet, keine Telemetrie. Jeder Client hält eine vollständige lokale Replik und gleicht sich während der Laufzeit direkt (TLS 1.2/1.3, gegenseitige Zertifikatsprüfung per Fingerabdruck) mit allen eingetragenen Clients ab.

## Build
```bash
dotnet build src/NEOS.App
```
```bash
dotnet test tests/NEOS.Tests
```
Release-Artefakte (portable ZIP, Installer, Prüfsummen) für win-x64, self-contained:
```bash
tools/build-release.sh
```

## Dokumentation
- [Betriebs-, Installations- und IT-Hinweise inkl. Einschränkungen und Prüfstatus](docs/Benutzer-und-IT-Hinweise.md)
- Gestaltungsvorlagen: `docs/design/`
