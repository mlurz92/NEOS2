# NEOS – Neuroradiologisches Organisations- und Ressourcen-System

Native Windows-Anwendung (Windows 10/11, 64 Bit) der Klinik für Neuroradiologie, Klinikum St. Georg Leipzig.
.NET 10 · Avalonia 11 · SQLite (lokal je Client) · dezentrale Peer-Synchronisation ohne Server.

> **Testbetrieb:** Bis zur Sicherheitsprüfung und schriftlichen Freigabe durch die Klinik-IT ausschließlich fiktive Patientendaten verwenden.

## Module
Übersicht · Tagesplanung · Monatsplanung · Interventionen · Patienten · Aufklärungen · Wochenplan · Dienstplanung · Aufgaben · Auswertungen · Einstellungen (inkl. Stammdaten, Benutzer/Rechte, Peer-Netz, Datensicherung, Änderungsprotokoll, Konfliktübersicht, Systeminformationen, Import, Freigabeinformationen).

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
