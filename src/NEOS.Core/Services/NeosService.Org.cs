using System.Globalization;
using System.Security.Cryptography;
using Dapper;
using Microsoft.Data.Sqlite;
using NEOS.Core.Data;
using NEOS.Core.Models;
using NEOS.Core.Query;
using NEOS.Core.Sync;
using NEOS.Core.Util;

namespace NEOS.Core.Services;

public sealed partial class NeosService
{
    // ================================================================ Wochenplan

    public WeekPlan GetWeek(int isoYear, int isoWeek)
    {
        Need(Perm.View);
        if (isoWeek < 1 || isoWeek > DateUtil.IsoWeeksInYear(isoYear)) throw new NeosException("Ungültige Kalenderwoche.", "validation");
        return Read(c =>
        {
            var w = c.QueryFirstOrDefault<WeekPlan>("SELECT id, iso_year, iso_week, template_name, notes FROM wp_weeks WHERE iso_year=@y AND iso_week=@w", new { y = isoYear, w = isoWeek });
            if (w != null)
            {
                w.Rows = c.Query<WpRow>("SELECT *, week_id AS parent_id FROM wp_rows WHERE week_id=@id ORDER BY sort_order, id", new { id = w.Id }).ToList();
                w.Cells = c.Query<WpCell>("SELECT wc.* FROM wp_cells wc JOIN wp_rows r ON r.id=wc.row_id WHERE r.week_id=@id", new { id = w.Id }).ToList();
                return w;
            }
            var t = c.QueryFirstOrDefault<WpTemplate>("SELECT * FROM wp_templates ORDER BY is_default DESC, id LIMIT 1");
            var prev = new WeekPlan { Id = 0, IsoYear = isoYear, IsoWeek = isoWeek, TemplateName = t?.Name };
            if (t != null)
            {
                prev.Rows = c.Query<WpRow>("SELECT *, template_id AS parent_id FROM wp_template_rows WHERE template_id=@id ORDER BY sort_order, id", new { id = t.Id }).ToList();
                foreach (var r in prev.Rows) r.Id = -r.Id; // Vorschau-Zeilen (negativ = Vorlagenzeile)
                // Vorschau wiederkehrender Einträge
                foreach (var (row, day, text) in RecurringFor(c, null, isoYear, isoWeek, prev.Rows))
                    prev.Cells.Add(new WpCell { RowId = row.Id, Day = day, Text = text, Source = "recurring" });
            }
            return prev;
        });
    }

    private static IEnumerable<(WpRow row, int day, string text)> RecurringFor(SqliteConnection c, SqliteTransaction? tx, int y, int w, List<WpRow> rows)
    {
        var monday = DateUtil.MondayOfIsoWeek(y, w);
        foreach (var r in c.Query<WpRecurring>("SELECT * FROM wp_recurring WHERE active=1", transaction: tx))
        {
            if (r.Weekday is < 0 or > 4) continue;
            var day = monday.AddDays(r.Weekday);
            var start = DateUtil.ParseDate(r.StartDate);
            var end = DateUtil.ParseDate(r.EndDate);
            if (start is { } s && day < s) continue;
            if (end is { } e && day > e) continue;
            if (r.IntervalWeeks > 1)
            {
                var anchor = DateUtil.MondayOf(start ?? new DateOnly(2000, 1, 3));
                var weeks = (monday.DayNumber - anchor.DayNumber) / 7;
                if (weeks % r.IntervalWeeks != 0) continue;
            }
            var row = rows.FirstOrDefault(x => x.RowKey == r.RowKey);
            if (row != null) yield return (row, r.Weekday, r.Text);
        }
    }

    public long EnsureWeek(int isoYear, int isoWeek, long? templateId)
    {
        Need(Perm.WeekplanEdit);
        return Write((c, tx) => EnsureWeekRaw(c, tx, isoYear, isoWeek, templateId));
    }

    private long EnsureWeekRaw(SqliteConnection c, SqliteTransaction tx, int y, int w, long? templateId)
    {
        var id = c.ExecuteScalar<long?>("SELECT id FROM wp_weeks WHERE iso_year=@y AND iso_week=@w", new { y, w }, tx);
        if (id != null) return id.Value;
        var t = templateId is null
            ? c.QueryFirstOrDefault<WpTemplate>("SELECT * FROM wp_templates ORDER BY is_default DESC, id LIMIT 1", transaction: tx)
            : c.QueryFirstOrDefault<WpTemplate>("SELECT * FROM wp_templates WHERE id=@id", new { id = templateId }, tx);
        if (t is null) throw new NeosException("Es ist keine Wochenplanvorlage vorhanden.", "validation");
        var wid = InsertRaw(c, tx, "wp_weeks", new() { ["iso_year"] = (long)y, ["iso_week"] = (long)w, ["template_id"] = t.Id, ["template_name"] = t.Name });
        // Momentaufnahme der Vorlagenzeilen: spätere Vorlagenänderungen verändern diese Woche nicht
        c.Execute(@"INSERT INTO wp_rows(id,week_id,sort_order,group_label,label,time_text,color,icon,min_height,row_key,created_at,created_by)
            SELECT neos_detid('wpr', @wid, id),@wid,sort_order,group_label,label,time_text,color,icon,min_height,row_key,@at,@by FROM wp_template_rows WHERE template_id=@t ORDER BY sort_order",
            new { wid, t = t.Id, at = DateUtil.NowIso(), by = User }, tx);
        var rows = c.Query<WpRow>("SELECT * FROM wp_rows WHERE week_id=@wid", new { wid }, tx).ToList();
        foreach (var g in RecurringFor(c, tx, y, w, rows).GroupBy(x => (x.row.Id, x.day)))
            c.Execute("INSERT INTO wp_cells(id,row_id,day,text,source,created_at,created_by,modified_at,modified_by) VALUES(neos_detid('wpc', @r, @d),@r,@d,@t,'recurring',@at,@by,@at,@by)",
                new { r = g.Key.Id, d = g.Key.day, t = string.Join("\n", g.Select(x => x.text)), at = DateUtil.NowIso(), by = User }, tx);
        Audit(c, tx, "insert", "wp_weeks", wid, info: $"KW {w}/{y} aus Vorlage „{t.Name}“");
        return wid;
    }

    /// <summary>Speichert Wochenplanzellen. Version = zuletzt gelesene Zellversion (0 = Zelle war leer/neu); Abweichung → Konflikt.</summary>
    public void SetWeekCells(long weekId, List<WpCell> cells, bool force)
    {
        Need(Perm.WeekplanEdit);
        Write((c, tx) =>
        {
            foreach (var cell in cells)
            {
                if (cell.Day is < 0 or > 6) throw new NeosException("Ungültiger Tag.", "validation");
                var rowWeek = c.ExecuteScalar<long?>("SELECT week_id FROM wp_rows WHERE id=@r", new { r = cell.RowId }, tx);
                if (rowWeek != weekId) throw new NeosException("Die Zeile gehört nicht zu dieser Woche (Ansicht veraltet).", "conflict");
                var cur = c.QueryFirstOrDefault<WpCell>("SELECT * FROM wp_cells WHERE row_id=@r AND day=@d", new { r = cell.RowId, d = cell.Day }, tx);
                var text = string.IsNullOrWhiteSpace(cell.Text) ? null : cell.Text.TrimEnd();
                if (cur is null)
                {
                    if (text is null) continue;
                    if (!force && cell.Version > 0) throw new NeosException("Bearbeitungskonflikt: Die Zelle wurde zwischenzeitlich geleert.", "conflict");
                    c.Execute("INSERT INTO wp_cells(id,row_id,day,text,source,created_at,created_by,modified_at,modified_by) VALUES(neos_detid('wpc', @r, @d),@r,@d,@t,@s,@at,@by,@at,@by)",
                        new { r = cell.RowId, d = cell.Day, t = text, s = cell.Source ?? "manual", at = DateUtil.NowIso(), by = User }, tx);
                    Audit(c, tx, "update", "wp_cells", cell.RowId, $"Tag {cell.Day}", null, text, $"Woche {weekId}");
                }
                else
                {
                    if (cur.Text == text) continue;
                    if (!force && cur.Version != cell.Version)
                        throw new NeosException($"Bearbeitungskonflikt: Die Zelle wurde zwischenzeitlich von {cur.ModifiedBy} geändert („{cur.Text}“). Die Ansicht wird aktualisiert.", "conflict");
                    c.Execute("UPDATE wp_cells SET text=@t, source=@s, version=version+1, modified_at=@at, modified_by=@by WHERE id=@id",
                        new { t = text, s = cell.Source ?? "manual", at = DateUtil.NowIso(), by = User, id = cur.Id }, tx);
                    Audit(c, tx, "update", "wp_cells", cell.RowId, $"Tag {cell.Day}", cur.Text, text, $"Woche {weekId}");
                }
            }
            c.Execute("UPDATE wp_weeks SET version=version+1, modified_at=@at, modified_by=@by WHERE id=@w", new { w = weekId, at = DateUtil.NowIso(), by = User }, tx);
        });
    }

    public int CopyWeek(int srcYear, int srcWeek, int dstYear, int dstWeek, bool overwrite)
    {
        Need(Perm.WeekplanEdit);
        if (srcYear == dstYear && srcWeek == dstWeek) throw new NeosException("Quell- und Zielwoche sind identisch.", "validation");
        return Write((c, tx) =>
        {
            var srcId = c.ExecuteScalar<long?>("SELECT id FROM wp_weeks WHERE iso_year=@y AND iso_week=@w", new { y = srcYear, w = srcWeek }, tx)
                        ?? throw new NeosException($"KW {srcWeek}/{srcYear} ist nicht angelegt.", "validation");
            var dstId = c.ExecuteScalar<long?>("SELECT id FROM wp_weeks WHERE iso_year=@y AND iso_week=@w", new { y = dstYear, w = dstWeek }, tx);
            if (dstId is { } d0 && !overwrite && c.ExecuteScalar<long>("SELECT count(*) FROM wp_cells wc JOIN wp_rows r ON r.id=wc.row_id WHERE r.week_id=@d AND wc.text IS NOT NULL AND wc.source='manual'", new { d = d0 }, tx) > 0)
                throw new NeosException($"KW {dstWeek}/{dstYear} enthält bereits Einträge. Überschreiben bestätigen?", "confirm");
            if (dstId is { } d1 && overwrite)
            {
                // Zielwoche erhält die Zeilenstruktur der Quellwoche
                c.Execute("DELETE FROM wp_rows WHERE week_id=@d", new { d = d1 }, tx);
                Audit(c, tx, "update", "wp_weeks", d1, info: "Inhalte überschrieben durch Kopie");
            }
            var dst = dstId ?? InsertRaw(c, tx, "wp_weeks", new() { ["iso_year"] = (long)dstYear, ["iso_week"] = (long)dstWeek, ["template_name"] = $"Kopie KW {srcWeek}/{srcYear}" });
            var srcRows = c.Query<WpRow>("SELECT * FROM wp_rows WHERE week_id=@s ORDER BY sort_order, id", new { s = srcId }, tx).ToList();
            var dstRows = c.Query<WpRow>("SELECT * FROM wp_rows WHERE week_id=@d ORDER BY sort_order, id", new { d = dst }, tx).ToList();
            int n = 0;
            foreach (var r in srcRows)
            {
                var target = dstRows.FirstOrDefault(x => x.RowKey != null && x.RowKey == r.RowKey && x.Label == r.Label) ?? dstRows.FirstOrDefault(x => x.SortOrder == r.SortOrder && x.Label == r.Label);
                long rid;
                if (target is null)
                {
                    rid = c.ExecuteScalar<long>(@"INSERT INTO wp_rows(id,week_id,sort_order,group_label,label,time_text,color,icon,min_height,row_key,created_at,created_by)
                        VALUES(neos_detid('wpr', @d, COALESCE(@k, @l), @s),@d,@s,@g,@l,@t,@c,@i,@h,@k,@at,@by); SELECT last_insert_rowid();",
                        new { d = dst, s = r.SortOrder, g = r.GroupLabel, l = r.Label, t = r.TimeText, c = r.Color, i = r.Icon, h = r.MinHeight, k = r.RowKey, at = DateUtil.NowIso(), by = User }, tx);
                }
                else rid = target.Id;
                n += c.Execute(@"INSERT INTO wp_cells(id,row_id,day,text,source,created_at,created_by,modified_at,modified_by)
                    SELECT neos_detid('wpc', @rid, day), @rid, day, text, source, @at, @by, @at, @by FROM wp_cells WHERE row_id=@src AND text IS NOT NULL
                    ON CONFLICT(row_id,day) DO UPDATE SET text=excluded.text, source=excluded.source, version=version+1, modified_at=excluded.modified_at, modified_by=excluded.modified_by",
                    new { rid, src = r.Id, at = DateUtil.NowIso(), by = User }, tx);
            }
            Audit(c, tx, "copy", "wp_weeks", dst, info: $"KW {srcWeek}/{srcYear} → KW {dstWeek}/{dstYear}, {n} Zellen");
            return n;
        });
    }

    public List<WeekRef> ListWeeks()
    {
        Need(Perm.View);
        return Read(c => c.Query<WeekRef>(@"SELECT w.id, w.iso_year, w.iso_week, w.template_name, w.modified_at,
            (SELECT count(*) FROM wp_cells wc JOIN wp_rows r ON r.id=wc.row_id WHERE r.week_id=w.id AND wc.text IS NOT NULL) AS filled_cells
            FROM wp_weeks w ORDER BY w.iso_year DESC, w.iso_week DESC").ToList());
    }

    public List<WpRow> GetTemplateRows(long templateId)
    {
        Need(Perm.View);
        return Read(c => c.Query<WpRow>("SELECT *, template_id AS parent_id FROM wp_template_rows WHERE template_id=@t ORDER BY sort_order, id", new { t = templateId }).ToList());
    }

    public long CopyTemplate(long templateId, string name)
    {
        Need(Perm.MasterData);
        return Write((c, tx) =>
        {
            var id = InsertRaw(c, tx, "wp_templates", new() { ["name"] = string.IsNullOrWhiteSpace(name) ? "Neue Vorlage" : name.Trim(), ["is_default"] = 0L });
            c.Execute(@"INSERT INTO wp_template_rows(id,template_id,sort_order,group_label,label,time_text,color,icon,min_height,row_key,created_at,created_by)
                SELECT neos_newid(),@id,sort_order,group_label,label,time_text,color,icon,min_height,row_key,@at,@by FROM wp_template_rows WHERE template_id=@t",
                new { id, t = templateId, at = DateUtil.NowIso(), by = User }, tx);
            Audit(c, tx, "insert", "wp_templates", id, info: $"Kopie von Vorlage {templateId}");
            _ctx.InvalidateMasterData();
            return id;
        });
    }

    public void SetDefaultTemplate(long templateId)
    {
        Need(Perm.MasterData);
        Write((c, tx) =>
        {
            c.Execute("UPDATE wp_templates SET is_default=CASE WHEN id=@t THEN 1 ELSE 0 END, version=version+1", new { t = templateId }, tx);
            Audit(c, tx, "update", "wp_templates", templateId, "is_default", null, 1);
        });
        _ctx.InvalidateMasterData();
    }

    public List<WpRecurring> GetRecurring() { Need(Perm.View); return Read(c => c.Query<WpRecurring>("SELECT * FROM wp_recurring ORDER BY weekday, row_key").ToList()); }

    /// <summary>Ersetzt die Zeilenstruktur einer Woche durch eine Vorlage; vorhandene Inhalte werden über den Zeilenschlüssel übernommen.</summary>
    public void ReplaceWeekRows(long weekId, long templateId)
    {
        Need(Perm.WeekplanEdit);
        Write((c, tx) =>
        {
            var old = c.Query<WpRow>("SELECT * FROM wp_rows WHERE week_id=@w", new { w = weekId }, tx).ToList();
            var oldCells = c.Query<WpCell>("SELECT wc.* FROM wp_cells wc JOIN wp_rows r ON r.id=wc.row_id WHERE r.week_id=@w", new { w = weekId }, tx).ToList();
            var tname = c.ExecuteScalar<string>("SELECT name FROM wp_templates WHERE id=@t", new { t = templateId }, tx);
            c.Execute("DELETE FROM wp_rows WHERE week_id=@w", new { w = weekId }, tx);
            c.Execute(@"INSERT INTO wp_rows(id,week_id,sort_order,group_label,label,time_text,color,icon,min_height,row_key,created_at,created_by)
                SELECT neos_detid('wpr', @w, id),@w,sort_order,group_label,label,time_text,color,icon,min_height,row_key,@at,@by FROM wp_template_rows WHERE template_id=@t",
                new { w = weekId, t = templateId, at = DateUtil.NowIso(), by = User }, tx);
            var rows = c.Query<WpRow>("SELECT * FROM wp_rows WHERE week_id=@w", new { w = weekId }, tx).ToList();
            var lost = 0;
            foreach (var oc in oldCells.Where(x => x.Text != null))
            {
                var orow = old.First(r => r.Id == oc.RowId);
                var nrow = rows.FirstOrDefault(r => r.RowKey == orow.RowKey && (orow.RowKey != null || r.Label == orow.Label));
                if (nrow is null) { lost++; continue; }
                c.Execute("INSERT INTO wp_cells(id,row_id,day,text,source,created_at,created_by,modified_at,modified_by) VALUES(neos_detid('wpc', @r, @d),@r,@d,@t,@s,@at,@by,@at,@by) ON CONFLICT(row_id,day) DO NOTHING",
                    new { r = nrow.Id, d = oc.Day, t = oc.Text, s = oc.Source, at = DateUtil.NowIso(), by = User }, tx);
            }
            if (lost > 0) throw new NeosException($"{lost} Einträge hätten keine passende Zeile in der Vorlage. Vorgang abgebrochen.", "validation");
            c.Execute("UPDATE wp_weeks SET template_id=@t, template_name=@n, version=version+1 WHERE id=@w", new { t = templateId, n = tname, w = weekId }, tx);
            Audit(c, tx, "update", "wp_weeks", weekId, "template", null, tname);
        });
    }

    /// <summary>Übernimmt Dienste (Diensttyp mit Zuordnung „row=Zeilenschlüssel“) in den Wochenplan. Manuelle Einträge werden nur mit Zustimmung überschrieben.</summary>
    public DutyTransferResult TransferDutiesToWeek(long weekId, bool overwriteManual)
    {
        Need(Perm.WeekplanEdit);
        return Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var (y, w) = c.QueryFirst<(long y, long w)>("SELECT iso_year, iso_week FROM wp_weeks WHERE id=@id", new { id = weekId }, tx);
            var monday = DateUtil.MondayOfIsoWeek((int)y, (int)w);
            var rows = c.Query<WpRow>("SELECT * FROM wp_rows WHERE week_id=@id", new { id = weekId }, tx).ToList();
            var res = new DutyTransferResult();
            foreach (var dt in md.Of(Cat.DutyType))
            {
                var key = (dt.Extra ?? "").Split(';').Select(x => x.Split('=', 2)).FirstOrDefault(x => x.Length == 2 && x[0].Trim() == "row")?[1].Trim();
                var row = key is null ? null : rows.FirstOrDefault(r => r.RowKey == key);
                if (row is null) continue;
                for (int d = 0; d < 5; d++)
                {
                    var date = DateUtil.Iso(monday.AddDays(d));
                    var names = c.Query<long>("SELECT staff_id FROM duties WHERE date=@date AND duty_type_id=@t ORDER BY id", new { date, t = dt.Id }, tx)
                        .Select(s => md.S(s)?.Display).Where(s => s != null).ToList();
                    if (names.Count == 0) continue;
                    var text = string.Join(", ", names);
                    var cur = c.QueryFirstOrDefault<WpCell>("SELECT * FROM wp_cells WHERE row_id=@r AND day=@d", new { r = row.Id, d }, tx);
                    if (cur?.Text == text) continue;
                    if (cur?.Text != null && cur.Source != "duty" && !overwriteManual)
                    {
                        res.Skipped.Add($"{DateUtil.WeekdayShort(monday.AddDays(d))} {row.Label}: manueller Eintrag „{cur.Text}“ ≠ Dienstplan „{text}“");
                        continue;
                    }
                    c.Execute(@"INSERT INTO wp_cells(id,row_id,day,text,source,created_at,created_by,modified_at,modified_by) VALUES(neos_detid('wpc', @r, @d),@r,@d,@t,'duty',@at,@by,@at,@by)
                        ON CONFLICT(row_id,day) DO UPDATE SET text=excluded.text, source='duty', version=version+1, modified_at=excluded.modified_at, modified_by=excluded.modified_by",
                        new { r = row.Id, d, t = text, at = DateUtil.NowIso(), by = User }, tx);
                    Audit(c, tx, "update", "wp_cells", row.Id, $"Tag {d}", cur?.Text, text, "Übernahme aus Dienstplan");
                    res.Written++;
                }
            }
            return res;
        });
    }

    // ================================================================ Dienstplanung

    public List<Duty> GetDuties(string from, string to)
    {
        Need(Perm.View);
        return Read(c => c.Query<Duty>("SELECT * FROM duties WHERE date BETWEEN @f AND @t ORDER BY date, id", new { f = D(from), t = D(to) }).ToList());
    }

    public void SetDuties(string date, long staffId, List<long> dutyTypeIds)
    {
        Need(Perm.DutyEdit);
        var d = D(date);
        Write((c, tx) =>
        {
            var cur = c.Query<Duty>("SELECT * FROM duties WHERE date=@d AND staff_id=@s", new { d, s = staffId }, tx).ToList();
            foreach (var x in cur.Where(x => !dutyTypeIds.Contains(x.DutyTypeId)))
            {
                c.Execute("DELETE FROM duties WHERE id=@id", new { id = x.Id }, tx);
                Audit(c, tx, "delete", "duties", x.Id, info: $"{d} staff {staffId} type {x.DutyTypeId}");
            }
            foreach (var t in dutyTypeIds.Distinct().Where(t => cur.All(x => x.DutyTypeId != t)))
            {
                var id = InsertRaw(c, tx, "duties", new() { ["date"] = d, ["staff_id"] = staffId, ["duty_type_id"] = t });
                Audit(c, tx, "insert", "duties", id, info: $"{d} staff {staffId} type {t}");
            }
        });
    }

    public int CopyDuties(string srcFrom, string srcTo, string dstFrom, bool overwrite)
    {
        Need(Perm.DutyEdit);
        var sf = DateUtil.ParseDate(srcFrom)!.Value; var st = DateUtil.ParseDate(srcTo)!.Value; var df = DateUtil.ParseDate(dstFrom)!.Value;
        var offset = df.DayNumber - sf.DayNumber;
        var dstTo = st.AddDays(offset);
        return Write((c, tx) =>
        {
            var existing = c.ExecuteScalar<long>("SELECT count(*) FROM duties WHERE date BETWEEN @f AND @t", new { f = DateUtil.Iso(df), t = DateUtil.Iso(dstTo) }, tx);
            if (existing > 0 && !overwrite) throw new NeosException($"Im Zielzeitraum sind bereits {existing} Dienste eingetragen. Überschreiben bestätigen?", "confirm");
            if (existing > 0) c.Execute("DELETE FROM duties WHERE date BETWEEN @f AND @t", new { f = DateUtil.Iso(df), t = DateUtil.Iso(dstTo) }, tx);
            int n = 0;
            foreach (var d in c.Query<Duty>("SELECT * FROM duties WHERE date BETWEEN @f AND @t", new { f = DateUtil.Iso(sf), t = DateUtil.Iso(st) }, tx).ToList())
            {
                var nd = DateUtil.Iso(DateOnly.ParseExact(d.Date, "yyyy-MM-dd").AddDays(offset));
                InsertRaw(c, tx, "duties", new() { ["date"] = nd, ["staff_id"] = d.StaffId, ["duty_type_id"] = d.DutyTypeId, ["start_time"] = d.StartTime, ["end_time"] = d.EndTime, ["notes"] = d.Notes });
                n++;
            }
            Audit(c, tx, "copy", "duties", null, info: $"{srcFrom}–{srcTo} → ab {dstFrom}: {n} Dienste");
            return n;
        });
    }

    // ================================================================ Aufgaben

    public List<TaskItem> GetTasks(bool includeArchived)
    {
        Need(Perm.View);
        return Read(c => c.Query<TaskItem>("SELECT t.*, (SELECT group_concat(staff_id) FROM task_assignees x WHERE x.task_id=t.id) AS assignee_ids FROM tasks t WHERE t.deleted=0" +
            (includeArchived ? "" : " AND t.archived=0") + " ORDER BY t.due_date IS NULL, t.due_date, t.id").ToList());
    }

    public long CreateTask(TaskItem t)
    {
        Need(Perm.TasksEdit);
        if (string.IsNullOrWhiteSpace(t.Title)) throw new NeosException("Bitte eine Aufgabenbezeichnung eingeben.", "validation");
        return Write((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var id = InsertRaw(c, tx, "tasks", new()
            {
                ["title"] = t.Title.Trim(), ["description"] = Text.Clean(t.Description), ["priority_id"] = t.PriorityId ?? md.Of(Cat.Priority).Skip(1).FirstOrDefault()?.Id,
                ["created_date"] = DateUtil.Iso(DateUtil.Today), ["due_date"] = t.DueDate is null ? null : D(t.DueDate),
                ["status_id"] = t.StatusId ?? md.Of(Cat.TaskStatus).FirstOrDefault()?.Id, ["followup_date"] = t.FollowupDate is null ? null : D(t.FollowupDate),
                ["recurrence"] = Text.Clean(t.Recurrence), ["notes"] = Text.Clean(t.Notes),
            });
            if (!string.IsNullOrEmpty(t.Recurrence) && t.Recurrence != "none")
                c.Execute("UPDATE tasks SET series_id=id WHERE id=@id", new { id }, tx);
            foreach (var s in (t.AssigneeIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse))
                c.Execute("INSERT OR IGNORE INTO task_assignees(task_id,staff_id) VALUES(@id,@s)", new { id, s }, tx);
            Audit(c, tx, "insert", "tasks", id, info: t.Title);
            return id;
        });
    }

    public void SetTaskAssignees(long taskId, List<long> staffIds)
    {
        Need(Perm.TasksEdit);
        Write((c, tx) =>
        {
            var old = string.Join(",", c.Query<long>("SELECT staff_id FROM task_assignees WHERE task_id=@t ORDER BY staff_id", new { t = taskId }, tx));
            var neu = string.Join(",", staffIds.Distinct().OrderBy(x => x));
            if (old == neu) return;
            c.Execute("DELETE FROM task_assignees WHERE task_id=@t", new { t = taskId }, tx);
            foreach (var s in staffIds.Distinct()) c.Execute("INSERT INTO task_assignees(task_id,staff_id) VALUES(@t,@s)", new { t = taskId, s }, tx);
            c.Execute("UPDATE tasks SET version=version+1, modified_at=@at, modified_by=@by WHERE id=@t", new { t = taskId, at = DateUtil.NowIso(), by = User }, tx);
            Audit(c, tx, "update", "tasks", taskId, "assignees", old, neu);
        });
    }

    /// <summary>Erledigt eine Aufgabe; bei wiederkehrenden Aufgaben wird die Folgeaufgabe angelegt (Rückgabe: deren ID).</summary>
    public long? CompleteTask(long taskId)
    {
        Need(Perm.TasksEdit);
        return Write<long?>((c, tx) =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            var done = md.Of(Cat.TaskStatus).FirstOrDefault(l => l.Has(LookupFlags.Done)) ?? throw new NeosException("Kein Status „erledigt“ konfiguriert.", "validation");
            var t = c.QueryFirst<TaskItem>("SELECT * FROM tasks WHERE id=@id", new { id = taskId }, tx);
            PatchRaw(c, tx, "tasks", taskId, new() { ["status_id"] = done.Id, ["done_date"] = DateUtil.Iso(DateUtil.Today) }, null);
            if (string.IsNullOrEmpty(t.Recurrence) || t.Recurrence == "none") return null;
            var baseDate = DateUtil.ParseDate(t.DueDate) ?? DateUtil.Today;
            var next = t.Recurrence switch
            {
                "daily" => baseDate.AddDays(1), "weekly" => baseDate.AddDays(7), "biweekly" => baseDate.AddDays(14),
                "monthly" => baseDate.AddMonths(1), "quarterly" => baseDate.AddMonths(3), "yearly" => baseDate.AddYears(1), _ => baseDate.AddDays(7)
            };
            var fu = DateUtil.ParseDate(t.FollowupDate) is { } f ? DateUtil.Iso(f.AddDays(next.DayNumber - baseDate.DayNumber)) : null;
            // Stabile Vorkommens-ID (Serie + Fälligkeit): erkennen zwei Clients dieselbe Fälligkeit, entsteht dieselbe Aufgabe – kein Duplikat
            var series = t.SeriesId ?? t.Id;
            var occId = ReplState.DetId("taskocc", series, DateUtil.Iso(next));
            if (c.ExecuteScalar<long>("SELECT count(*) FROM tasks WHERE id=@occId", new { occId }, tx) > 0) return occId;
            var nid = InsertRaw(c, tx, "tasks", new()
            {
                ["title"] = t.Title, ["description"] = t.Description, ["priority_id"] = t.PriorityId, ["created_date"] = DateUtil.Iso(DateUtil.Today),
                ["due_date"] = DateUtil.Iso(next), ["status_id"] = md.Of(Cat.TaskStatus).FirstOrDefault()?.Id, ["followup_date"] = fu,
                ["recurrence"] = t.Recurrence, ["notes"] = t.Notes, ["series_id"] = series
            }, occId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            c.Execute("INSERT INTO task_assignees(task_id,staff_id) SELECT @n, staff_id FROM task_assignees WHERE task_id=@t", new { n = nid, t = taskId }, tx);
            Audit(c, tx, "insert", "tasks", nid, info: $"Wiederkehrende Folgeaufgabe von {taskId}");
            return nid;
        });
    }

    public int ArchiveDoneTasks()
    {
        Need(Perm.TasksEdit);
        return Write((c, tx) =>
        {
            var ids = c.Query<long>("SELECT t.id FROM tasks t JOIN lookups l ON l.id=t.status_id WHERE (l.flags & 128)<>0 AND t.archived=0 AND t.deleted=0", transaction: tx).ToList();
            foreach (var id in ids) PatchRaw(c, tx, "tasks", id, new() { ["archived"] = 1L }, null);
            return ids.Count;
        });
    }

    // ================================================================ Auswertungen

    public QueryResult RunQuery(QueryDefinition q)
    {
        Need(Perm.Analysis);
        return Read(c =>
        {
            var md = _ctx.GetCachedMasterData(c, LoadMasterData);
            return new QueryEngine(md).Execute(c, q, _s!.Can(Perm.AnalysisIdentifying));
        });
    }

    /// <summary>Exporttabelle gemäß Exportmodus und Berechtigung; jeder Export wird protokolliert.</summary>
    public ExportTable PrepareExport(QueryDefinition q, ExportOptions o)
    {
        switch (o.Mode)
        {
            case "identifying": Need(Perm.ExportIdentifying); break;
            case "pseudonymized": Need(Perm.ExportPseudonymized, Perm.ExportIdentifying); break;
            case "aggregated": Need(Perm.ExportAggregated, Perm.ExportPseudonymized, Perm.ExportIdentifying); break;
            default: throw new NeosException("Unbekannter Exportmodus.", "validation");
        }
        var qq = q.Clone();
        if (o.Columns.Count > 0) qq.Columns = o.Columns;
        qq.MaxRows = int.MaxValue;
        var (res, md) = Read(c =>
        {
            var m = _ctx.GetCachedMasterData(c, LoadMasterData);
            return (new QueryEngine(m).Execute(c, qq, o.Mode == "identifying"), m);
        });
        var t = new ExportTable { Mode = o.Mode, Level = qq.Level, Title = "NEOS-Auswertung" };
        var keep = Enumerable.Range(0, res.Rows.Count).Where(i => o.OnlyKeys.Count == 0 || o.OnlyKeys.Contains(res.RowKeys[i])).ToList();

        if (o.Mode == "aggregated")
        {
            t.Columns = new() { new() { Key = "group", Label = "Bereich" }, new() { Key = "value", Label = "Ausprägung" }, new() { Key = "n", Label = "n", Type = "num" }, new() { Key = "pct", Label = "% (gültige)", Type = "num" } };
            var facts = res.Facts;
            void Add(string g, IEnumerable<FrequencyRow> rows) { foreach (var r in rows) t.Rows.Add(new() { g, r.Value, r.Count.ToString(), r.PercentValid?.ToString("0.0", CultureInfo.InvariantCulture) }); }
            t.Rows.Add(new() { "Kennzahlen", "Interventionen", res.Kpis.Interventions.ToString(), null });
            t.Rows.Add(new() { "Kennzahlen", "Patienten", res.Kpis.Patients.ToString(), null });
            t.Rows.Add(new() { "Kennzahlen", "Behandlungsfälle", res.Kpis.Cases.ToString(), null });
            t.Rows.Add(new() { "Kennzahlen", "Devices (verwendet, Stück)", res.Kpis.DevicesUsed.ToString(), null });
            t.Rows.Add(new() { "Alter", Stats.FormatDescriptive(res.Kpis.Age, " J."), res.Kpis.Age.N.ToString(), null });
            t.Rows.Add(new() { "Dauer", Stats.FormatDescriptive(res.Kpis.Duration, " min"), res.Kpis.Duration.N.ToString(), null });
            Add("Interventionsart", Stats.MultiFrequencies(facts.Select(f => f.Types)));
            Add("Geschlecht (Patienten)", Stats.Frequencies(facts.GroupBy(f => f.PatientId).Select(g => Stats.SexLabel(g.First().Sex))));
            Add("Dringlichkeit", Stats.Frequencies(facts.Select(f => f.Urgency)));
            Add("ITN", Stats.Frequencies(facts.Select(f => f.Itn is null ? null : f.Itn == 1 ? "ja" : "nein")));
            Add("Monat", Stats.Frequencies(facts.Select(f => f.Date[..7]), sortByCount: false));
            Add("Produktkategorie (Stück)", Stats.Frequencies(res.MaterialFacts.Where(m => m.Consumed == 1).SelectMany(m => Enumerable.Repeat(m.Category, m.Quantity))));
            Add("Produkt (Stück)", Stats.Frequencies(res.MaterialFacts.Where(m => m.Consumed == 1).SelectMany(m => Enumerable.Repeat(m.Product, m.Quantity))));
        }
        else
        {
            var defs = QueryCatalog.Columns(qq.Level, md);
            var colIdx = Enumerable.Range(0, res.Columns.Count).ToList();
            if (o.Mode == "pseudonymized")
            {
                colIdx = colIdx.Where(i => defs.FirstOrDefault(d => d.Key == res.Columns[i].Key)?.Identifying != true).ToList();
                var project = string.IsNullOrWhiteSpace(o.Project) ? "Standard" : o.Project.Trim();
                var patByIntervention = Read(c => c.Query<(long a, long? p)>("SELECT id, patient_id FROM appointments WHERE id IN (SELECT value FROM json_each(@ids))",
                    new { ids = System.Text.Json.JsonSerializer.Serialize(res.RowInterventionIds.Distinct()) }).ToDictionary(x => x.a, x => x.p));
                var pseud = Pseudonyms(project, patByIntervention.Values.Where(v => v.HasValue).Select(v => v!.Value).Distinct().ToList());
                t.Columns.Add(new ResultColumn { Key = "pseudonym", Label = "Pseudonym", Description = $"Projektbezogenes Pseudonym ({project}); Zuordnungstabelle getrennt gespeichert" });
                t.Columns.AddRange(colIdx.Select(i => res.Columns[i]));
                foreach (var i in keep)
                {
                    var pid = patByIntervention.TryGetValue(res.RowInterventionIds[i], out var p) ? p : null;
                    var row = new List<string?> { pid is { } x && pseud.TryGetValue(x, out var ps) ? ps : null };
                    row.AddRange(colIdx.Select(ci => res.Rows[i][ci]));
                    t.Rows.Add(row);
                }
            }
            else
            {
                t.Columns = res.Columns;
                t.Rows = keep.Select(i => res.Rows[i]).ToList();
            }
        }
        t.DocRows.Add(new[] { "Export", "Exportdatum", DateUtil.NowIso() });
        t.DocRows.Add(new[] { "Export", "Exportiert von", _s!.DisplayName + " (" + _s.Username + ")" });
        t.DocRows.Add(new[] { "Export", "Exportmodus", o.Mode switch { "identifying" => "personenbezogen (identifizierend)", "pseudonymized" => "pseudonymisiert (personenbezogene Daten i. S. d. DSGVO!)", _ => "ausschließlich aggregiert" } });
        t.DocRows.Add(new[] { "Export", "Auswertungsebene", Levels.All.First(x => x.key == qq.Level).label });
        t.DocRows.Add(new[] { "Export", "Anzahl Zeilen", t.Rows.Count.ToString() });
        t.DocRows.Add(new[] { "Filter", "Filterbeschreibung", res.Description });
        t.DocRows.Add(new[] { "Filter", "Abfragedefinition (JSON)", qq.ToJson() });
        foreach (var n in res.Notes) t.DocRows.Add(new[] { "Hinweis", "", n });
        var defsAll = QueryCatalog.Columns(qq.Level, md);
        foreach (var col in t.Columns)
            t.DocRows.Add(new[] { "Datenfeld", col.Label, col.Description ?? FieldMeaning(col.Key, defsAll.FirstOrDefault(d => d.Key == col.Key)) });
        t.DocRows.Add(new[] { "Statistik", "Fehlende Werte", "Leere Zellen = fehlender Wert; es erfolgt keine Ersetzung durch Null- oder Schätzwerte." });
        LogExport("Auswertung", $"{o.Mode}; Ebene {qq.Level}; {t.Rows.Count} Zeilen; Format {o.Format}; {res.Description}", o.Mode != "aggregated");
        return t;
    }

    private static string FieldMeaning(string key, ColumnDef? d) => key switch
    {
        "age" => "Alter in vollendeten Jahren zum Interventionsdatum (bei nur bekanntem Geburtsjahr: Jahresdifferenz)",
        "main_operator" => "Mitarbeiter mit ausdrücklich erfasster Rolle „Hauptinterventionalist“",
        "duration" => "Tatsächliche Interventionsdauer in Minuten",
        "devices" => "Alle dokumentierten Materialpositionen (Anzahl × Produkt Größe)",
        "sex" => "m = männlich, w = weiblich, d = divers, u = unbekannt",
        _ => d?.Type switch { "date" => "Datum (JJJJ-MM-TT)", "num" => "Zahl", "bool" => "ja/nein", _ => "Text" }
    };

    /// <summary>Stabile projektbezogene Pseudonyme; Zuordnungstabelle in separater Datei (Data/Pseudonyme).</summary>
    private Dictionary<long, string> Pseudonyms(string project, List<long> patientIds)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_ctx.PseudonymDbPath)!);
        lock (_ctx)
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _ctx.PseudonymDbPath, Pooling = false }.ToString());
            c.Open();
            c.Execute("CREATE TABLE IF NOT EXISTS pseudonyms(project TEXT NOT NULL, patient_id INTEGER NOT NULL, pseudonym TEXT NOT NULL UNIQUE, created_at TEXT, created_by TEXT, PRIMARY KEY(project, patient_id))");
            using var tx = c.BeginTransaction();
            var map = c.Query<(long p, string s)>("SELECT patient_id, pseudonym FROM pseudonyms WHERE project=@project", new { project }, tx).ToDictionary(x => x.p, x => x.s);
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            foreach (var pid in patientIds.Where(p => !map.ContainsKey(p)))
            {
                string ps;
                do { ps = "P-" + new string(RandomNumberGenerator.GetBytes(8).Select(b => alphabet[b % alphabet.Length]).ToArray()); }
                while (c.ExecuteScalar<long>("SELECT count(*) FROM pseudonyms WHERE pseudonym=@ps", new { ps }, tx) > 0);
                c.Execute("INSERT INTO pseudonyms VALUES(@project,@pid,@ps,@at,@by)", new { project, pid, ps, at = DateUtil.NowIso(), by = User }, tx);
                map[pid] = ps;
            }
            tx.Commit();
            return map;
        }
    }

    public void LogExport(string what, string info, bool personal)
    {
        Need(Perm.View, Perm.Analysis);
        Write((c, tx) => Audit(c, tx, personal ? "export_personal" : "export", what, null, info: info));
    }

    public List<SavedQuery> GetSavedQueries()
    {
        Need(Perm.Analysis);
        return Read(c => c.Query<SavedQuery>("SELECT * FROM saved_queries WHERE owner=@u OR shared=1 ORDER BY name", new { u = User }).ToList());
    }

    public long SaveQuery(SavedQuery q)
    {
        Need(Perm.Analysis);
        QueryDefinition.FromJson(q.Definition); // Validierung
        if (q.Id == 0) return Insert("saved_queries", new() { ["name"] = q.Name, ["description"] = q.Description, ["shared"] = q.Shared, ["definition"] = q.Definition });
        Patch("saved_queries", q.Id, new() { ["name"] = q.Name, ["description"] = q.Description, ["shared"] = q.Shared, ["definition"] = q.Definition }, null);
        return q.Id;
    }

    public List<ReportDef> GetReports()
    {
        Need(Perm.Analysis);
        return Read(c => c.Query<ReportDef>("SELECT * FROM reports WHERE owner=@u OR shared=1 ORDER BY name", new { u = User }).ToList());
    }

    public long SaveReport(ReportDef r)
    {
        Need(Perm.Analysis);
        if (r.Id == 0) return Insert("reports", new() { ["name"] = r.Name, ["query_id"] = r.QueryId, ["config"] = r.Config, ["shared"] = r.Shared });
        Patch("reports", r.Id, new() { ["name"] = r.Name, ["query_id"] = r.QueryId, ["config"] = r.Config, ["shared"] = r.Shared }, null);
        return r.Id;
    }

    // ================================================================ Administration

    public List<UserAccount> GetUsers()
    {
        Need(Perm.Admin);
        return Read(c => c.Query<UserAccount>("SELECT id, username, display_name, position, staff_id, role, permissions, windows_login, active, must_change_password, last_login, version FROM users ORDER BY username").ToList());
    }

    public long CreateUser(UserAccount u, string password)
    {
        Need(Perm.Admin);
        if (string.IsNullOrWhiteSpace(u.Username)) throw new NeosException("Benutzername erforderlich.", "validation");
        ValidatePassword(password);
        if (!Perm.Roles.ContainsKey(u.Role)) throw new NeosException("Unbekannte Rolle.", "validation");
        var (h, s, it) = PasswordHasher.Hash(password);
        return Write((c, tx) =>
        {
            var id = InsertRaw(c, tx, "users", new()
            {
                ["username"] = u.Username.Trim(), ["display_name"] = Text.Clean(u.DisplayName) ?? u.Username.Trim(), ["position"] = Text.Clean(u.Position),
                ["staff_id"] = u.StaffId, ["role"] = u.Role, ["permissions"] = Text.Clean(u.Permissions), ["windows_login"] = u.WindowsLogin ? 1L : 0L,
                ["active"] = 1L, ["must_change_password"] = 1L, ["password_hash"] = h, ["password_salt"] = s, ["password_iter"] = (long)it
            });
            Audit(c, tx, "insert", "users", id, info: u.Username + " / " + u.Role);
            return id;
        });
    }

    public void SetUserPassword(long userId, string newPassword)
    {
        Need(Perm.Admin);
        ValidatePassword(newPassword);
        var (h, s, it) = PasswordHasher.Hash(newPassword);
        Write((c, tx) =>
        {
            c.Execute("UPDATE users SET password_hash=@h, password_salt=@s, password_iter=@it, must_change_password=1, version=version+1 WHERE id=@id", new { h, s, it, id = userId }, tx);
            Audit(c, tx, "password_reset", "users", userId);
        });
    }

    public List<AuditEntry> GetAudit(AuditFilter f)
    {
        Need(Perm.AuditView);
        return Read(c => c.Query<AuditEntry>(@"SELECT id, ts, user_name, action, entity, entity_id, field, old_value, new_value, info FROM audit_log
            WHERE (@from IS NULL OR ts >= @from) AND (@to IS NULL OR ts <= @to || ' 23:59:59') AND (@user IS NULL OR user_name=@user)
              AND (@entity IS NULL OR entity=@entity) AND (@action IS NULL OR action=@action)
              AND (@text IS NULL OR neos_contains(COALESCE(field,'') || ' ' || COALESCE(old_value,'') || ' ' || COALESCE(new_value,'') || ' ' || COALESCE(info,''), @text)=1)
            ORDER BY ts DESC, id DESC LIMIT @max",
            new { from = Text.Clean(f.From), to = Text.Clean(f.To), user = Text.Clean(f.User), entity = Text.Clean(f.Entity), action = Text.Clean(f.Action), text = Text.Clean(f.Text), max = Math.Clamp(f.Max, 1, 100000) }).ToList());
    }

    /// <summary>Prüft die Hash-Kette des Änderungsprotokolls auf nachträgliche Manipulation.</summary>
    public string VerifyAuditChain()
    {
        Need(Perm.AuditView);
        return Read(c =>
        {
            // Hash-Kette je Client (Knoten): jeder Client verkettet seine eigenen Einträge; replizierte Einträge werden unverändert übernommen
            var prevBy = new Dictionary<long, string>(); long n = 0;
            foreach (var r in c.Query("SELECT * FROM audit_log ORDER BY node, id", buffered: false))
            {
                var d = (IDictionary<string, object?>)r;
                string? S(string k) => d[k] is null ? null : Convert.ToString(d[k], CultureInfo.InvariantCulture);
                var node = Convert.ToInt64(d["node"] ?? 0L);
                var prev = prevBy.TryGetValue(node, out var pv) ? pv : "";
                if (node == 0 && prev == "" && (S("prev_hash") ?? "") != "") prev = S("prev_hash")!; // Bestandsdaten vor Migration
                if ((S("prev_hash") ?? "") != prev) return $"FEHLER: Kettenbruch bei Eintrag {d["id"]} (Client {node}) – Protokoll wurde manipuliert oder Einträge entfernt.";
                var h = Text.Sha256Hex(string.Join("\u001f", prev, S("ts"), S("user_name"), S("action"), S("entity"), d["entity_id"] is null ? null : Convert.ToInt64(d["entity_id"]), S("field"), S("old_value"), S("new_value"), S("info")));
                if (h != S("hash")) return $"FEHLER: Prüfsumme von Eintrag {d["id"]} (Client {node}) stimmt nicht – Inhalt wurde verändert.";
                prevBy[node] = h; n++;
            }
            return $"OK – {n} Einträge von {prevBy.Count} Client(s), Hash-Ketten vollständig und unverändert.";
        });
    }

    // ================================================================ Datensicherung

    public BackupInfo CreateBackup(string? label)
    {
        if (label is not "auto") Need(Perm.Backup, Perm.Admin);
        return BackupInternal(label);
    }

    internal BackupInfo BackupInternal(string? label)
    {
        var dir = BackupDirectory();
        Directory.CreateDirectory(dir);
        var safe = new string((label ?? "manuell").Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-').ToArray());
        var file = Path.Combine(dir, $"neos_{DateTime.Now:yyyyMMdd_HHmmss}_{safe}.db");
        var info = new BackupInfo { File = file, Ts = DateUtil.NowIso() };
        try
        {
            _ctx.Gate.EnterReadLock();
            try { _ctx.Db.BackupTo(file); } finally { _ctx.Gate.ExitReadLock(); }
            var check = Db.VerifyFile(file);
            info.Ok = check.StartsWith("ok", StringComparison.OrdinalIgnoreCase);
            info.Message = check;
            info.SizeBytes = new FileInfo(file).Length;
            // pseudonymisierungstabelle separat mitsichern
            if (File.Exists(_ctx.PseudonymDbPath))
            {
                using var src = new SqliteConnection($"Data Source={_ctx.PseudonymDbPath};Pooling=False");
                using var dst = new SqliteConnection($"Data Source={Path.ChangeExtension(file, ".pseudonyme.db")};Pooling=False");
                src.Open(); dst.Open(); src.BackupDatabase(dst);
            }
        }
        catch (Exception ex) { info.Ok = false; info.Message = ex.Message; }
        Write((c, tx) =>
        {
            c.Execute("INSERT INTO backup_log(ts,file,ok,message,user_name) VALUES(@Ts,@File,@Ok,@Message,@u)", new { info.Ts, info.File, Ok = info.Ok ? 1 : 0, info.Message, u = User }, tx);
            Audit(c, tx, "backup", "backup", null, info: $"{Path.GetFileName(file)}: {(info.Ok ? "erfolgreich" : "FEHLGESCHLAGEN")} {info.Message}");
        });
        if (info.Ok) PruneBackups(dir);
        return info;
    }

    private string BackupDirectory()
    {
        var s = Read(c => c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key='backup_dir'"));
        return string.IsNullOrWhiteSpace(s) ? _ctx.BackupDir : Path.IsPathRooted(s) ? s : Path.Combine(_ctx.DataDir, s);
    }

    private void PruneBackups(string dir)
    {
        var keep = int.TryParse(Read(c => c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key='backup_keep'")), out var k) ? k : 30;
        if (keep < 3) keep = 3;
        foreach (var f in Directory.GetFiles(dir, "neos_*_auto.db").OrderByDescending(f => f).Skip(keep))
        {
            try { File.Delete(f); var ps = Path.ChangeExtension(f, ".pseudonyme.db"); if (File.Exists(ps)) File.Delete(ps); } catch { /* nächste Bereinigung */ }
        }
    }

    public List<BackupInfo> ListBackups()
    {
        Need(Perm.Backup, Perm.Admin);
        var dir = BackupDirectory();
        var log = Read(c => c.Query<(string file, string ts, long ok, string? msg)>("SELECT file, ts, ok, message FROM backup_log ORDER BY id DESC LIMIT 1000").ToList());
        if (!Directory.Exists(dir)) return new();
        return Directory.GetFiles(dir, "neos_*.db").Where(f => !f.EndsWith(".pseudonyme.db")).OrderByDescending(f => f).Select(f =>
        {
            var l = log.FirstOrDefault(x => string.Equals(x.file, f, StringComparison.OrdinalIgnoreCase));
            return new BackupInfo { File = f, Ts = l.ts ?? File.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm:ss"), SizeBytes = new FileInfo(f).Length, Ok = l.file == null || l.ok == 1, Message = l.msg };
        }).ToList();
    }

    public string VerifyBackup(string file)
    {
        Need(Perm.Backup, Perm.Admin);
        CheckBackupPath(file);
        return Db.VerifyFile(file);
    }

    private void CheckBackupPath(string file)
    {
        var full = Path.GetFullPath(file);
        if (!File.Exists(full)) throw new NeosException("Sicherungsdatei nicht gefunden.", "validation");
        if (!_s!.Can(Perm.Admin) && !full.StartsWith(Path.GetFullPath(BackupDirectory()), StringComparison.OrdinalIgnoreCase))
            throw new NeosException("Wiederherstellung nur aus dem Sicherungsverzeichnis zulässig.", "forbidden");
    }

    /// <summary>Wiederherstellung: Prüfung → Sicherheitskopie des aktuellen Stands → exklusiver Austausch → Migration.</summary>
    public void RestoreBackup(string file)
    {
        Need(Perm.Admin);
        CheckBackupPath(file);
        var check = Db.VerifyFile(file);
        if (!check.StartsWith("ok", StringComparison.OrdinalIgnoreCase)) throw new NeosException("Sicherung ist beschädigt: " + check, "validation");
        var safety = BackupInternal("vor_wiederherstellung");
        if (!safety.Ok) throw new NeosException("Sicherheitskopie des aktuellen Stands fehlgeschlagen – Wiederherstellung abgebrochen.", "validation");
        _ctx.Gate.EnterWriteLock();
        try
        {
            SqliteConnection.ClearAllPools();
            var tmp = _ctx.Db.Path + ".restore";
            File.Copy(file, tmp, true);
            foreach (var ext in new[] { "-wal", "-shm" }) if (File.Exists(_ctx.Db.Path + ext)) File.Delete(_ctx.Db.Path + ext);
            File.Move(tmp, _ctx.Db.Path, true);
            _ctx.Db.Migrate();
            // Peer-Betrieb: Der wiederhergestellte Stand erhält eine NEUE Knotenidentität, damit keine bereits an andere Clients
            // vergebenen Journalnummern erneut verwendet werden. Spätere Änderungen holt der Abgleich von den Peers zurück.
            using var c = _ctx.Db.Open();
            ReplSchema.Ensure(c);
            c.Execute("DELETE FROM meta WHERE key='repl_node'");
            c.Execute("DELETE FROM repl_pending");
            ReplState.Init(c);
        }
        finally { _ctx.Gate.ExitWriteLock(); }
        _ctx.InvalidateMasterData();
        Write((c, tx) => Audit(c, tx, "restore", "restore", null, info: $"Wiederhergestellt aus {Path.GetFileName(file)}; Sicherheitskopie {Path.GetFileName(safety.File)}"));
    }

    // ================================================================ Peer-Synchronisation: Konflikte

    public List<ReplConflict> GetSyncConflicts(bool includeResolved)
    {
        Need(Perm.View);
        return Read(c => c.Query<ReplConflict>("SELECT * FROM sync_conflicts" + (includeResolved ? "" : " WHERE resolved=0") + " ORDER BY resolved, ts DESC LIMIT 5000").ToList());
    }

    /// <summary>
    /// Konflikt nachvollziehbar auflösen: entweder den aktuell geltenden Wert bestätigen oder den aufbewahrten konkurrierenden Wert
    /// übernehmen. Beides ist eine normale, protokollierte und an alle Clients replizierte Änderung.
    /// </summary>
    public void ResolveSyncConflict(long conflictId, bool takeOther, string? note)
    {
        Need(Perm.Admin, Perm.MasterData);
        Write((c, tx) =>
        {
            var k = c.QueryFirstOrDefault<ReplConflict>("SELECT * FROM sync_conflicts WHERE id=@id", new { id = conflictId }, tx)
                ?? throw new NeosException("Konflikt nicht gefunden.", "validation");
            if (k.Resolved) throw new NeosException($"Der Konflikt wurde bereits von {k.ResolvedBy} am {k.ResolvedAt} aufgelöst.", "conflict");
            string resolution;
            if (takeOther)
            {
                if (k.Col == null) throw new NeosException("Für diesen Konflikttyp (Neuanlage/Löschung) ist keine automatische Übernahme möglich. Bitte den Datensatz manuell anpassen und den Konflikt anschließend bestätigen.", "validation");
                if (!ReplSchema.ReplicatedTables(c).Contains(k.Tbl)) throw new NeosException("Tabelle nicht synchronisiert.", "validation");
                var cols = ReplSchema.Columns(c, k.Tbl).Select(x => x.name).ToHashSet();
                if (!cols.Contains(k.Col)) throw new NeosException("Feld existiert nicht mehr.", "validation");
                var pk = ReplSchema.PkCols(c, k.Tbl);
                var (w, p) = ReplEngine.Where(pk, k.Pk);
                var cur = c.ExecuteScalar<string?>($"SELECT CAST(\"{k.Col}\" AS TEXT) FROM \"{k.Tbl}\" WHERE {w}", p, tx);
                p.Add("@v", k.OtherValue);
                var extra = cols.Contains("modified_at") ? ", modified_at=@at, modified_by=@by" : "";
                if (cols.Contains("version")) extra += ", version=version+1";
                p.Add("@at", DateUtil.NowIso()); p.Add("@by", User);
                if (c.Execute($"UPDATE \"{k.Tbl}\" SET \"{k.Col}\"=@v{extra} WHERE {w}", p, tx) == 0)
                    throw new NeosException("Der betroffene Datensatz existiert nicht mehr.", "validation");
                Audit(c, tx, "update", k.Tbl, long.TryParse(k.Pk, out var eid) ? eid : null, k.Col, cur, k.OtherValue, "Konfliktauflösung: konkurrierender Wert übernommen");
                resolution = "Konkurrierender Wert übernommen";
            }
            else resolution = "Geltender Wert bestätigt";
            if (!string.IsNullOrWhiteSpace(note)) resolution += " – " + note.Trim();
            c.Execute("UPDATE sync_conflicts SET resolved=1, resolved_by=@u, resolved_at=@at, resolution=@r WHERE id=@id", new { u = User, at = DateUtil.NowIso(), r = resolution, id = conflictId }, tx);
            Audit(c, tx, "resolve", "sync_conflicts", conflictId, info: $"{k.Tbl} {k.Pk} {k.Col}: {resolution}");
        });
    }

    /// <summary>Änderungen der Peer-Konfiguration (Eintragen, Sperren, Entfernen, Beitritt) im Änderungsprotokoll festhalten.</summary>
    public void LogPeerChange(string action, string info)
    {
        Need(Perm.Admin);
        Write((c, tx) => Audit(c, tx, action, "peer", null, info: info));
    }

    public string RunIntegrityCheck()
    {
        Need(Perm.Admin, Perm.Backup);
        return Read(c =>
        {
            var ic = c.ExecuteScalar<string>("PRAGMA integrity_check");
            var fk = c.Query("PRAGMA foreign_key_check").Count();
            return $"Integrität: {ic}; Fremdschlüsselverletzungen: {fk}";
        });
    }
}

public sealed partial class NeosService
{
    /// <summary>Sicherung vor einer Schemamigration (ohne Protokolltabelle, da Schema ggf. älter).</summary>
    internal void BackupInternalBeforeMigration(string label)
    {
        var dir = Path.Combine(_ctx.DataDir, "Backups");
        Directory.CreateDirectory(dir);
        _ctx.Db.BackupTo(Path.Combine(dir, $"neos_{DateTime.Now:yyyyMMdd_HHmmss}_{label}.db"));
    }
}
