<div align="center">

<img src="src/NEOS.App/Assets/neos_logo_icon.png" alt="NEOS" width="96"/>

# NEOS
### Neuroradiologisches Organisations- und Ressourcen-System

**Klinik für Neuroradiologie · Klinikum St. Georg Leipzig**

*Effizient planen. Sicher behandeln. Gemeinsam handeln.*

Native Windows-Anwendung (Windows 10/11, 64 Bit) · .NET 10 · Avalonia 11 · SQLite · dezentrale Peer-Synchronisation **ohne Server**

Version **1.2.0**

</div>

---

> **Produktivbetrieb im Kliniknetz.** Die dezentrale Peer-Architektur und der Betrieb im klinikeigenen Netzwerk sind durch die Klinik-IT freigegeben. Alle NEOS-Clients kommunizieren **direkt untereinander über ihre Windows-PC-Namen** – ohne zentralen Server, ohne Cloud, ohne Internet, ohne Telemetrie. Schulungs- und Testbestände mit ausschließlich fiktiven Daten werden in getrennten Ordnern geführt und sind überall sichtbar als **TESTBETRIEB** gekennzeichnet.

---

## Inhaltsverzeichnis

1. [Was NEOS ist](#1-was-neos-ist)
2. [Bildschirmansichten](#2-bildschirmansichten)
3. [Design-Philosophie und Bedienkonzept](#3-design-philosophie-und-bedienkonzept)
4. [Programmfenster: Kopfbereich, Navigation, Statusleiste](#4-programmfenster-kopfbereich-navigation-statusleiste)
5. [Das Tabellen-Control „SheetGrid“ – Bedienung wie Excel](#5-das-tabellen-control-sheetgrid--bedienung-wie-excel)
6. [Module im Detail](#6-module-im-detail)
   - 6.1 [Übersicht](#61-übersicht) · 6.2 [Tagesplanung](#62-tagesplanung) · 6.3 [Monatsplanung](#63-monatsplanung) · 6.4 [Interventionen](#64-interventionen) · 6.5 [Termin- und Interventionsdetails](#65-termin--und-interventionsdetails) · 6.6 [Patienten](#66-patienten) · 6.7 [Aufklärungen](#67-aufklärungen) · 6.8 [Wochenplan](#68-wochenplan) · 6.9 [Dienstplanung](#69-dienstplanung) · 6.10 [Aufgaben](#610-aufgaben) · 6.11 [Auswertungen](#611-auswertungen) · 6.12 [Einstellungen](#612-einstellungen)
7. [Benutzer, Rollen und Berechtigungen](#7-benutzer-rollen-und-berechtigungen)
8. [Dezentraler Peer-Betrieb über PC-Namen](#8-dezentraler-peer-betrieb-über-pc-namen)
9. [Ersteinrichtung, Installation und Aktualisierung](#9-ersteinrichtung-installation-und-aktualisierung)
10. [Datensicherung und Wiederherstellung](#10-datensicherung-und-wiederherstellung)
11. [Datenschutz und Informationssicherheit](#11-datenschutz-und-informationssicherheit)
12. [Drucken und Exportieren](#12-drucken-und-exportieren)
13. [Tastaturkürzel](#13-tastaturkürzel)
14. [Architektur und Projektstruktur](#14-architektur-und-projektstruktur)
15. [Build, Tests und Release](#15-build-tests-und-release)
16. [Durchgeführte und nicht durchgeführte Prüfungen](#16-durchgeführte-und-nicht-durchgeführte-prüfungen)
17. [Bekannte Einschränkungen](#17-bekannte-einschränkungen)
18. [Weiterführende Dokumentation](#18-weiterführende-dokumentation)

---

## 1. Was NEOS ist

NEOS ist das gemeinsame Arbeitswerkzeug der Klinik für Neuroradiologie für **Planung, Dokumentation, Organisation und Auswertung** des klinischen Alltags. Es ersetzt verteilte Excel-Listen, Papierpläne und Insellösungen durch **eine** Anwendung, die sich trotzdem genau so schnell bedienen lässt wie Excel.

| Aufgabe | Abgedeckt durch |
|---|---|
| Tages- und Monatsplanung von DSA, CT, MRT und weiteren Arbeitsbereichen | Übersicht, Tagesplanung, Monatsplanung |
| Planung und Dokumentation neuroradiologischer Interventionen inkl. Prozeduren, Beteiligten, Material und Devices | Interventionen, Termin- und Interventionsdetails |
| Patientenbezogene Historie, Fälle, Dublettenzusammenführung | Patienten |
| Aufklärungsplanung und fehlende Aufklärungen | Aufklärungen |
| Ärztlicher Wochenplan im gewohnten Excel-Layout (A4 quer) | Wochenplan |
| Dienstplanung inkl. Dienstlinien (z. B. 24/7-Hintergrunddienst), Abwesenheiten, Konfliktprüfung | Dienstplanung |
| Klinikinterne Aufgaben mit Fristen, Wiedervorlage, Wiederholung | Aufgaben |
| Wissenschaftliche und organisatorische Auswertungen, Statistik, Diagramme, Berichte, Exporte | Auswertungen |
| Stammdaten, Benutzer, Rechte, Peer-Netz, Sicherung, Protokoll, Konflikte, Import | Einstellungen |

**Grundprinzipien**

- **Native Windows-Anwendung** – keine Browser-, Server- oder Datenbankinstallation; .NET-Laufzeit, Grafik- und Datenbankbibliotheken sind integriert (self-contained).
- **Jeder Arbeitsplatz hat die vollständige Datenbank lokal** und arbeitet auch bei Netzwerkausfall uneingeschränkt weiter.
- **Peer-to-Peer-Abgleich** direkt zwischen den geöffneten NEOS-Clients über die Windows-PC-Namen, verschlüsselt (TLS 1.2/1.3) und gegenseitig authentifiziert.
- **Keine Daten verlassen das Kliniknetz** – keine Cloud, kein Internet, keine Telemetrie, keine automatischen Online-Updates.
- **Nichts geht still verloren** – gleichzeitige Änderungen desselben Feldes werden als Konflikt mit beiden Werten aufbewahrt; Löschungen werden über Löschmarker repliziert; jede Änderung landet im unveränderlichen Änderungsprotokoll.

---

## 2. Bildschirmansichten

Alle Aufnahmen stammen aus dem Schulungsbestand mit **ausschließlich fiktiven** Patienten, Mitarbeitern und Benutzern (Auflösung 1600 × 940). Vollständige Sammlung: [`docs/screenshots`](docs/screenshots) bzw. `NEOS_Screenshots_<Version>.zip` im jeweiligen Release.

| | |
|---|---|
| ![Ersteinrichtung](docs/screenshots/00_setup_assistent.png) **Ersteinrichtung** – Betriebsart wählen | ![Anmeldung](docs/screenshots/00_login.png) **Anmeldung** |
| ![Übersicht](docs/screenshots/02_overview.png) **Übersicht** – Arbeitsbereichskarten und Aufklärungen des Tages | ![Tagesplanung](docs/screenshots/03_day.png) **Tagesplanung** – Bereiche getrennt, Konfliktleiste |
| ![Monatsplanung](docs/screenshots/04_month.png) **Monatsplanung** – Kalender mit Feiertagen, Drag-and-drop | ![Interventionen](docs/screenshots/05_interventions.png) **Interventionen** – Reiter, Statusübersicht, nächste Eingriffe |
| ![Patienten](docs/screenshots/06_patients.png) **Patienten** – Suche und Liste | ![Aufklärungen](docs/screenshots/07_consents.png) **Aufklärungen** – inkl. fehlender Aufklärungen |
| ![Wochenplan](docs/screenshots/08_weekplan.png) **Wochenplan** – farbige Zeilen wie die Excel-Vorlage | ![Dienstplanung](docs/screenshots/09_duties.png) **Dienstplanung** – Dienstlinien, Abwesenheiten, Hinweise |
| ![Aufgaben](docs/screenshots/10_tasks.png) **Aufgaben** – Priorität, Frist, Wiedervorlage | ![Auswertungen](docs/screenshots/11_analysis.png) **Auswertungen** – Filter, Kennzahlen, Ergebnisse |
| ![Diagramme](docs/screenshots/21_analysis_tab_charts.png) **Diagramme** | ![Statistik](docs/screenshots/22_analysis_page_stats.png) **Statistik & Kennzahlen** |
| ![Berichte](docs/screenshots/22_analysis_page_reports.png) **Berichte** – Vorlagen und Abschnitte | ![Gespeicherte Abfragen](docs/screenshots/22_analysis_page_saved.png) **Gespeicherte Abfragen** |
| ![Stammdaten Mitarbeiter](docs/screenshots/30_settings_masterdata_staff.png) **Stammdaten › Mitarbeiter** – Funktion inkl. Chefarzt/Chefärztin | ![Benutzer](docs/screenshots/30_settings_users.png) **Benutzer und Berechtigungen** |
| ![Peer-Netz](docs/screenshots/30_settings_peer.png) **Datenbank und Peer-Synchronisation** | ![Mehrere PCs](docs/screenshots/32_peer_mehrere_pcs.png) **Mehrere PCs per PC-Name eintragen** |
| ![Client eintragen](docs/screenshots/31_peer_client_eintragen.png) **Client eintragen** – PC-Name prüfen, Fingerabdruck abrufen | ![Datensicherung](docs/screenshots/30_settings_backup.png) **Datensicherung und Wiederherstellung** |
| ![Änderungsprotokoll](docs/screenshots/30_settings_audit.png) **Änderungsprotokoll** – hash-verkettet | ![Systeminformationen](docs/screenshots/30_settings_system.png) **Systeminformationen und Fehlerdiagnose** |
| ![Tastaturkürzel](docs/screenshots/40_tastaturkuerzel.png) **Tastaturkürzel** | ![Über NEOS](docs/screenshots/41_ueber_neos.png) **Über NEOS / Versionsinformationen** |

Weitere Aufnahmen: [Start](docs/screenshots/01_start.png) · [Einstellungen allgemein](docs/screenshots/30_settings_general.png) · [Stammdaten Stationen](docs/screenshots/30_settings_masterdata.png) · [Arbeitsbereiche](docs/screenshots/30_settings_workareas.png) · [Tabellen und Spalten](docs/screenshots/30_settings_tables.png) · [Interventionsdatenfelder](docs/screenshots/30_settings_fields.png) · [Material- und Device-Stammdaten](docs/screenshots/30_settings_material.png) · [Wochenplanvorlagen](docs/screenshots/30_settings_weekplan.png) · [Dienstplanung (Einstellungen)](docs/screenshots/30_settings_duties.png) · [Druck und Export](docs/screenshots/30_settings_print.png) · [Konfliktübersicht](docs/screenshots/30_settings_conflicts.png) · [Datenimport](docs/screenshots/30_settings_import.png) · [Freigabeinformationen](docs/screenshots/30_settings_release.png) · [Ergebnisse](docs/screenshots/20_analysis_results.png) · [Statistik-Reiter](docs/screenshots/21_analysis_tab_stats.png)

---

## 3. Design-Philosophie und Bedienkonzept

NEOS ist für Menschen gebaut, die zwischen Angiographie, CT-Befundung, Telefon und Visite **in Sekunden** etwas eintragen oder nachsehen müssen. Daraus folgen die Gestaltungsprinzipien:

### 3.1 „So schnell wie Excel – aber mit Struktur“
- **Direkt in die Zelle tippen.** Kein Bearbeitungsdialog, kein „Übernehmen“-, kein „Speichern“-Knopf. Jede Eingabe wird beim Verlassen der Zelle **sofort automatisch gespeichert** (Statusleiste: „Automatische Speicherung aktiv“).
- **Freie Neuanlage-Zeile** am Tabellenende („+ Neuer Eintrag – hier direkt eintippen …“): Einfach losschreiben, die Zeile wird angelegt.
- **Kopieren/Einfügen kompatibel zu Excel** (auch Blöcke mehrerer Zellen), Rückgängig/Wiederholen anwendungsweit.
- **Auswahllisten mit Autovervollständigung in der Zelle** (Stationen, Status, Personal, Untersuchungen …) – Freitext bleibt dort möglich, wo es fachlich sinnvoll ist.

### 3.2 Klinische Lesbarkeit
- **Farbcodierung mit Bedeutung:** Stationen als farbige Pillen (Stroke rot, NCH gelb, Intensiv blau, Onko grün, Neuro violett …) und als farbiger **Stationsbalken** am linken Zeilenrand; Status als Pillen (geplant, bestätigt, läuft, offen, erledigt, verschoben, abgesagt). Alle Farben sind in den Stammdaten pflegbar, inklusive Vorschau der Schriftfarbe auf der Hintergrundfarbe.
- **Konflikte springen ins Auge:** Überschneidungen (z. B. „Dr. K. gleichzeitig in DSA und CT“) erscheinen als bernsteinfarbene **Konfliktleiste** über der Planung und als hinterlegte Zeilen mit Warnsymbol.
- **Überfälliges ist rot**, Notfälle sind rot markiert, abgesagte Termine werden ausgegraut/durchgestrichen.
- **Deutsche Formate überall:** Datum `TT.MM.JJJJ`, Zeitstempel `TT.MM.JJJJ hh:mm:ss`, Tausendertrennzeichen, deutsche Feiertage (Sachsen), ISO-Kalenderwochen.
- **Fachliche statt technischer Begriffe:** Änderungsprotokoll zeigt „angelegt / geändert / Anmeldung / Erstbefüllung“ und „Termine/Interventionen, Patienten, Benutzer“ statt interner Tabellen- oder Aktionsnamen.

### 3.3 Ruhige, hochwertige Optik
- **Corporate-Farbwelt** Navy `#0B2A5B` / Klinikblau `#1F5FA8` mit Verlaufs-Kopfbändern auf den Karten, weiße Arbeitsflächen auf hellblauem Grund.
- **Schrift Inter** (eingebettet, unabhängig von installierten Systemschriften), klare typografische Hierarchie (Kartentitel 17 pt fett, Tabellen 13 pt).
- **Original-NEOS-Logo** (Gehirn-Symbol) im Kopf, als Fenster-/Taskleisten-Icon, auf der Desktop-Verknüpfung und in Ausdrucken.
- **Dezente Animationen:** weiche Übergänge beim Modulwechsel, Hover-Zustände, einblendende Hinweis-Toasts (unten rechts, schließbar), animiertes Neuro-Motiv in der Navigationsleiste.
- **Karten mit blauem Kopfband** für jeden Funktionsblock, mit Symbol, Titel, Kennzahlen (z. B. „3 Termine · 3 Interventionen · 2 ITN · 7 h 00 min geplant“) und Aktionsknöpfen rechts.

### 3.4 Übersichtlich auf jedem Bildschirm
- **Adaptive Tabellen:** Breite Textspalten (Bemerkung, Beschreibung) geben bei schmalen Fenstern zuerst Platz ab, kompakte Spalten (Datum, Zeit, Status) bleiben unverändert lesbar; Spaltenüberschriften werden nie unter ihre Textbreite gestaucht. Erst wenn das nicht reicht, erscheint eine horizontale Bildlaufleiste.
- **Wochenplan vollständig auf einem Bildschirm** auch bei 1280 × 800: Tagesspalten teilen sich die Breite gleichmäßig, Zellen brechen mehrzeilig um.
- **Kennzahl-Kacheln** in den Auswertungen ordnen sich je nach Fensterbreite einzeilig oder zweizeilig an.
- **Filterleisten umbrechen** sauber in eine zweite Zeile, statt Bedienelemente abzuschneiden; die Hauptaktion „Abfrage ausführen“ ist in den Auswertungen fest unter dem scrollbaren Filterbereich verankert.
- **Schriftgröße** global einstellbar (Einstellungen › Allgemein › Schriftgröße).
- Geprüft bei **1600 × 940** und **1280 × 800**.

### 3.5 Sicherheit, die nicht im Weg steht
- Automatische **Windows-Anmeldung**, wenn einem NEOS-Benutzer die Windows-Kennung ausdrücklich zugeordnet ist.
- **Automatische Bildschirmsperre** nach einstellbarer Inaktivität (Standard 30 min), manuelles Sperren mit **Strg+L**.
- **Rechte wirken unsichtbar:** Knöpfe und Bearbeitbarkeit erscheinen nur, wenn die Berechtigung besteht; schreibgeschützte Bereiche sind gekennzeichnet („Stammdaten werden für alle Clients gemeinsam gepflegt.“).

---

## 4. Programmfenster: Kopfbereich, Navigation, Statusleiste

### 4.1 Kopfbereich
| Element | Inhalt / Funktion |
|---|---|
| Logo + Titel | NEOS-Logo, „Neuroradiologisches Organisations- und Ressourcen-System“, „Klinik für Neuroradiologie \| Klinikum St. Georg Leipzig“ (Klinikbezeichnung in den Einstellungen pflegbar) |
| Leitsatz | *Effizient planen. Sicher behandeln. Gemeinsam handeln.* |
| Datum | „Heute“ mit Wochentag und ausgeschriebenem Datum |
| Benutzermenü | Name und Funktion des angemeldeten Benutzers; Menü: **Passwort ändern …**, **Bildschirm sperren (Strg+L)**, **Abmelden**, **Tastaturkürzel**, **Über NEOS / Versionsinformationen** |

### 4.2 Navigationsleiste (links)
Übersicht · Tagesplanung · Monatsplanung · Interventionen · Patienten · Aufklärungen · Wochenplan · Dienstplanung · Aufgaben · Auswertungen · Einstellungen – jeweils mit Symbol, aktiver Eintrag hervorgehoben. Module ohne Berechtigung werden nicht angeboten. Wechsel auch per **Strg+1 … Strg+9, Strg+0**. Das Startmodul nach der Anmeldung ist einstellbar.

### 4.3 Statusleiste (unten)
| Bereich | Beispiel |
|---|---|
| Betriebsart / Peer-Status | „Einzelplatzbetrieb · vollständige lokale Datenbank · kein Peer-Netz eingerichtet“ bzw. „Peer-Netz · 3/4 Clients erreichbar · 12 Änderung(en) noch nicht überall bestätigt · letzter Abgleich 08:21:28“ bzw. „OFFLINE – kein Client erreichbar (0/4) · lokale Speicherung“ |
| Speicherung | „Automatische Speicherung aktiv“ mit grünem Häkchen |
| Version / Datenmodus | „NEOS 1.2.0 · TESTBETRIEB – nur fiktive Patientendaten“ (orange) im Schulungsbestand |

### 4.4 Hinweise (Toasts)
Kurze, farbcodierte Meldungen unten rechts (Information, Erfolg, Warnung, Fehler), z. B. „Aufgaben: 2 überfällig“, „3 Termin(e) verschoben → 18.12.2026 · DSA“, „Kopiert – Zwischenablage nach Übertragung leeren.“ Fehlermeldungen sind verständlich formuliert und nennen die Ursache (z. B. Bearbeitungskonflikt mit Name des anderen Benutzers).

---

## 5. Das Tabellen-Control „SheetGrid“ – Bedienung wie Excel

Alle Listen in NEOS (Planung, Patienten, Aufgaben, Stammdaten, Ergebnisse, Protokolle …) verwenden dasselbe, eigens entwickelte Tabellen-Control. Es wird **gezeichnet statt aus tausenden Einzel-Controls aufgebaut** und bleibt dadurch auch bei großen Datenmengen flüssig.

| Funktion | Bedienung |
|---|---|
| Zelle bearbeiten | anklicken und tippen · **F2** · Doppelklick |
| Übernehmen und weiter | **Enter**, **Tab**, Pfeiltasten |
| Eingabe verwerfen | **Esc** |
| Auswahlliste öffnen | **Alt+↓** oder **F4**; Autovervollständigung während des Tippens |
| Zeilenumbruch in mehrzeiligen Zellen | **Alt+Enter** (Wochenplan, Bemerkungen) |
| Kopieren / Einfügen | **Strg+C / Strg+V** – auch mehrere Zellen, tabulatorgetrennt kompatibel zu Excel |
| Inhalt löschen / Zeile löschen | **Entf** / **Strg+Entf** (mit Sicherheitsabfrage) |
| Rückgängig / Wiederholen | **Strg+Z / Strg+Y** (anwendungsweit für Zellbearbeitungen) |
| Details öffnen | **Strg+Enter** oder Doppelklick (z. B. auf Patient) |
| Zeilen verschieben | am linken Zeilenrand ziehen – Termin auf anderen Bereich/Tag verschieben, mit **Strg** kopieren |
| Mehrfachauswahl | Ziehen bzw. Umschalt+Klick |
| Sortieren | Klick auf Spaltenkopf; Kontextmenü „Sortierung aufheben (chronologisch)“ |
| Spalten | Breite per Ziehen, Rechtsklick auf Kopf: **Sichtbare Spalten**, **Spaltenbreiten zurücksetzen**; Einstellungen werden je Benutzer gespeichert |
| Tooltips | Spaltenkopf erklärt Bedeutung (z. B. „Datum des zuletzt geplanten bzw. durchgeführten Termins“); abgeschnittene Zellinhalte erscheinen vollständig im Tooltip |
| Kontextmenü (Planung) | Status setzen · Arbeitsbereich ändern · Verschieben auf Datum … · Kopieren auf Datum … · Patient öffnen · Aufklärung anlegen/öffnen · Änderungsverlauf … |
| Visuelle Hinweise | Stationsbalken, Status-/Stationspillen, Symbolspalten, Konflikt-Hinterlegung, ausgegraute abgesagte Termine, überfällige Fristen rot mit Warnsymbol |
| Bearbeitungskonflikte | Wurde ein Wert zwischenzeitlich von jemand anderem geändert, meldet NEOS das mit Namen und aktuellem Wert und aktualisiert die Ansicht – nichts wird still überschrieben |

---

## 6. Module im Detail

### 6.1 Übersicht
Startseite für den klinischen Tag.
- **Arbeitsbereichskarten** (initial DSA, CT, MRT; weitere Bereiche über das Kennzeichen „in Übersicht“ in Einstellungen › Arbeitsbereiche) mit kompakter Terminliste: Zeit, Patient (Name, Initiale, Geburtsjahr), Station, Status, ITN, Intervention/Untersuchung, Personal, Bemerkung.
- **Karte „Aufklärungen“** des Tages mit Zeit, Patient, Station, geplanter Intervention, Raum/Bereich, aufklärendem Arzt, Status.
- **Konfliktleiste** mit allen Personalüberschneidungen des Tages („… und 4 weitere“ → „Alle anzeigen“).
- Pro Karte: **Neuer Eintrag** (direkt in der Tabelle) und Sprung in die Tagesplanung des Bereichs.
- Datumsnavigation (Datum, ‹ ›, Heute, Tag/Woche/Monat), Filter Station, Status, Intervention, Patientensuche, Filter zurücksetzen.

### 6.2 Tagesplanung
Detaillierte Tabelle aller Termine.
- **Bereiche getrennt** (eine Karte je Arbeitsbereich) oder **Kombiniert** (eine gemeinsame Tabelle mit Spalte Arbeitsbereich).
- **Tag** oder **Woche** (Wochenliste mit Datumsspalte).
- Kartenkopf mit Summen: Anzahl Termine, Interventionen, ITN, geplante Gesamtdauer.
- Spalten: Zeit, Patient (Name, Vorname), Geb., Fallnr., Station, Status, ITN, Intervention bzw. Untersuchung (mit Interventionssymbol), Personal, Dauer, Aufklärung, Bemerkung – ausblendbar und in der Breite anpassbar.
- **Überschneidungsprüfung:** Personal gleichzeitig in mehreren Bereichen → Konfliktleiste, Warnsymbol vor der Uhrzeit, Zeilenhinterlegung.
- Filter: Arbeitsbereich, Station, Status, Intervention, Personal, Patient/Fallnr./PID-Suche.
- **Drucken** und **Excel-Export** der sichtbaren Bereiche (mehrere Bereiche als kombinierte Tabelle).

### 6.3 Monatsplanung
Kalender mit **Tages-, Wochen- und Monatsansicht**.
- Kalenderwochen links, Wochentage oben, **Feiertage** (rot hinterlegt, mit Namen, z. B. „Heiligabend“, „1. Weihnachtstag“) und **Wochenenden** abgesetzt, heutiger Tag hervorgehoben.
- Je Tag: Anzahl der Termine (Badge) und kompakte Einträge „08:00 Name · Untersuchung“, farbcodiert nach Art (**Legende:** Diagnostik, Intervention, Aufklärung, Kontrolle, Notfall, Sonstiges/abgesagt, Feiertag, Wochenende).
- **Drag-and-drop:** Ziehen = verschieben, **Strg+Ziehen = kopieren**; Doppelklick auf einen Tag öffnet die Tagesplanung; Klick auf einen Eintrag öffnet die Details.
- Optionen „Patienten anzeigen“ und „Aufklärungen“; Filter Arbeitsbereich, Station, Status, Intervention, Suche.
- Kartenkopf: „236 Termine · 74 Interventionen · 31 Aufklärungen“; **Neuer Termin**, **Heute**, **Export**.

### 6.4 Interventionen
Zentrale Liste aller Interventionen eines Zeitraums.
- **Reiter mit Anzahl:** **Anstehend** (geplant, bestätigt, offen, verschoben) · **Läuft** · **Erledigt** · **Alle**.
- Zeitraum mit Kalender, ‹ › und **Schnellwahl** (z. B. diese Woche, nächste Woche, dieser Monat), Filter Intervention, Station, Status, Arzt, Freitextsuche (Patient/Fallnr./Indikation).
- Tabelle mit Stationsbalken: Datum, Zeit, Patient (geb.), Station, Intervention, ITN, **Arzt** (verantwortlicher Arzt / Hauptinterventionalist), Raum, Status, Dauer, Bemerkung, Bearbeiten-Symbol.
- **Übersicht Interventionen:** Balkendiagramm nach Status für den Zeitraum mit Gesamtzahl.
- **Nächste Interventionen:** chronologische Liste mit „heute“, „morgen“, Wochentag, Zeit, Patient, Prozeduren, Bereich.
- **Drucken**, **Excel-Export**, **Neue Intervention**.

### 6.5 Termin- und Interventionsdetails
Großes Detailfenster (Doppelklick auf einen Termin), Reiter:

| Reiter | Inhalt |
|---|---|
| **Termin & Intervention** | Datum, Zeit, geplante/tatsächliche Dauer, Arbeitsbereich, Raum, Patient, Fall, Station, Status, Dringlichkeit (elektiv/dringlich/Notfall), ITN, Anästhesie geplant/tatsächlich, Diagnose, Indikation, Aufklärungsstatus, verantwortlicher Arzt, Bemerkungen; Kopfzeile mit „angelegt … von …, zuletzt geändert … von …“ |
| **Prozeduren & Beteiligte** | mehrere Prozeduren je Termin (z. B. Flow-Diverter-Implantation + diagnostische DSA); Beteiligte mit **Rolle** (Hauptinterventionalist, 2. Interventionalist, Assistenz, Supervision, Diagnostik …) |
| **Material & Devices** | Positionen mit Produkt (Autovervollständigung aus den Materialstammdaten), Hersteller, Kategorie, Modell, Größe, Ø (mm), Länge (mm), ID/AD, Menge, **REF**, **LOT/Charge**, **UDI**, Beschichtung, Zusammensetzung, Generation, Verwendungsstatus (verwendet, implantiert, geplant, nicht verwendet) |
| **Zusatzfelder** | interventionsspezifische Datenfelder (z. B. NIHSS, ASPECTS, Verschlusslokalisation, Rekanalisationsergebnis/mTICI, Anzahl Thrombektomiemanöver, Viskosität, injiziertes Volumen, Partikelgröße, technischer Erfolg, Komplikationen) mit Typprüfung, Min/Max und Auswahlwerten |
| **Änderungsverlauf** | jede Änderung mit Zeitpunkt, Benutzer, Aktion, Feld, Vorher/Nachher |

### 6.6 Patienten
- **Suche** nach Name („Müller, J“), Fallnummer, Patienten-ID oder Geburtsdatum (TT.MM.JJJJ); ohne Suchbegriff die zuletzt geplanten Patienten.
- Liste: Name, Vorname · Geb. · Pat.-ID · Termine (Tooltip: davon Interventionen) · **Letzter Termin**.
- **Patientenakte:** Stammdaten direkt bearbeitbar (Name, Vorname, Geburtsdatum bzw. -jahr, Geschlecht, Patienten-ID, Station, Diagnose, Bemerkungen), Kurzstatistik („12 Termin(e), davon 4 Intervention(en) · 9 Material-/Device-Position(en), davon 3 implantiert · angelegt … von …“).
- Reiter **Termine & Interventionen**, **Material & Devices**, **Fälle** (Behandlungsfälle mit Fallnummer, Aufnahmedatum, Station; neue Fälle direkt eintippen).
- **Neuer Patient** mit **Dublettenprüfung** („Vorhandenen öffnen“ / „Trotzdem neu anlegen“).
- **Dubletten zusammenführen** und **Termine neu zuordnen** – jeweils vollständig protokolliert.

### 6.7 Aufklärungen
- Tages-, Wochen- oder Monatsliste mit Datum, Zeit, Patient, Station, geplanter Intervention (verknüpft), Raum/Bereich, aufklärendem Arzt, Status (offen, geplant, erledigt), Bemerkungen.
- Zähler im Kartenkopf: **Offen** / **Erledigt**; Option **Nur offene Aufklärungen**.
- Karte **„Interventionen ohne Aufklärung (nächste 14 Tage)“** – fehlende Aufklärungen werden aktiv angezeigt.
- Neue Aufklärung direkt in der Tabelle; Excel-Export.

### 6.8 Wochenplan
Ärztlicher Wochenplan im vertrauten Layout der bisherigen Excel-Datei – **direkter Klick in die Zelle, unmittelbare Texteingabe, kein Eingabefenster, kein Speichern-Knopf**.
- **ISO-Kalenderwochen**, Montag bis Freitag mit **Datum unter dem Wochentag**, heutiger Tag hervorgehoben.
- **Verbindliche Grundstruktur** (Pflichtenheft 15.3/15.4) mit Farben: CT/MRT (hellblau) · Diagnostische DSA/Aufklärungen (hellblau) · Supervision CT/MRT/Angio (graublau) · Programm (hellorange) · Aufklärungen (hellorange) · Neurovaskuläres Board 14:30–15:00 (hellgrün) · Tumorboard 12:00–12:30 (hellgelb) · Interdisziplinäre Konferenz Neurologie (mittelblau) · Neurovaskuläre Sprechstunde 13:00–15:00 (orange) · Hintergrunddienst interventionell (hellgrau) · **Sonstiges**: Dienstarzt NRAD (2718) und **sechs frei beschriftbare Zeilen** (grau).
- **Mehrzeilige Zellen** (Alt+Enter), automatische Zeilenhöhe.
- Kopfzeile: Vorlage, Anzahl Einträge, „zuletzt geändert … von …“; noch nicht angelegte Wochen erscheinen als Vorschau aus der Vorlage und werden mit dem ersten Eintrag angelegt.
- **Vorwoche kopieren**, **Vorlage** wählen, **Vorlagen verwalten** (Zeilen, Farben, Symbole, Uhrzeiten), **Wiederkehrende Einträge** (z. B. „NV-Board“ jeden Dienstag; werden nur nach ausdrücklicher Aktivierung übernommen).
- **Dienste übernehmen** aus der Dienstplanung – **ohne stilles Überschreiben** manueller Einträge.
- **Drucken** im **DIN-A4-Querformat** mit farbigen Zeilen und hervorgehobenem Tag; **Export**.
- Wochenansicht oder Monatsübersicht.

### 6.9 Dienstplanung
- **Matrix:** Mitarbeiter in Zeilen, Kalendertage in Spalten (**Monat** oder **Woche**), plus **Tagesliste** mit Dienstzeiten.
- **Dienstlinien** (z. B. *Hintergrunddienst interventionell* 24/7, *Dienstarzt NRAD (2718)*) als eigene Besetzungszeilen mit Besetzungsquote („31/31“).
- **Diensttypen** mit Kürzel und Farbe: HD, DA, RB, SD sowie Abwesenheiten **U** (Urlaub), **K** (Krankheit, ohne Diagnose), **FB** (Fortbildung), **F** (frei) – in Einstellungen frei pflegbar.
- **Hinweisleiste** bei Doppelbelegung, unbesetzten Pflichtdiensten und **Diensten trotz Abwesenheit**; betroffene Zellen rot, vollständige Angaben im Tooltip. Keine automatische arbeitsrechtliche oder medizinische Freigabe – nur Warnungen.
- Mitternachtsübergreifende Dienste als ein Intervall, Zählung nach Startdatum.
- Karte **„Dienstanzahl pro Mitarbeiter“** (je Diensttyp, davon Wochenende/Feiertag, gesamt, Abwesenheitstage).
- **Dienst eintragen** (Dialog oder direkt in der Zelle mit Mehrfachauswahl), **Kopieren …** (Zeitraum), **In Wochenplan übernehmen**, **Drucken**, **Export** (PDF, Excel-Arbeitsmappe).
- Filter Dienstlinie, Mitarbeiter; Feiertage und Wochenenden farbig.

### 6.10 Aufgaben
- Direkte Anlage und Bearbeitung wie in Excel; **erledigt**-Kreis am Zeilenanfang (ein Klick).
- Spalten: Aufgabe (fett, mit Wiederholungssymbol), Beschreibung, **Verantwortlich** (mehrere Personen), **Priorität** (hoch/mittel/niedrig farbig), **Frist** (überfällig rot mit Warnsymbol), Status (offen, in Arbeit, erledigt), **Wiedervorlage**, **Wiederholung** (keine, täglich, wöchentlich, monatlich, jährlich – stabile Serien-ID), Bemerkungen, Erledigt am.
- Zähler **Offen** / **Überfällig** im Kartenkopf, Prioritätsbalken am Zeilenrand.
- Filter Zuständigkeit, Priorität, Status, Frist; Stichwortsuche; **Erledigte anzeigen**, **Archiv**.
- Hinweis-Toast bei fälligen/überfälligen Aufgaben nach der Anmeldung.
- Archivieren, Drucken, Excel-Export.

### 6.11 Auswertungen
Vier Bereiche: **Datenabfrage · Statistik & Kennzahlen · Gespeicherte Abfragen · Berichte**.

#### Datenabfrage
- **Strukturierte Filter:** Zeitraum von/bis, Jahr, Monat, Interventionsart, Status, **Durchführung** (nur durchgeführte / alle), Interventionalist/Arzt, **Beteiligungsrolle**, verantwortlicher Arzt, Alter ≥/≤, Geschlecht, Station, Arbeitsbereich, Anästhesie, ITN, Dringlichkeit, Elektiv/Notfall, Aufklärung, Dauer ≥/≤, Diagnose/Indikation/Bemerkungen (enthält), Untersuchung, Patienten-ID, Fallnummer. Mehrfachauswahl-Felder mit Suchliste; Tooltip zeigt die Auswahl.
- **Auswertungsebene:** ein Datensatz pro Intervention · pro Patient · pro Materialposition u. a.; Untersuchungen optional einschließen.
- **Material/Devices:** beliebig viele **Device-Bedingungen** (Produkt, Hersteller, Kategorie, Größe … – einschließen oder **ausschließen**); Option „mehrere Bedingungen = unterschiedliche Devices derselben Intervention“; Option „Device-Ebene: nur passende Materialpositionen“.
- **Stichwortsuche** in Diagnose, Indikation, Bemerkung, Material mit **UND, ODER, NICHT, "Phrase", Klammern, Platzhalter \***, optional nur ganze Wörter.
- **Erweiterter Abfragegenerator:** verschachtelte Bedingungsgruppen mit UND/ODER und Ausschluss.
- **Beispiele**, **Zurücksetzen**, **Speichern**, **Gespeicherte laden**, **Abfrage ausführen**; Filterbereich einklappbar.
- **Kennzahl-Kacheln** (frei wählbar über ⚙): Interventionen, Patienten, Fälle, Männlich/Weiblich (mit Anteil), Ø Alter, Medianalter, Ø Dauer, mediane Dauer, Devices, implantierte Devices, Ø Devices je Intervention, Notfallanteil, Anteil ITN, Divers/fehlend, ohne Fall – Tooltip mit Bezugsgröße und fehlenden Werten.
- **Ergebnisse** (frei wählbare Spalten), **Statistik**, **Diagramme** (Säulen, Balken, Linie, Donut/Kreis, Histogramm, Boxplot, gruppierte Säulen; jedes Diagramm einzeln als Bild exportierbar).
- Kopfzeile: „730 Datensätze · Ein Datensatz pro Intervention · 63 ms · ⓘ Hinweise“ (Hinweise erklären Zählweise und Bezugsgrößen).
- Export: Excel, CSV, PDF, Drucken, Vollbild.

#### Statistik & Kennzahlen
Kennzahlenübersicht · Häufigkeiten (frei wählbar) · Kreuztabelle · Gruppenvergleich (deskriptiv) · Altersverteilung · Zeitliche Entwicklung · Interventionen je Mitarbeiter und Rolle · Material: Häufigkeiten (frei wählbar) · Materialverbrauch je Gruppe · Device-Kombinationen · Materialverwendung im Zeitverlauf · Deskriptiver Produktvergleich – jeweils mit Filterzeile, **Bezugsgröße**, n, fehlenden Werten, Mittelwert, SD, Median, IQR; Export als Excel/PDF.

#### Gespeicherte Abfragen
Persönliche und gemeinsam nutzbare Abfragen mit Name, Beschreibung, Änderungsdatum; laden, umbenennen, löschen.

#### Berichte
Vorlagen **Monatsbericht, Jahresbericht, Interventionsstatistik, Thrombektomiestatistik, Aneurysmabehandlungsstatistik, Mitarbeiterbezogene Leistungsstatistik, Materialverbrauchsbericht, Wissenschaftliche Kohortenübersicht** sowie gespeicherte eigene Berichte. Konfigurierbar: Berichtsname, Datengrundlage (aktuelle Filter), Zeitraum, Interventionsart, Diagramme einfügen, gemeinsam nutzbar und **Abschnitte** (Kennzahlenübersicht, Interventionen nach Art, zeitliche Entwicklung, Elektiv/Notfall, ITN, Anästhesieverfahren, Altersverteilung, Interventionsdauer je Art, Mitarbeiter und Beteiligungsrolle, Interventionen je Hauptinterventionalist, Material je Produkt/Kategorie/Hersteller, Materialverbrauch je Interventionsart/Interventionalist, Device-Kombinationen, Produktvergleich, Diagnosen, Geschlecht, Interventionsart × Geschlecht). Berichte enthalten **ausschließlich aggregierte Daten**; **Als PDF speichern**, **Drucken/Vorschau**.

#### Wissenschaftlicher Export
Drei Stufen, rechteabhängig und protokolliert: **aggregiert**, **pseudonymisiert** (stabile projektbezogene Pseudonyme; Zuordnungstabelle bleibt lokal getrennt) und **identifizierend** (nur mit Berechtigung „Personenbezogene Exporte“).

### 6.12 Einstellungen
17 Unterbereiche (links als Navigationsliste):

| Bereich | Inhalt |
|---|---|
| **Allgemeine Einstellungen** | Klinikbezeichnung, Krankenhaus, Standort; Startmodul, Arbeitsbeginn/-ende, Standarddauer neuer Termine, automatische Sperre (Minuten), Aktualisierungsintervall der Anzeige, Schriftgröße, Windows-Anmeldung; Test-/Produktivbetrieb |
| **Benutzer und Berechtigungen** | Benutzerkonten direkt in der Tabelle: Benutzername, Anzeigename, Aktiv, **Funktion** (Auswahl inkl. **Chefarzt/Chefärztin**, Leitender Oberarzt …, plus Systemverwaltung/Wissenschaft/Gast), verknüpfter Mitarbeiter, Rolle, individuelle Rechte (einblendbar), Win-Login, Passwortwechsel erzwingen, letzte Anmeldung; Menü „…“: individuelle Rechte, Passwort zurücksetzen; Rollenbeschreibung |
| **Stammdaten** | Chips: **Mitarbeiter** (Nachname, Vorname, Titel, Kürzel, **Funktion** als Auswahl: Chefarzt, Chefärztin, Kommissarischer Chefarzt/Kommissarische Chefärztin, Leitender Oberarzt, Leitende Oberärztin, Oberarzt, Oberärztin, Funktionsoberarzt/-ärztin, Facharzt, Fachärztin, Assistenzarzt, Assistenzärztin, Arzt/Ärztin in Weiterbildung, MTR, MTRA, Leitende MTR, Pflege, Pflegefachkraft Angiographie, Sekretariat, Medizinphysik, Studienassistenz – eigene Bezeichnungen bleiben möglich; Farbe, Reihenfolge, Aktiv), Stationen, Terminstatus, Untersuchungen (Vorschlagsliste), Modalitäten, Dringlichkeiten, Anästhesieformen, Aufklärungsstatus, Aufklärungskategorien, Aufgabenprioritäten, Aufgabenstatus – jeweils Bezeichnung, Kürzel, Farbe, Textfarbe (Live-Vorschau), Reihenfolge, Aktiv |
| **Arbeitsbereiche** | Arbeitsbereiche (DSA, CT, MRT …) mit Farbe und Kennzeichen „in Übersicht“; Räume |
| **Tabellen und Spalten** | Standardspalten der Planungstabellen |
| **Interventionsdatenfelder** | individuelle Datenfelder (Feldname, Feldtyp: Freitext, Ganzzahl, Dezimalzahl, Einzelauswahl …; Interventionsart, Einheit, Auswahlwerte, Min/Max, Pflicht, Abfrage); Interventionsarten. Felder werden nie gelöscht, nur deaktiviert |
| **Material- und Device-Stammdaten** | Produkte/Devices (Favorit, Produkt, Hersteller, Kategorie, Modell, Größen, REF, Suchbegriffe/Aliasse), Hersteller, Kategorien; Suche |
| **Wochenplanvorlagen** | Zeilen, Gruppen, Farben, Symbole, Uhrzeiten, Standardvorlage |
| **Dienstplanung** | Diensttypen, Dienstlinien, Regeln für Warnungen |
| **Datenbank und Peer-Synchronisation** | siehe [Abschnitt 8](#8-dezentraler-peer-betrieb-über-pc-namen) |
| **Datensicherung und Wiederherstellung** | siehe [Abschnitt 10](#10-datensicherung-und-wiederherstellung) |
| **Druck und Export** | Papierformat, Kopfzeile mit Logo und Klinikbezeichnung, CSV-Trennzeichen, Standard-Exportordner |
| **Änderungsprotokoll** | Filter Von/Bis, Benutzer, Bereich, Text; Zeitpunkt, Benutzer, Aktion, Bereich, Feld, alter/neuer Wert, Information; **Integrität prüfen** (Hash-Kette), Excel-Export |
| **Systeminformationen und Fehlerdiagnose** | Version, Schema, Peer-Protokoll, Betriebsart, Datenbankdatei/-größe, letzte Sicherung, Ordner, .NET-Laufzeit, Betriebssystem, Rechner/Windows-Benutzer, angemeldeter Benutzer; **Datenbestand** (Patienten, Behandlungsfälle, Termine/Interventionen, Material/Devices, Aufklärungen, Wochenpläne, Dienste, Aufgaben, Produkte, Protokolleinträge); Fehlerprotokoll (lokal, ohne Patientendaten); Integritätsprüfung, Datenordner öffnen |
| **Konfliktübersicht und Datenqualität** | offene Synchronisationskonflikte mit beiden Werten, Herkunft und Zeitpunkt; Auflösung (protokolliert); zurückgestellte Einträge |
| **Datenimport und Migration** | Stammdaten aus CSV oder per Kopieren aus Excel; bewusst **kein** Massenimport von Patientendaten |
| **Aktualisierungen und Freigabeinformationen** | Version, Build, Schema; Betriebsart; Aktualisierungsweg; **bekannte Einschränkungen und Prüfstatus** |

---

## 7. Benutzer, Rollen und Berechtigungen

### 7.1 Einzelrechte
| Recht | Bedeutung |
|---|---|
| Grundlegender Lesezugriff | Module ansehen |
| Patientenbezogene Planungsdaten einsehen | Namen, Geburtsdaten, Fallnummern in Planungsansichten |
| Termine, Patienten, Aufklärungen planen/bearbeiten | Planung |
| Interventionen und Material dokumentieren | Interventionsdetails, Material/Devices, Zusatzfelder |
| Wochenplan bearbeiten | Wochenplan |
| Dienstplan bearbeiten | Dienstplanung |
| Aufgaben bearbeiten | Aufgaben |
| Stammdaten/Vorlagen bearbeiten | Stammdaten, Vorlagen |
| Materialstammdaten bearbeiten | Produkte, Hersteller, Kategorien |
| Auswertungen (aggregiert) | Modul Auswertungen |
| Identifizierende Daten in Auswertungen | Namen/IDs in Ergebnistabellen |
| Aggregierte / Pseudonymisierte / Personenbezogene Exporte | Exportstufen |
| Änderungsprotokoll einsehen | Protokoll |
| Datensicherung/Wiederherstellung | Sicherung |
| Administration (alle Rechte) | inkl. Benutzer, Rechte, Peer-Netz |

### 7.2 Rollen
| Rolle | Rechte |
|---|---|
| **Administrator** | alle Rechte |
| **Ärztlicher Benutzer** | Lesen, Patientendaten, Planung, Interventionen/Material, Wochenplan, Aufgaben, Auswertungen inkl. identifizierender Daten, aggregierte und pseudonymisierte Exporte |
| **Planungsberechtigter Benutzer** | Lesen, Patientendaten, Planung, Wochenplan, Dienstplan, Aufgaben |
| **Nur lesender Zugriff** | Lesen, Patientendaten |
| **Auswertungsberechtigung** | Lesen, aggregierte Auswertungen und Exporte |
| **Exportberechtigung** | Lesen, Patientendaten, Auswertungen inkl. identifizierender Daten, alle Exportstufen |

Individuelle Rechte je Benutzer überschreiben die Rolle. Benutzerkonten und Rechte werden an alle Clients synchronisiert; sicherheitskritische Aktionen (Benutzer-/Rechteverwaltung, Wiederherstellung, Peer-Verwaltung) erfordern die Administratorrolle.

### 7.3 Anmeldung und Passwörter
- Passwörter ausschließlich als **gesalzener PBKDF2-SHA256-Hash**.
- **5 Fehlversuche in 15 min** → Konto an diesem Client für 5 min gesperrt; jeder Fehlversuch wird protokolliert.
- **Erststart-Zugangsdaten** werden zufällig erzeugt und **nur einmal** angezeigt (kein im Quellcode hinterlegtes Passwort); Passwortwechsel bei erster Anmeldung erzwungen.
- Windows-Anmeldung optional je Benutzer.

---

## 8. Dezentraler Peer-Betrieb über PC-Namen

### 8.1 Prinzip
- Jeder Client hält eine **vollständige lokale SQLite-Datenbank** und arbeitet offline uneingeschränkt.
- Solange NEOS geöffnet ist, gleichen sich die Clients **direkt** ab: beim Start, laufend, nach Wiederverbindung. Nach dem Beenden findet keine Kommunikation statt; es gibt **keinen** Server, Relay oder Hintergrunddienst.
- **Transport:** TCP, Standardport **47120** (konfigurierbar), **TLS 1.2/1.3** mit **gegenseitiger Geräteauthentifizierung** (selbst erzeugtes Gerätezertifikat je Client, Prüfung über den **SHA-256-Fingerabdruck**). Nur eingetragene und freigegebene Clients werden akzeptiert.
- **Replikation:** Änderungsjournal mit **hybrider logischer Uhr (HLC)**, **feldweisem Last-Writer-Wins**, Versionsvektoren, Bestätigung (ACK) je Client, transitive Weiterleitung, **Löschmarker**.
- **Konflikte:** Gleichzeitige Änderungen desselben Feldes werden mit beiden Werten, Herkunft und Zeitstempel aufbewahrt, auf allen Clients identisch angezeigt und protokolliert aufgelöst.
- **Schutz bei Versionsunterschieden:** Clients mit abweichendem Schema/Protokoll tauschen keine Daten aus; lokale Änderungen bleiben erhalten und werden nach der Aktualisierung übertragen.

### 8.2 Adressierung über Windows-PC-Namen
- Eintrag per **PC-Name** (z. B. `NR-ARZT-01`) oder vollqualifiziertem Namen (`nr-arzt-01.<domäne>`); IP-Adressen möglich, bei DHCP nicht empfohlen.
- Eingaben wie `\\NR-ARZT-01`, Kleinschreibung oder Leerzeichen werden bereinigt, ungültige Namen abgewiesen.
- **Namensauflösung bei jedem Verbindungsaufbau** über das DNS des Kliniknetzes – IP-Wechsel sind unkritisch; IPv4 bevorzugt, alle aufgelösten Adressen werden der Reihe nach versucht (Zeitlimit je Adresse).
- Die **Identität** hängt am Gerätezertifikat, nicht am Namen: Ein umbenannter oder ersetzter Rechner wird nur mit eingetragenem Fingerabdruck akzeptiert.

### 8.3 Einstellungen › Datenbank und Peer-Synchronisation
- **Dieses Gerät:** Bezeichnung, PC-Name, vollqualifizierter Name, IPv4-Adresse(n), Port, Geräte-Fingerabdruck (SHA-256), Client-ID, NEOS-Netzkennung, Datenbankpfad, Status; **Fingerabdruck kopieren**, **Gerätename/Port ändern …**
- **Eingetragene Clients** (direkt bearbeitbar): Freigegeben, Client, PC-Name/Adresse, Port, Fingerabdruck, **Erreichbarkeit** (erreichbar / zuletzt … / Fehler), **bestätigter Stand** (vollständig / n ausstehend), Version, empfangene Änderungen, letzte Meldung.
- **Client eintragen:** PC-Name eingeben › **„PC-Name prüfen und Fingerabdruck abrufen“** – zeigt aufgelöste Adressen, prüft, ob NEOS antwortet, übernimmt den Fingerabdruck.
- **Mehrere PCs eintragen:** Liste von PC-Namen (eine je Zeile) › **„PC-Namen prüfen“** – parallele Auflösung und Abfrage, Ergebnis je Rechner (nicht auflösbar / NEOS antwortet nicht / bereits eingetragen / Fingerabdruck); eingetragen werden nur angehakte Rechner.
- **Alle prüfen:** parallel Namensauflösung, Erreichbarkeit, Authentifizierung, gegenseitige Registrierung, Netzkennung, Version – mit **konkreter Fehlerursache**.
- **Jetzt abgleichen**, **Neues NEOS-Netz gründen**, **Einem bestehenden NEOS-Netz beitreten** (vollständige, geprüfte Kopie; vorheriger lokaler Bestand wird gesichert).
- Jede Änderung der Peer-Konfiguration wird protokolliert.

### 8.4 Netzwerkvoraussetzungen (Klinik-IT)
| Richtung | Port | Zweck |
|---|---|---|
| eingehend | TCP 47120 (konfigurierbar) | Peer-Verbindungen anderer NEOS-Clients |
| ausgehend | TCP 47120 zu den eingetragenen Clients | Abgleich |

PC-Namen müssen untereinander per DNS auflösbar sein (`Resolve-DnsName NR-ARZT-01`). Die Firewall-Freigabe für `NEOS.exe` erfolgt bei Benutzern ohne Administratorrechte durch die IT (z. B. per Gruppenrichtlinie).

---

## 9. Ersteinrichtung, Installation und Aktualisierung

### 9.1 Assistent „NEOS einrichten“ (erster Start)
| Auswahl | Ergebnis |
|---|---|
| **Neues NEOS-Netz – Produktivbetrieb** | leere Datenbank, nur Administrator; Stammdaten (Arbeitsbereiche, Status, Stationen, Felder, Wochenplanvorlage) vorbelegt, **keine** fiktiven Personen |
| **Bestehendem NEOS-Netz beitreten – Produktivbetrieb** | nach Anmeldung mit dem lokalen Administrator: Netz beitreten über den PC-Namen eines vorhandenen Clients |
| **Schulungs-/Testbestand** | fiktive Patienten, Termine, Interventionen, Material, Aufklärungen, Dienste, **gefüllter Wochenplan** (aktuelle und folgende Woche), Aufgaben, fiktive Mitarbeiter (inkl. fiktivem Chefarzt) und Testbenutzer (`arzt`, `planung`, `auswertung`, `export`, `lesen`); als **TESTBETRIEB** gekennzeichnet – nur in eigenem Programm-/Datenordner |

Die Wahl wird in `NEOS.config.json` gespeichert. Für eine unbeaufsichtigte Verteilung kann eine vorbereitete Konfiguration neben `NEOS.exe` liegen.

**`NEOS.config.json`**
| Schlüssel | Standard | Bedeutung |
|---|---|---|
| `SetupDone` | `false` | Assistent bereits durchlaufen |
| `DemoDataOnFirstStart` | `false` | fiktive Daten bei Erstbefüllung |
| `TestUsersOnFirstStart` | `false` | fiktive Mitarbeiter/Testbenutzer bei Erstbefüllung |
| `PeerEnabled` | `true` | Peer-Synchronisation aktiv |
| `PeerPort` | `47120` | eingehender TCP-Port |
| `PeerName` | PC-Name | Anzeigename dieses Clients |
| `DataDir` | `Data` | Datenordner (relativ zum Programmordner) |

### 9.2 Lieferumfang je Release
| Datei | Zweck |
|---|---|
| `NEOS-Setup-<Version>.exe` | Installer: **Benutzerinstallation ohne Administratorrechte** nach `%LOCALAPPDATA%\Programs\NEOS`, Desktop-Verknüpfung und Startmenüeintrag mit NEOS-Icon, **Update mit Datenerhalt** (ersetzt nur Programmdateien laut Manifest), Abbruch bei geöffnetem NEOS, Deinstallation über „Apps & Features“. Unbeaufsichtigt: `/S [/D=Ziel] [/nodesktop]` |
| `NEOS_Portable_<Version>_win-x64.zip` | Portable Version: entpacken, `NEOS.exe` starten; enthält `LIESMICH.md` |
| `NEOS_Screenshots_<Version>.zip` | alle Bildschirmansichten |
| `SHA256SUMS.txt` | Prüfsummen |

Keine Dienste, keine geplanten Aufgaben, keine Autostart-Einträge, Registry nur `HKCU\…\Uninstall\NEOS`.

### 9.3 Datenordner `Data`
Datenbank `neos.db`, Sicherungen `Backups`, Geräteidentität/Zertifikat, Synchronisationshistorie, Pseudonymtabelle (`Pseudonyme`, nie repliziert/exportiert), Fehlerprotokoll `Logs` (ohne Patientendaten). Temporäre Druckdateien werden nach zwei Tagen gelöscht.

### 9.4 Aktualisierung
Installer erneut ausführen (oder portable Programmdateien ersetzen). `Data` und `NEOS.config.json` bleiben unverändert. Das Datenbankschema wird beim ersten Start **nach automatischer Sicherung** migriert. Keine automatischen Updates über das Internet.

---

## 10. Datensicherung und Wiederherstellung
- **Automatische Sicherung** bei geöffnetem NEOS im eingestellten Intervall (Standard 24 h, Uhrzeit 12:30, 30 Sicherungen aufbewahrt), inkl. noch nicht replizierter Änderungen; **jede Sicherung wird nach dem Schreiben auf Integrität geprüft**.
- Zusätzliche Sicherung vor jeder Schemamigration, jedem Netzbeitritt und jeder Wiederherstellung.
- **Sicherungsziel:** von der Klinik-IT freigegebener, verschlüsselter, zugriffsbeschränkter und versionierter Speicherort; leer = Unterordner `Backups` im Datenordner. Die Pseudonymisierungstabelle wird getrennt mitgesichert.
- Liste **Vorhandene Sicherungen** (Zeitpunkt, Datei, Größe, Prüfung), **Jetzt sichern**, Ordner öffnen.
- **Wiederherstellung** nur durch Administratoren mit vorheriger Sicherheitskopie; im Peer-Betrieb erhält der Client eine neue Client-ID, neuere Änderungen anderer Clients werden beim nächsten Abgleich wieder übernommen.
- Die Replikation ersetzt **keine** Datensicherung.

---

## 11. Datenschutz und Informationssicherheit
- **Keine Übermittlung an externe Server**, keine Telemetrie (auch das UI-Framework ist mit `AVALONIA_TELEMETRY_OPTOUT` gebaut), kein Internetzugriff.
- **Keine fest im Quellcode hinterlegten Zugangsdaten.**
- **Datenminimierung:** Abwesenheiten ohne Diagnoseangabe; Fehlerprotokoll ohne Patientendaten; Auswertungen standardmäßig aggregiert.
- **Unveränderliches Änderungsprotokoll** (Schreibschutz in der Datenbank), je Client **hash-verkettet**, an alle Clients synchronisiert; Integritätsprüfung per Knopfdruck. Personenbezogene Exporte werden protokolliert.
- **Pseudonymisierung** mit stabilen projektbezogenen Pseudonymen; Zuordnungstabelle lokal und getrennt; pseudonymisierte Daten bleiben personenbezogene Daten im Sinne der DSGVO.
- **Test- und Produktivdaten strikt getrennt** (eigene Ordner, Kennzeichnung TESTBETRIEB in Statusleiste, Ausdrucken und Exporten).
- **Ruhende Daten:** Schutz über die Betriebssystemverschlüsselung des Arbeitsplatzes (BitLocker/EFS) und die Zugriffsrechte des Datenordners.
- **Sicherheitsprüfung nach OWASP Top 10:2025** (Version 1.2.1): alle zehn Kategorien auf die Angriffsfläche einer Desktop-/Peer-Anwendung übertragen und geprüft; Befunde behoben. Vollständiger Bericht: [`docs/Sicherheitspruefung-OWASP-Top10.md`](docs/Sicherheitspruefung-OWASP-Top10.md).

| Schutzmaßnahme | Umsetzung |
|---|---|
| Passwörter | PBKDF2-HMAC-SHA256, **600 000 Iterationen**, 16 Byte Salt, zeitkonstanter Vergleich; ältere Hashes werden bei der Anmeldung automatisch neu berechnet; gleiche Antwortzeit für unbekannte Benutzernamen |
| Pflicht-Passwortwechsel | serverseitig erzwungen: bis zur Änderung ist keine andere Aktion möglich; neues Passwort ≠ altes |
| Kontosperre | 5 Fehlversuche in 15 min → 5 min Sperre; Fehlversuche und Sperre im Änderungsprotokoll |
| Windows-Anmeldung | nur mit Domänenkonto und ausdrücklich zugeordnetem NEOS-Benutzer |
| Zugriffskontrolle | Rechteprüfung in der Dienstschicht vor jeder Aktion; Änderungsverlauf patientenbezogener Daten nur mit Recht „Patientenbezogene Planungsdaten“; Filter nach Patienten-ID/Fallnummer nur mit Recht „Identifizierende Daten in Auswertungen“ |
| Geräteschlüssel | Schlüsselpasswort des Gerätezertifikats per **Windows-DPAPI** (lokaler Computer) verschlüsselt; ältere Klartextdateien werden automatisch umgestellt |
| Peer-Port | nicht eingetragene Gegenstellen werden unmittelbar nach dem TLS-Handshake abgewiesen (keine Anfrage wird gelesen), Handshake-Zeitlimit 20 s, max. 32 gleichzeitige Verbindungen |
| Datenbankintegrität | bei jedem Start und jeder Wiederherstellung werden alle Datenbank-Trigger entfernt und ausschließlich aus dem Programmcode neu angelegt (Schutz vor manipulierten Sicherungen/Datenkopien) |
| Injection | SQL vollständig parametrisiert, Tabellen/Spalten nur aus festen Positivlisten; CSV-Export neutralisiert Formeln; Excel-Zellen nie als Formel |
| Lieferkette | NuGet-Schwachstellenprüfung (hohe/kritische Befunde brechen den Build ab), GitHub Actions auf Commit-SHAs fixiert, Dependabot, SHA-256-Prüfsummen der Release-Dateien |

---

## 12. Drucken und Exportieren
| Ausgabe | Formate / Besonderheiten |
|---|---|
| Tabellen (Planung, Interventionen, Aufgaben, Aufklärungen, Protokoll …) | Excel (`.xlsx`), CSV (Trennzeichen einstellbar), PDF, Drucken – mit Kopfzeile (Logo, Klinik, Titel, Zeitraum, Filter) |
| Wochenplan | Druck **DIN A4 quer**, farbige Zeilen, heutiger Tag hervorgehoben, automatische Zeilenhöhe; Export |
| Dienstplan | PDF, Excel-Arbeitsmappe, Druck |
| Auswertungen | Ergebnisse, Statistik und Diagramme als Excel/PDF; Diagramme einzeln als Bild |
| Berichte | PDF und Druckvorschau, nur aggregierte Daten |
| Wissenschaftlicher Export | aggregiert / pseudonymisiert / identifizierend – rechteabhängig, dokumentiert, protokolliert |

Im Testbetrieb tragen Ausdrucke und Exporte den Hinweis TESTBETRIEB.

---

## 13. Tastaturkürzel
| Bereich | Kürzel | Funktion |
|---|---|---|
| Tabellen | Zelle anklicken und tippen | sofortige Eingabe, automatisch gespeichert |
| | Enter / Tab / Pfeiltasten | Eingabe übernehmen und weiter |
| | F2 · Esc | Zelle bearbeiten · Eingabe verwerfen |
| | Alt+↓ oder F4 | Auswahlliste öffnen |
| | Alt+Enter | Zeilenumbruch (Wochenplan, Bemerkungen) |
| | Strg+C / Strg+V | Kopieren / Einfügen (mehrere Zellen, Excel-kompatibel) |
| | Entf · Strg+Entf | Zellinhalt löschen · Zeile löschen (mit Sicherheitsabfrage) |
| | Strg+Z / Strg+Y | Rückgängig / Wiederholen |
| | Strg+Enter oder Doppelklick | Details öffnen |
| | Ziehen am Zeilenrand (Strg = kopieren) | Termin auf anderen Bereich/Tag verschieben |
| Allgemein | Strg+1 … Strg+9, Strg+0 | Module wechseln |
| | Strg+N · Strg+F · Strg+P | Neuer Eintrag · Suche · Drucken/PDF |
| | F5 · Strg+L | Aktualisieren · Bildschirm sperren |
| | Alt+← / Alt+→ | vorheriger / nächster Tag bzw. Zeitraum |

---

## 14. Architektur und Projektstruktur

```
NEOS2/
├─ src/
│  ├─ NEOS.Core/            Fachlogik ohne UI
│  │  ├─ Models/            Datenmodell, Rechte/Rollen, Mitarbeiterfunktionen
│  │  ├─ Data/              Schema, Migrationen, Erstbefüllung (Seed), fiktive Schulungsdaten (DemoData)
│  │  ├─ Services/          NeosService (alle Schreib-/Lesevorgänge, Validierung, Audit), Bootstrap
│  │  ├─ Query/             Abfrage-Engine, Stichwortparser, Statistik
│  │  ├─ Export/            xlsx (ClosedXML), csv, pdf (SkiaSharp)
│  │  ├─ Sync/              Replikation: Journal, HLC, feldweises LWW, Löschmarker, Konflikte,
│  │  │                     Versionsvektoren, Peer-Knoten (PeerNode)
│  │  ├─ Net/               TLS-Transport, Gerätezertifikat, PC-Namen-Auflösung
│  │  └─ Util/              Datum/Feiertage, Text
│  └─ NEOS.App/             Avalonia-Oberfläche
│     ├─ Shell/             Hauptfenster, Anmeldung, Ersteinrichtung, AppState, Prefs
│     ├─ Modules/           11 Module + Detaildialoge + Einstellungen
│     ├─ UI/                Theme, SheetGrid, Charts, Dialoge, Toasts, Labels, Icons
│     └─ Assets/            Logo, Icon, Schriften (Inter)
├─ tests/NEOS.Tests/        xUnit: Integration, PC-Namen, Referenzdatensatz Auswertungen, Sicherheit
├─ tools/
│  ├─ NEOS.Setup/           Installer/Deinstaller
│  ├─ NEOS.SyncTest/        Mehrknoten-Konvergenztest
│  ├─ NEOS.Screens/         Headless-Oberflächentest mit Screenshots
│  └─ build-release.sh      lokale Release-Erstellung
├─ docs/                    Betriebs-/IT-Hinweise, Screenshots, Gestaltungsvorlagen
└─ .github/workflows/       Windows-Release-Build
```

| Technologie | Einsatz |
|---|---|
| .NET 10 (self-contained, win-x64) | Laufzeit, keine Installation erforderlich |
| Avalonia 11.3 | native, GPU-beschleunigte Oberfläche |
| SQLite + Dapper | lokale Datenbank je Client, WAL-Modus, Trigger-basiertes Änderungsjournal |
| ClosedXML | Excel-Export |
| SkiaSharp | PDF-Erzeugung, Diagramme |
| System.Net.Security (SslStream) | TLS 1.2/1.3 mit gegenseitiger Zertifikatsprüfung |

---

## 15. Build, Tests und Release

```bash
dotnet build src/NEOS.App
```
```bash
dotnet test tests/NEOS.Tests
```
```bash
tools/build-release.sh
```

**GitHub Actions (`.github/workflows/release.yml`, windows-latest):** Version aus `Directory.Build.props`; ist der Tag neu, werden Tests ausgeführt (zufälliges Testpasswort), portable ZIP, Installer und Screenshot-ZIP erstellt, `SHA256SUMS.txt` berechnet und ein GitHub-Release `v<Version>` veröffentlicht. Ein Release entsteht nur bei erhöhter Versionsnummer.

---

## 16. Durchgeführte und nicht durchgeführte Prüfungen

**Durchgeführt (automatisiert, ausschließlich fiktive Daten):**
| Prüfung | Ergebnis |
|---|---|
| Build aller Projekte (Linux und Windows-Release-Build) | erfolgreich, **0 Warnungen** |
| xUnit-Tests (38): Bootstrap/Anmeldung/Kernfunktionen, PC-Namen-Bereinigung/-Validierung/-Auflösung, **Referenzdatensatz der Auswertungslogik** (keine Doppelzählung, Alter zum Interventionszeitpunkt inkl. Geburtstagsgrenze, Device-Ein-/Ausschluss und -Kombination, Stichwortsuche, Deskriptivstatistik mit fehlenden Werten, Zählebenen), **13 Sicherheitstests** (Pflicht-Passwortwechsel, Geräteschlüssel-Ablage inkl. Umstellung alter Klartextdateien, Hash-Neuberechnung, manipulierte Iterationszahl, Fehlversuch-/Sperrprotokoll, Rechte für Verlauf/Filter/Schreibzugriffe, Trigger-Bereinigung, Systemtabellen in der Replikation, Abweisung fremder Peers, Portprüfung, CSV-Formelschutz) | 38/38 bestanden, zusätzlich im Windows-Release-Workflow (dort mit echter Windows-DPAPI) |
| Paketprüfung `dotnet list package --vulnerable --include-transitive` | keine verwundbaren Pakete |
| Code-Review nach OWASP Top 10:2025 | 9 Befunde in 7 Kategorien behoben, siehe Prüfbericht |
| Mehrknotentest mit 3 Clients, adressiert über den PC-Namen: Netzgründung, Beitritt per Vollkopie, gegenseitige mTLS-Registrierung, gleichzeitige konkurrierende Änderungen und Löschungen, Offline-Client, transitive Weiterleitung, Nachlauf | **identischer Datenstand (Digest) inkl. identischer Konfliktliste auf allen Clients**, keine zurückgestellten Einträge |
| Headless-Oberflächentest: alle 11 Module, alle 17 Einstellungsbereiche, alle Auswertungsansichten, Peer-Dialoge, Tastaturkürzel, Versionsinformationen bei **1600 × 940** und **1280 × 800** | ohne Laufzeitfehler, visuell geprüft |

**Nicht durchgeführt (bei Inbetriebnahme durch Klinik/IT vorzunehmen):**
- Inbetriebnahmetest auf den Windows-10/11-Zielrechnern im Kliniknetz (Installer, Verknüpfungen, Firewall-Regel, DNS-Auflösung der PC-Namen, Virenschutz) – „Alle prüfen“ muss für jeden Client „OK“ melden.
- Last-/Langzeittest mit mehr als 3 Clients und mehr als 100 000 Interventionen; Ausfallsimulation (Stromausfall, Netzunterbrechung während Vollkopie).
- Test mit Klinik-Firewall/Proxy, externer Penetrationstest, Fuzzing des Peer-Protokolls, Datenschutz-Folgenabschätzung, Barrierefreiheitsprüfung.
- DPAPI-Umstellung des Geräteschlüssels auf einem realen Windows-Klinikrechner (automatisiert nur auf dem Windows-Build-Rechner von GitHub geprüft).
- Ziehen und Ablegen mit der Maus (Termine, Aufklärungen, Kalender) nach Umstellung auf die aktuelle Avalonia-Schnittstelle: Datenformat automatisiert geprüft, die Mausbedienung selbst nur auf realem Windows prüfbar.
- Test bei Windows-Anzeigeskalierung 125–200 % auf realer Hardware (headless nur 100 %).
- Fachliche Abnahme durch die Klinik für Neuroradiologie.

---

## 17. Bekannte Einschränkungen
| Bereich | Einschränkung |
|---|---|
| Verschlüsselung ruhender Daten | keine anwendungsseitige Datenbankverschlüsselung → BitLocker/EFS des Arbeitsplatzes |
| Sicherungen | geprüft, aber nicht anwendungsseitig verschlüsselt → nur auf freigegebenem, verschlüsseltem Speicherort |
| Pseudonymtabelle | bewusst nicht repliziert (je Client lokal); gleiche Pseudonyme nur innerhalb desselben Clients |
| Konflikterkennung | nacheinander auf getrennten Clients ohne zwischenzeitlichen Abgleich vorgenommene Änderungen desselben Feldes gelten ebenfalls als Konflikt (eher zu viele als zu wenige) |
| Aktualität | geschlossene/offline Clients erhalten Änderungen erst beim nächsten gemeinsamen Online-Zeitraum |
| Code-Signatur | `NEOS.exe` und Installer nicht signiert → SmartScreen-Hinweis möglich; Signatur mit klinikeigenem Zertifikat empfohlen |
| Windows-Anmeldung | nur mit Domänenkonto und ausdrücklicher Zuordnung zu einem NEOS-Benutzer |
| Vertrauensmodell | eingetragene Clients und Administratoren sind vollständig vertrauenswürdig (serverlose Replikation aller fachlichen Daten) |
| Zwischenablage | Strg+C überträgt Zellinhalte unverändert; in Excel eingefügte Texte mit führendem „=“ werden dort als Formel gelesen (Exporte sind neutralisiert) |
| Datenordner kopieren | Geräteschlüssel ist an den Rechner gebunden: auf einem anderen PC Ordner `Data\Zertifikat` entfernen, neue Geräteidentität auf den anderen Clients eintragen |

---

## 18. Weiterführende Dokumentation
- [Betriebs-, Installations- und IT-Hinweise](docs/Benutzer-und-IT-Hinweise.md) (im Release als `LIESMICH.md`)
- [Sicherheitsprüfung nach OWASP Top 10:2025](docs/Sicherheitspruefung-OWASP-Top10.md)
- [Bildschirmansichten](docs/screenshots)
- Gestaltungsvorlagen: [`docs/design`](docs/design)

---

<div align="center">
<sub>NEOS · Klinik für Neuroradiologie · Klinikum St. Georg Leipzig · Entwicklungs- und Testdaten ausschließlich fiktiv</sub>
</div>
