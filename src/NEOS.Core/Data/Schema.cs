namespace NEOS.Core.Data;

/// <summary>
/// Versioniertes Datenbankschema. Jede Migration wird genau einmal in einer Transaktion ausgeführt;
/// die erreichte Version steht in meta.schema_version. Neue Migrationen werden ausschließlich angehängt.
/// </summary>
public static class Schema
{
    public const int CurrentVersion = 5;

    public static readonly string[] Migrations =
    {
        // ---------- Migration 1: Grundschema ----------
        """
        CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT);
        CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT, modified_by TEXT, modified_at TEXT);

        -- Generische Stammdaten (Stationen, Status, Arbeitsbereiche, Rollen, Hersteller, Kategorien ...)
        CREATE TABLE lookups(
          id INTEGER PRIMARY KEY,
          category TEXT NOT NULL,
          name TEXT NOT NULL,
          short_code TEXT,
          color TEXT,
          text_color TEXT,
          icon TEXT,
          sort_order INTEGER NOT NULL DEFAULT 0,
          active INTEGER NOT NULL DEFAULT 1,
          flags INTEGER NOT NULL DEFAULT 0,
          extra TEXT,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_lookups_cat ON lookups(category, sort_order);

        CREATE TABLE staff(
          id INTEGER PRIMARY KEY,
          name TEXT NOT NULL,
          first_name TEXT,
          title TEXT,
          short_code TEXT,
          function TEXT,
          color TEXT,
          sort_order INTEGER NOT NULL DEFAULT 0,
          active INTEGER NOT NULL DEFAULT 1,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);

        CREATE TABLE users(
          id INTEGER PRIMARY KEY,
          username TEXT NOT NULL UNIQUE COLLATE NOCASE,
          display_name TEXT,
          position TEXT,
          staff_id INTEGER REFERENCES staff(id) ON DELETE SET NULL,
          role TEXT NOT NULL DEFAULT 'lesen',
          permissions TEXT,
          password_hash TEXT, password_salt TEXT, password_iter INTEGER,
          windows_login INTEGER NOT NULL DEFAULT 0,
          active INTEGER NOT NULL DEFAULT 1,
          must_change_password INTEGER NOT NULL DEFAULT 0,
          last_login TEXT,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);

        CREATE TABLE patients(
          id INTEGER PRIMARY KEY,
          last_name TEXT NOT NULL,
          first_name TEXT,
          birth_date TEXT,
          birth_year INTEGER,
          sex TEXT,
          patient_no TEXT,
          station_id INTEGER REFERENCES lookups(id),
          diagnosis TEXT,
          notes TEXT,
          deleted INTEGER NOT NULL DEFAULT 0,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_patients_name ON patients(last_name, first_name);
        CREATE INDEX ix_patients_no ON patients(patient_no);

        CREATE TABLE cases(
          id INTEGER PRIMARY KEY,
          patient_id INTEGER NOT NULL REFERENCES patients(id) ON DELETE CASCADE,
          case_no TEXT,
          admission_date TEXT,
          discharge_date TEXT,
          station_id INTEGER REFERENCES lookups(id),
          diagnosis TEXT,
          notes TEXT,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_cases_patient ON cases(patient_id);
        CREATE INDEX ix_cases_no ON cases(case_no);

        -- Termine (Untersuchungen und Interventionen). kind = 'exam' | 'intervention'
        CREATE TABLE appointments(
          id INTEGER PRIMARY KEY,
          date TEXT NOT NULL,
          time TEXT,
          duration_planned INTEGER,
          duration_actual INTEGER,
          start_actual TEXT,
          end_actual TEXT,
          workarea_id INTEGER REFERENCES lookups(id),
          patient_id INTEGER REFERENCES patients(id),
          case_id INTEGER REFERENCES cases(id) ON DELETE SET NULL,
          kind TEXT NOT NULL DEFAULT 'exam',
          exam_label TEXT,
          station_id INTEGER REFERENCES lookups(id),
          status_id INTEGER REFERENCES lookups(id),
          itn INTEGER,
          urgency_id INTEGER REFERENCES lookups(id),
          anesthesia_planned_id INTEGER REFERENCES lookups(id),
          anesthesia_actual_id INTEGER REFERENCES lookups(id),
          diagnosis TEXT,
          indication TEXT,
          consent_status_id INTEGER REFERENCES lookups(id),
          material_need TEXT,
          specifics TEXT,
          responsible_staff_id INTEGER REFERENCES staff(id),
          staff_text TEXT,
          notes TEXT,
          deleted INTEGER NOT NULL DEFAULT 0,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_app_date ON appointments(date, time);
        CREATE INDEX ix_app_patient ON appointments(patient_id);
        CREATE INDEX ix_app_kind ON appointments(kind, date);

        -- Interventionsarten / Teilprozeduren einer Intervention (n:m)
        CREATE TABLE procedures(
          id INTEGER PRIMARY KEY,
          appointment_id INTEGER NOT NULL REFERENCES appointments(id) ON DELETE CASCADE,
          type_id INTEGER NOT NULL REFERENCES lookups(id),
          type_name TEXT,
          sort_order INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX ix_proc_app ON procedures(appointment_id);
        CREATE INDEX ix_proc_type ON procedures(type_id);

        -- Beteiligte Mitarbeiter mit Beteiligungsrolle (mehrere Rollen = mehrere Zeilen)
        CREATE TABLE participants(
          id INTEGER PRIMARY KEY,
          appointment_id INTEGER NOT NULL REFERENCES appointments(id) ON DELETE CASCADE,
          staff_id INTEGER NOT NULL REFERENCES staff(id),
          role_id INTEGER REFERENCES lookups(id),
          sort_order INTEGER NOT NULL DEFAULT 0,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_part_app ON participants(appointment_id);
        CREATE INDEX ix_part_staff ON participants(staff_id, role_id);

        -- Materialstammdaten
        CREATE TABLE products(
          id INTEGER PRIMARY KEY,
          name TEXT NOT NULL,
          manufacturer_id INTEGER REFERENCES lookups(id),
          category_id INTEGER REFERENCES lookups(id),
          model TEXT,
          sizes TEXT,
          ref_no TEXT,
          aliases TEXT,
          coating TEXT,
          composition TEXT,
          generation TEXT,
          inner_diameter TEXT,
          outer_diameter TEXT,
          properties TEXT,
          favorite INTEGER NOT NULL DEFAULT 0,
          active INTEGER NOT NULL DEFAULT 1,
          notes TEXT,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_products_name ON products(name);

        -- Verwendete Materialien: eine Zeile je Materialposition; Produktangaben als historische Momentaufnahme
        CREATE TABLE materials(
          id INTEGER PRIMARY KEY,
          appointment_id INTEGER NOT NULL REFERENCES appointments(id) ON DELETE CASCADE,
          product_id INTEGER REFERENCES products(id),
          product_name TEXT,
          manufacturer TEXT,
          category TEXT,
          model TEXT,
          diameter REAL,
          length REAL,
          inner_diameter REAL,
          outer_diameter REAL,
          size_text TEXT,
          quantity INTEGER NOT NULL DEFAULT 1,
          ref_no TEXT,
          lot_no TEXT,
          udi TEXT,
          coating TEXT,
          composition TEXT,
          generation TEXT,
          usage_status_id INTEGER REFERENCES lookups(id),
          implanted INTEGER,
          properties TEXT,
          notes TEXT,
          sort_order INTEGER NOT NULL DEFAULT 0,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_mat_app ON materials(appointment_id);
        CREATE INDEX ix_mat_product ON materials(product_id);
        CREATE INDEX ix_mat_lot ON materials(lot_no);

        CREATE TABLE consents(
          id INTEGER PRIMARY KEY,
          date TEXT NOT NULL,
          time TEXT,
          patient_id INTEGER REFERENCES patients(id),
          appointment_id INTEGER REFERENCES appointments(id) ON DELETE SET NULL,
          station_id INTEGER REFERENCES lookups(id),
          planned_intervention TEXT,
          workarea_id INTEGER REFERENCES lookups(id),
          staff_id INTEGER REFERENCES staff(id),
          status_id INTEGER REFERENCES lookups(id),
          category_id INTEGER REFERENCES lookups(id),
          notes TEXT,
          deleted INTEGER NOT NULL DEFAULT 0,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_consent_date ON consents(date);
        CREATE INDEX ix_consent_app ON consents(appointment_id);

        -- Individuell konfigurierbare Datenfelder (module: intervention|material|patient), scope_id = Interventionsart bzw. Device-Kategorie
        CREATE TABLE custom_fields(
          id INTEGER PRIMARY KEY,
          module TEXT NOT NULL,
          scope_id INTEGER REFERENCES lookups(id),
          name TEXT NOT NULL,
          description TEXT,
          field_type TEXT NOT NULL,
          unit TEXT,
          options TEXT,
          min_value REAL,
          max_value REAL,
          required INTEGER NOT NULL DEFAULT 0,
          visible INTEGER NOT NULL DEFAULT 1,
          in_query INTEGER NOT NULL DEFAULT 1,
          in_export INTEGER NOT NULL DEFAULT 1,
          sort_order INTEGER NOT NULL DEFAULT 0,
          active INTEGER NOT NULL DEFAULT 1,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);

        CREATE TABLE custom_values(
          id INTEGER PRIMARY KEY,
          field_id INTEGER NOT NULL REFERENCES custom_fields(id),
          entity_id INTEGER NOT NULL,
          value_text TEXT,
          value_num REAL,
          version INTEGER NOT NULL DEFAULT 1,
          created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT,
          UNIQUE(field_id, entity_id));
        CREATE INDEX ix_cv_entity ON custom_values(entity_id);

        -- Wochenplan: Vorlagen, Wochen (mit Zeilen-Momentaufnahme), Zellen
        CREATE TABLE wp_templates(
          id INTEGER PRIMARY KEY, name TEXT NOT NULL, is_default INTEGER NOT NULL DEFAULT 0, notes TEXT,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE TABLE wp_template_rows(
          id INTEGER PRIMARY KEY,
          template_id INTEGER NOT NULL REFERENCES wp_templates(id) ON DELETE CASCADE,
          sort_order INTEGER NOT NULL DEFAULT 0,
          group_label TEXT, label TEXT NOT NULL, time_text TEXT, color TEXT, icon TEXT, min_height INTEGER,
          row_key TEXT,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE TABLE wp_weeks(
          id INTEGER PRIMARY KEY, iso_year INTEGER NOT NULL, iso_week INTEGER NOT NULL,
          template_id INTEGER, template_name TEXT, notes TEXT,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT,
          UNIQUE(iso_year, iso_week));
        CREATE TABLE wp_rows(
          id INTEGER PRIMARY KEY,
          week_id INTEGER NOT NULL REFERENCES wp_weeks(id) ON DELETE CASCADE,
          sort_order INTEGER NOT NULL DEFAULT 0,
          group_label TEXT, label TEXT NOT NULL, time_text TEXT, color TEXT, icon TEXT, min_height INTEGER,
          row_key TEXT,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE INDEX ix_wprows_week ON wp_rows(week_id);
        CREATE TABLE wp_cells(
          id INTEGER PRIMARY KEY,
          row_id INTEGER NOT NULL REFERENCES wp_rows(id) ON DELETE CASCADE,
          day INTEGER NOT NULL,
          text TEXT,
          source TEXT NOT NULL DEFAULT 'manual',
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT,
          UNIQUE(row_id, day));
        CREATE TABLE wp_recurring(
          id INTEGER PRIMARY KEY,
          row_key TEXT NOT NULL,
          weekday INTEGER NOT NULL,
          text TEXT NOT NULL,
          interval_weeks INTEGER NOT NULL DEFAULT 1,
          start_date TEXT,
          end_date TEXT,
          active INTEGER NOT NULL DEFAULT 1,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);

        -- Dienstplanung (Diensttypen = lookups category 'duty_type')
        CREATE TABLE duties(
          id INTEGER PRIMARY KEY,
          date TEXT NOT NULL,
          staff_id INTEGER NOT NULL REFERENCES staff(id),
          duty_type_id INTEGER NOT NULL REFERENCES lookups(id),
          start_time TEXT, end_time TEXT,
          notes TEXT,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT,
          UNIQUE(date, staff_id, duty_type_id));
        CREATE INDEX ix_duties_date ON duties(date);

        CREATE TABLE tasks(
          id INTEGER PRIMARY KEY,
          title TEXT NOT NULL,
          description TEXT,
          priority_id INTEGER REFERENCES lookups(id),
          created_date TEXT,
          due_date TEXT,
          status_id INTEGER REFERENCES lookups(id),
          followup_date TEXT,
          done_date TEXT,
          recurrence TEXT,
          notes TEXT,
          archived INTEGER NOT NULL DEFAULT 0,
          deleted INTEGER NOT NULL DEFAULT 0,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE TABLE task_assignees(
          task_id INTEGER NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
          staff_id INTEGER NOT NULL REFERENCES staff(id),
          PRIMARY KEY(task_id, staff_id));

        CREATE TABLE saved_queries(
          id INTEGER PRIMARY KEY, name TEXT NOT NULL, description TEXT, owner TEXT, shared INTEGER NOT NULL DEFAULT 0,
          definition TEXT NOT NULL,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);
        CREATE TABLE reports(
          id INTEGER PRIMARY KEY, name TEXT NOT NULL, query_id INTEGER REFERENCES saved_queries(id) ON DELETE SET NULL,
          config TEXT, owner TEXT, shared INTEGER NOT NULL DEFAULT 1,
          version INTEGER NOT NULL DEFAULT 1, created_at TEXT, created_by TEXT, modified_at TEXT, modified_by TEXT);

        -- Änderungsprotokoll: nur Einfügen erlaubt, Hash-Kette zur Manipulationserkennung
        CREATE TABLE audit_log(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          ts TEXT NOT NULL,
          user_name TEXT,
          action TEXT NOT NULL,
          entity TEXT,
          entity_id INTEGER,
          field TEXT,
          old_value TEXT,
          new_value TEXT,
          info TEXT,
          prev_hash TEXT,
          hash TEXT);
        CREATE INDEX ix_audit_entity ON audit_log(entity, entity_id);
        CREATE INDEX ix_audit_ts ON audit_log(ts);
        CREATE TRIGGER audit_no_update BEFORE UPDATE ON audit_log BEGIN SELECT RAISE(ABORT, 'Änderungsprotokoll ist schreibgeschützt'); END;
        CREATE TRIGGER audit_no_delete BEFORE DELETE ON audit_log BEGIN SELECT RAISE(ABORT, 'Änderungsprotokoll ist schreibgeschützt'); END;

        CREATE TABLE backup_log(id INTEGER PRIMARY KEY, ts TEXT, file TEXT, ok INTEGER, message TEXT, user_name TEXT);
        """,
        // ---------- Migration 2: Sichten für Auswertungen und Dokumentation ----------
        """
        CREATE VIEW v_interventions AS
          SELECT a.*, p.last_name, p.first_name, p.birth_date, p.birth_year, p.sex, p.patient_no, c.case_no
          FROM appointments a
          LEFT JOIN patients p ON p.id = a.patient_id
          LEFT JOIN cases c ON c.id = a.case_id
          WHERE a.kind = 'intervention' AND a.deleted = 0;
        """,
        // ---------- Migration 3: serverlose Replikation (Hash-Kette je Client/Knoten) ----------
        """
        ALTER TABLE audit_log ADD COLUMN node INTEGER NOT NULL DEFAULT 0;
        CREATE INDEX ix_audit_node ON audit_log(node, id);
        """,
        // ---------- Migration 4: Aufgabenserien (stabile Regel-ID für wiederkehrende Aufgaben), Konfliktauflösung ----------
        """
        ALTER TABLE tasks ADD COLUMN series_id INTEGER;
        UPDATE tasks SET series_id = id WHERE recurrence IS NOT NULL AND recurrence <> 'none';
        """,
        // ---------- Migration 5: replizierte Konfliktübersicht (identisch auf allen Clients, Auflösung wird synchronisiert) ----------
        """
        CREATE TABLE sync_conflicts(
          id INTEGER PRIMARY KEY, ts TEXT NOT NULL, tbl TEXT NOT NULL, pk TEXT NOT NULL, col TEXT,
          kept_value TEXT, other_value TEXT, kept_hlc TEXT, other_hlc TEXT, other_origin INTEGER, kind TEXT NOT NULL,
          resolved INTEGER NOT NULL DEFAULT 0, resolved_by TEXT, resolved_at TEXT, resolution TEXT);
        CREATE INDEX ix_sync_conflicts_open ON sync_conflicts(resolved, ts);
        CREATE INDEX ix_sync_conflicts_rec ON sync_conflicts(tbl, pk);
        """
    };
}
