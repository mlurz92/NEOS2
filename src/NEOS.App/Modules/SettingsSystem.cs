using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Dapper;
using NEOS.App.Shell;
using NEOS.App.UI;
using NEOS.Core.Data;
using NEOS.Core.Models;
using NEOS.Core.Net;
using NEOS.Core.Services;
using NEOS.Core.Sync;
using NEOS.Core.Util;

namespace NEOS.App.Modules;

public sealed partial class SettingsModule
{
    static string Mono => "Consolas, Cascadia Mono, monospace";

    static Control KeyValue(params (string k, string? v)[] rows)
    {
        var g = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("230,*"), RowSpacing = 6 };
        int i = 0;
        foreach (var (k, v) in rows)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var a = new TextBlock { Text = k, Foreground = Look.MutedBrush, FontSize = 12.5, FontWeight = FontWeight.SemiBold };
            var b = new SelectableTextBlock { Text = v ?? "–", FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            Avalonia.Controls.Grid.SetRow(a, i); Avalonia.Controls.Grid.SetRow(b, i); Avalonia.Controls.Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
            i++;
        }
        return new Border { Padding = new Thickness(14), Child = g };
    }

    static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            else Toasts.Show(path, "info");
        }
        catch (Exception ex) { Toasts.Show("Ordner kann nicht geöffnet werden: " + ex.Message, "error"); }
    }

    // ================================================================ 10 Datenbank und Peer-Synchronisation

    Control BuildPeer()
    {
        var ctx = AppState.LocalContext;
        if (ctx == null) return Info("Keine lokale Datenbank geöffnet.", true);
        var cfg = AppConfig.Current;
        string? net;
        List<PeerInfo> peers;
        using (var c = ctx.Db.Open()) { net = PeerNode.NetworkId(c); peers = PeerNode.Peers(c); }
        var node = AppState.Peer;
        string fp;
        try { fp = node?.Fingerprint ?? Certificates.Fingerprint(PeerNode.LoadOrCreateCert(ctx.DataDir, cfg.EffectivePeerName)); } catch (Exception ex) { fp = "nicht verfügbar: " + ex.Message; }
        var st = node?.Status();

        // ---------- Dieses Gerät
        var (pcName, fqdn, ipList) = PeerNode.LocalIdentity();
        var device = KeyValue(
            ("Bezeichnung dieses Clients", cfg.EffectivePeerName),
            ("PC-Name", pcName),
            ("Vollqualifizierter Name", fqdn),
            ("IPv4-Adresse(n)", ipList),
            ("Port für eingehende Verbindungen", cfg.PeerPort.ToString()),
            ("Geräte-Fingerabdruck (SHA-256)", Certificates.Pretty(fp)),
            ("Client-ID (Knotennummer)", ReplState.Node.ToString(CultureInfo.InvariantCulture)),
            ("NEOS-Netzkennung", net ?? "– (noch kein Peer-Netz eingerichtet: Einzelplatzbetrieb)"),
            ("Lokale Datenbank", Path.Combine(AppConfig.DataDirectory, "neos.db")),
            ("Status", MainWindow.PeerStatusText()));
        var devBtns = Look.H(8,
            Look.Btn("Fingerabdruck kopieren", Icons.ContentCopy, "secondary", async () =>
            {
                var top = TopLevel.GetTopLevel(this);
                if (top?.Clipboard != null) { await top.Clipboard.SetTextAsync($"Bezeichnung: {cfg.EffectivePeerName}\nPC-Name: {pcName}\nPort: {cfg.PeerPort}\nFingerabdruck: {Certificates.Pretty(fp)}"); Toasts.Show("Bezeichnung, PC-Name, Port und Fingerabdruck kopiert.", "ok"); }
            }),
            Look.Btn("Gerätename/Port ändern …", Icons.Pencil, "secondary", async () => { await DeviceDialog(); }));

        var content = new List<Control>
        {
            Info("Dezentraler Peer-Betrieb ohne zentralen Server: Jeder Client hält die vollständige Datenbank lokal und gleicht sich bei geöffneter Anwendung direkt (TLS 1.2/1.3, gegenseitige Geräteauthentifizierung) " +
                 "mit allen eingetragenen Clients ab. Jeder Client muss in JEDEM anderen Client eingetragen und freigegeben sein. Nach dem Schließen von NEOS findet keine Kommunikation statt. " +
                 "Netzwerk- und Firewall-Freigaben (eingehender TCP-Port) sind mit der Klinik-IT abzustimmen."),
            Group("Dieses Gerät", Icons.Monitor, Look.V(0, device, new Border { Padding = new Thickness(14, 0, 14, 14), Child = devBtns })),
        };

        if (net == null)
        {
            var found = Look.Btn("Neues NEOS-Netz gründen (dieser Datenbestand wird Ausgangsstand)", Icons.LanConnect, "primary", async () =>
            {
                if (!Admin) { Toasts.Show("Nur Administratoren.", "warn"); return; }
                if (!await Dialogs.Confirm("NEOS-Netz gründen", "Der aktuelle lokale Datenbestand dieses Clients wird zum gemeinsamen Ausgangsstand des neuen NEOS-Netzes. Weitere Clients treten anschließend durch Übernahme einer vollständigen Kopie bei.\n\nFortfahren?", "Netz gründen")) return;
                string id;
                using (var c = ctx.Db.Open()) id = PeerNode.CreateNetwork(c);
                await Ui.Save(() => Svc.LogPeerChange("peer_network", $"NEOS-Netz {id} gegründet auf {cfg.EffectivePeerName}"));
                AppState.StartPeer(AppConfig.Current);
                Toasts.Show("NEOS-Netz gegründet. Tragen Sie nun die weiteren Clients ein.", "ok");
                OpenSection("peer");
            });
            var join = Look.Btn("Einem bestehenden NEOS-Netz beitreten …", Icons.AccountPlus, "secondary", async () => await JoinDialog());
            found.IsEnabled = join.IsEnabled = Admin;
            content.Add(Group("Peer-Netz einrichten", Icons.LanConnect, new Border
            {
                Padding = new Thickness(14),
                Child = Look.V(10,
                    new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Text = "Erster Client: „Neues NEOS-Netz gründen“. Jeder weitere Client: zuerst auf einem bereits teilnehmenden Client mit Bezeichnung, Adresse, Port und Fingerabdruck dieses Geräts eintragen lassen, dann hier „beitreten“. Beim Beitritt wird eine vollständige, geprüfte Kopie übernommen; der bisherige lokale Bestand dieses Clients wird gesichert und ersetzt." },
                    Look.H(10, found, join)),
            }));
            return Scroll(content.ToArray());
        }

        // ---------- Eingetragene Clients
        PeerInfo Pi(object r) => (PeerInfo)r;
        var g = Grid("set.peers", 300);
        g.ShrinkToFit = true; g.ShrinkLimit = 0.85;
        g.RowKey = r => Pi(r).Id;
        string Reach(PeerInfo p) => p.LastError != null ? "Fehler" : p.LastOk == null ? "noch nie" : (DateTime.TryParse(p.LastOk, out var t) && DateTime.Now - t < TimeSpan.FromSeconds(60) ? "erreichbar" : "zuletzt " + Labels.Ts(p.LastOk, false));
        var local = st?.LocalSeq ?? 0;
        g.Columns.Add(new SheetColumn { Key = "enabled", Header = "Freigegeben", Width = 98, Kind = CellKind.Bool, Editable = _ => Admin, Get = r => Pi(r).Enabled ? "ja" : "nein", Set = (r, v) => SetPeerEnabled(Pi(r), v == "ja") });
        g.Columns.Add(new SheetColumn { Key = "name", Header = "Client", Width = 140, Bold = true, Editable = _ => Admin, Get = r => Pi(r).Name, Set = (r, v) => UpdatePeer(Pi(r), "name", v) });
        g.Columns.Add(new SheetColumn { Key = "host", Header = "PC-Name / Adresse", Width = 160, Editable = _ => Admin, Get = r => Pi(r).Host, Set = (r, v) => UpdatePeer(Pi(r), "host", v) });
        g.Columns.Add(new SheetColumn { Key = "port", Header = "Port", Width = 60, Kind = CellKind.Number, Editable = _ => Admin, Get = r => Pi(r).Port.ToString(), Set = (r, v) => int.TryParse(v, out var pt) && pt is > 0 and < 65536 ? UpdatePeer(Pi(r), "port", pt) : Fail("Ungültiger Port.") });
        g.Columns.Add(new SheetColumn { Key = "fp", Header = "Fingerabdruck", Width = 120, Get = r => Pi(r).Fingerprint.Length >= 16 ? Certificates.Pretty(Pi(r).Fingerprint)[..23] + " …" : Pi(r).Fingerprint, Tooltip = r => Certificates.Pretty(Pi(r).Fingerprint) });
        g.Columns.Add(new SheetColumn
        {
            Key = "reach", Header = "Erreichbarkeit", Width = 124, Get = r => Reach(Pi(r)), Tooltip = r => Pi(r).LastError,
            Pill = r => Reach(Pi(r)) switch { "erreichbar" => ("#DDF3E2", "#1E6B30"), "Fehler" => ("#FDE2E2", "#B3261E"), _ => ("#EEF1F5", "#5B6B82") },
        });
        g.Columns.Add(new SheetColumn
        {
            Key = "ack", Header = "Bestätigter Stand", Width = 136,
            Get = r => local == 0 ? "–" : Pi(r).Acked >= local ? "vollständig" : $"{(local - Pi(r).Acked):N0} ausstehend",
            Tooltip = _ => "Eigene Änderungen, deren dauerhafte Übernahme dieser Client per ACK bestätigt hat",
        });
        g.Columns.Add(new SheetColumn { Key = "ver", Header = "Version", Width = 70, Get = r => Pi(r).PeerVersion });
        g.Columns.Add(new SheetColumn { Key = "recv", Header = "Empfangen", Width = 84, Align = TextAlignment.Right, Get = r => Pi(r).Received.ToString("N0") });
        g.Columns.Add(new SheetColumn { Key = "err", Header = "Letzte Meldung", Width = 260, Stretch = 1, Get = r => Pi(r).LastError ?? (Pi(r).LastOk != null ? "OK " + Labels.Ts(Pi(r).LastOk) : null) });
        g.Columns.Add(new SheetColumn { Key = "added", Header = "Eingetragen", Width = 150, Visible = false, Get = r => $"{Labels.Ts(Pi(r).AddedAt, false)} ({Pi(r).AddedBy})" });
        g.Columns.Add(new SheetColumn { Key = "more", Header = "", Width = 30, MinWidth = 30, Kind = CellKind.Action, ActionIcon = Icons.DotsHorizontal, Sortable = false, CanHide = false });
        g.LoadPrefs();
        g.RowMuted = r => !Pi(r).Enabled;
        g.SetRows(peers);
        foreach (var col in g.Columns.Where(c => c.Key == "more")) col.Click = (r, ctl) => _ = PeerActions(Pi(r));
        g.RowOpen = r => _ = PeerActions(Pi(r));
        var add = Look.Btn("Client eintragen", Icons.AccountPlus, "header", async () => await AddPeerDialog());
        add.IsVisible = Admin;
        var bulk = Look.Btn("Mehrere PCs eintragen", Icons.LanConnect, "header", async () => await BulkPeerDialog(peers));
        bulk.IsVisible = Admin;
        var syncNow = Look.Btn("Jetzt abgleichen", Icons.Refresh, "header", async () =>
        {
            if (AppState.Peer == null) { Toasts.Show("Peer-Synchronisation ist in dieser Instanz deaktiviert oder nicht gestartet.", "warn"); return; }
            Toasts.Show("Abgleich läuft …", "info", 1500);
            var res = await AppState.Peer.SyncAll(true);
            await Dialogs.Message("Abgleich", res.Length == 0 ? "Keine Clients eingetragen." : res, Icons.Refresh);
            OpenSection("peer");
        });
        var testAll = Look.Btn("Alle prüfen", Icons.CheckAll, "header", async () =>
        {
            if (AppState.Peer == null) { Toasts.Show("Peer-Synchronisation nicht gestartet.", "warn"); return; }
            Toasts.Show($"{peers.Count} Client(s) werden parallel geprüft …", "info", 2000);
            var node = AppState.Peer;
            var res = await Task.WhenAll(peers.Select(async p => $"{p.Name} ({p.Host}:{p.Port}): {(p.Enabled ? await node.Test(p) : "gesperrt – keine Prüfung")}"));
            await Dialogs.Message("Prüfung der eingetragenen Clients", string.Join("\n\n", res), Icons.CheckAll);
        });
        content.Add(Group($"Eingetragene Clients ({peers.Count(p => p.Enabled)} freigegeben)", Icons.LanConnect, g, Look.H(8, testAll, syncNow, bulk, add)));

        // ---------- Status
        if (st != null)
            content.Add(Group("Synchronisationsstatus", Icons.CalendarSync, KeyValue(
                ("Port", st.Listening ? $"{st.Port} – empfangsbereit" : "NICHT empfangsbereit: " + st.ListenError),
                ("Startabgleich", AppState.StartSyncDone ? (AppState.StartSyncResult ?? "abgeschlossen").Replace("\n", " · ") : "läuft …"),
                ("Letzter Abgleich", st.LastSync != null ? Labels.Ts(st.LastSync) : "–"),
                ("Erreichbare Clients", $"{st.Reachable} von {st.Peers.Count(p => p.Enabled)}"),
                ("Eigene Änderungen gesamt", st.LocalSeq.ToString("N0")),
                ("Nur lokal gespeichert (noch von keinem Client bestätigt)", st.UnconfirmedAnywhere.ToString("N0") + (st.UnconfirmedAnywhere > 0 ? " – bis zur Replikation existieren diese Änderungen nur auf diesem Datenträger (Datensicherung!)" : "")),
                ("Noch nicht auf allen Clients bestätigt", st.UnconfirmedAll.ToString("N0")),
                ("Zurückgestellte Einträge (Bezug fehlt noch)", st.Pending.ToString("N0")),
                ("Ungelöste Konflikte", st.OpenConflicts.ToString("N0")),
                ("Journaleinträge", st.LogEntries.ToString("N0")),
                ("Hinweis", "Vollständige Konvergenz erst nach Abgleich aller gültigen Änderungen. Bei geschlossenen/offline Clients ist kein global neuester Stand garantiert."))));
        else
            content.Add(Info(cfg.PeerEnabled ? "Peer-Knoten nicht gestartet." : "Peer-Synchronisation ist in dieser Instanz deaktiviert (Gerät und Peer-Netz).", true));
        return Scroll(content.ToArray());
    }

    static async Task<bool> SetPeerEnabled(PeerInfo p, bool enabled)
    {
        if (!Admin) return false;
        if (!enabled && !await Dialogs.Confirm("Client sperren", $"Client „{p.Name}“ sperren? Er kann danach weder Daten an diesen Client senden noch von ihm empfangen. Die Sperrung muss auf ALLEN Clients erfolgen; die Behandlung seiner lokalen Datenkopie ist mit der Klinik-IT abzustimmen.", "Sperren", true)) return false;
        using (var c = AppState.LocalContext!.Db.Open())
            c.Execute("UPDATE repl_peers SET enabled=@e, disabled_at=CASE WHEN @e=1 THEN NULL ELSE datetime('now','localtime') END WHERE id=@id", new { e = enabled ? 1 : 0, id = p.Id });
        await Ui.Save(() => Svc.LogPeerChange(enabled ? "peer_enable" : "peer_disable", $"Client {p.Name} ({p.Host}:{p.Port}, {Certificates.Pretty(p.Fingerprint)}) {(enabled ? "freigegeben" : "gesperrt")}"));
        p.Enabled = enabled;
        return true;
    }

    static async Task<bool> UpdatePeer(PeerInfo p, string field, object value)
    {
        if (!Admin) return false;
        if (value is string s && s.Trim().Length == 0) return await Fail("Wert erforderlich.");
        var col = field switch { "name" => "name", "host" => "host", "port" => "port", _ => throw new ArgumentException(field) };
        if (field == "host") { try { value = PeerNode.NormalizeHost((string)value); } catch (ArgumentException ex) { return await Fail(ex.Message); } }
        if (field == "port") { try { PeerNode.ValidatePort(Convert.ToInt32(value)); } catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidCastException or OverflowException) { return await Fail(ex.Message); } }
        using (var c = AppState.LocalContext!.Db.Open())
            c.Execute($"UPDATE repl_peers SET {col}=@v, last_error=NULL WHERE id=@id", new { v = value is string t ? t.Trim() : value, id = p.Id });
        await Ui.Save(() => Svc.LogPeerChange("peer_update", $"Client {p.Name}: {field} → {value}"));
        if (field == "name") p.Name = ((string)value).Trim(); else if (field == "host") p.Host = ((string)value).Trim(); else p.Port = (int)value;
        return true;
    }

    async Task PeerActions(PeerInfo p)
    {
        var r = await Dialogs.Show($"Client „{p.Name}“", KeyValue(
                ("Adresse", $"{p.Host}:{p.Port}"), ("Fingerabdruck", Certificates.Pretty(p.Fingerprint)), ("Client-ID", p.Node?.ToString() ?? "–"),
                ("Freigegeben", p.Enabled ? "ja" : $"nein (gesperrt {Labels.Ts(p.DisabledAt, false)})"), ("Letzter Kontakt", p.LastOk != null ? Labels.Ts(p.LastOk) : "–"), ("Letzte Meldung", p.LastError ?? "–"),
                ("Eingetragen", $"{Labels.Ts(p.AddedAt, false)} von {p.AddedBy}")),
            new[] { ("cancel", "Schließen", "secondary"), ("remove", "Entfernen …", "secondary"), ("test", "Prüfen", "primary") }, 620, Icons.LanConnect);
        if (r == "test")
        {
            if (AppState.Peer == null) { Toasts.Show("Peer-Synchronisation nicht gestartet.", "warn"); return; }
            await Dialogs.Message("Prüfung " + p.Name, await AppState.Peer.Test(p), Icons.CheckAll);
        }
        else if (r == "remove" && Admin)
        {
            if (!await Dialogs.Confirm("Client entfernen", $"Client „{p.Name}“ aus der Liste entfernen? Er kann danach nicht mehr mit diesem Client synchronisieren. Bereits übernommene Daten bleiben erhalten. Entfernen Sie den Client auf allen anderen Clients ebenfalls.", "Entfernen", true)) return;
            using (var c = AppState.LocalContext!.Db.Open()) c.Execute("DELETE FROM repl_peers WHERE id=@id", new { id = p.Id });
            await Ui.Save(() => Svc.LogPeerChange("peer_remove", $"Client {p.Name} ({p.Host}:{p.Port}, {Certificates.Pretty(p.Fingerprint)}) entfernt"));
            OpenSection("peer");
        }
    }

    async Task AddPeerDialog()
    {
        var name = new TextBox { Watermark = "Bezeichnung, z. B. Angio-Arbeitsplatz 2 (leer = PC-Name)" };
        var host = new TextBox { Watermark = "PC-Name, z. B. NR-ARZT-01 (oder IP-Adresse)" };
        var port = new TextBox { Text = AppConfig.Current.PeerPort.ToString() };
        var fp = new TextBox { Watermark = "SHA-256-Fingerabdruck (64 Hex-Zeichen, Anzeige am anderen Client)", TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily(Mono) };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Look.MutedBrush };
        var probe = Look.Btn("PC-Name prüfen und Fingerabdruck abrufen", Icons.Magnify, "secondary", async () =>
        {
            if (!int.TryParse(port.Text, out var p)) { Toasts.Show("Ungültiger Port.", "warn"); return; }
            string h;
            try { h = PeerNode.NormalizeHost(host.Text); host.Text = h; } catch (ArgumentException ex) { result.Text = ex.Message; return; }
            result.Text = $"Löse „{h}“ auf …";
            try
            {
                var ips = await PeerNode.Resolve(h);
                result.Text = $"{h} → {string.Join(", ", ips.Select(a => a.ToString()))} · Verbindung auf Port {p} …";
                var got = await PeerNode.Probe(h, p);
                fp.Text = Certificates.Pretty(got);
                result.Text = $"✓ {h} → {string.Join(", ", ips.Select(a => a.ToString()))} · NEOS antwortet auf Port {p}. Fingerabdruck UNBEDINGT mit der Anzeige am Rechner {h} vergleichen!";
                if (string.IsNullOrWhiteSpace(name.Text)) name.Text = h;
            }
            catch (PeerAddressException ex) { result.Text = "✗ " + ex.Message; }
            catch (Exception ex) { result.Text = $"✗ {h} ist auflösbar, aber NEOS antwortet nicht auf Port {p} ({ex.Message}). NEOS dort geöffnet? Firewall-Freigabe für Port {p}?"; }
        });
        var r = await Dialogs.Show("Client eintragen", Look.V(10, Look.Labeled("PC-Name / Adresse", host), Look.Labeled("Port", port), probe, result, Look.Labeled("Geräte-Fingerabdruck", fp), Look.Labeled("Bezeichnung", name),
                Info("Der Fingerabdruck identifiziert das Gerät kryptografisch. Die Kenntnis von PC-Name oder Adresse allein genügt nicht. Tragen Sie DIESEN Client umgekehrt auch auf dem anderen Client ein (gegenseitige Registrierung).")),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Eintragen", "primary") }, 600, Icons.AccountPlus);
        if (r != "ok") return;
        if (!int.TryParse(port.Text, out var pp) || pp < 1 || pp > 65535) { Toasts.Show("Ungültiger Port.", "warn"); return; }
        var info = new PeerInfo { Name = (name.Text ?? "").Trim(), Host = (host.Text ?? "").Trim(), Port = pp, Fingerprint = fp.Text ?? "" };
        try
        {
            info.Host = PeerNode.NormalizeHost(info.Host);
            using (var c = AppState.LocalContext!.Db.Open()) PeerNode.AddPeer(c, info, AppState.Session.Username);
            await Ui.Save(() => Svc.LogPeerChange("peer_add", $"Client {info.Name} ({info.Host}:{info.Port}, {Certificates.Pretty(PeerNode.NormalizeFp(info.Fingerprint))}) eingetragen"));
            Toasts.Show("Client eingetragen. Abgleich startet, sobald der Client erreichbar und dieser Client dort ebenfalls eingetragen ist.", "ok");
            AppState.Peer?.Kick();
        }
        catch (ArgumentException ex) { Toasts.Show(ex.Message, "warn"); }
        OpenSection("peer");
    }

    /// <summary>
    /// Mehrere Rechner per PC-Name eintragen: Namen auflösen, NEOS-Erreichbarkeit prüfen und Fingerabdrücke abrufen (parallel).
    /// Eingetragen werden nur ausdrücklich bestätigte Rechner – die Fingerabdrücke sind mit der Anzeige am jeweiligen Rechner zu vergleichen.
    /// </summary>
    async Task BulkPeerDialog(List<PeerInfo> existing)
    {
        var list = new TextBox { AcceptsReturn = true, Height = 130, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily(Mono),
            Watermark = "Ein PC-Name je Zeile (oder durch Komma/Leerzeichen getrennt), z. B.\nNR-ARZT-01\nNR-ARZT-02\nNR-ANGIO-01" };
        var port = new TextBox { Text = AppConfig.Current.PeerPort.ToString(), Width = 90, HorizontalAlignment = HorizontalAlignment.Left };
        var rows = new StackPanel { Spacing = 6 };
        var found = new List<(CheckBox cb, string host, string fp)>();
        var check = Look.Btn("PC-Namen prüfen", Icons.Magnify, "primary", async () => { });
        check.Click += async (_, _) =>
        {
            if (!int.TryParse(port.Text, out var p) || p < 1 || p > 65535) { Toasts.Show("Ungültiger Port.", "warn"); return; }
            var names = (list.Text ?? "").Split(new[] { '\n', '\r', ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count == 0) { Toasts.Show("Bitte mindestens einen PC-Namen angeben.", "warn"); return; }
            rows.Children.Clear(); found.Clear();
            rows.Children.Add(new TextBlock { Text = $"{names.Count} Rechner werden geprüft …", Foreground = Look.MutedBrush });
            check.IsEnabled = false;
            var res = await Task.WhenAll(names.Select(async raw =>
            {
                string h;
                try { h = PeerNode.NormalizeHost(raw); } catch (ArgumentException ex) { return (raw, (string?)null, ex.Message, ""); }
                if (h.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return (h, null, "dieser Rechner selbst", "");
                if (existing.Any(e => e.Host.Equals(h, StringComparison.OrdinalIgnoreCase))) return (h, null, "bereits eingetragen", "");
                string ips = "";
                try
                {
                    ips = string.Join(", ", (await PeerNode.Resolve(h)).Select(a => a.ToString()));
                    var got = await PeerNode.Probe(h, p);
                    if (existing.Any(e => e.Fingerprint == got)) return (h, null, $"{ips} · Gerät bereits unter anderem Namen eingetragen", ips);
                    return (h, got, "", ips);
                }
                catch (PeerAddressException) { return (h, null, "PC-Name nicht auflösbar (DNS)", ips); }
                catch (Exception) { return (h, null, $"{ips} · NEOS antwortet nicht auf Port {p} (nicht geöffnet / Firewall)", ips); }
            }));
            check.IsEnabled = true;
            rows.Children.Clear();
            foreach (var (h, got, err, ips) in res)
            {
                if (got != null)
                {
                    var cb = new CheckBox { IsChecked = false, Content = Look.V(1,
                        new TextBlock { Text = $"{h}   ({ips})", FontWeight = FontWeight.SemiBold },
                        new SelectableTextBlock { Text = Certificates.Pretty(got), FontFamily = new FontFamily(Mono), FontSize = 11.5 }) };
                    found.Add((cb, h, got));
                    rows.Children.Add(cb);
                }
                else rows.Children.Add(new TextBlock { Text = $"✗ {h}: {err}", Foreground = Look.B("#B3261E"), TextWrapping = TextWrapping.Wrap });
            }
            if (found.Count > 0) rows.Children.Insert(0, Info("Bitte jeden Fingerabdruck mit der Anzeige am jeweiligen Rechner vergleichen (Einstellungen › Datenbank und Peer-Synchronisation › Dieses Gerät) und erst dann anhaken.", true));
        };
        var r = await Dialogs.Show("Mehrere PCs eintragen", Look.V(10,
                Info("Die Klinik-IT hat den Betrieb im Kliniknetz freigegeben. Rechner werden über ihren Windows-PC-Namen angesprochen; die Namensauflösung erfolgt über das Kliniknetz (DNS). Auf jedem Rechner muss NEOS geöffnet und der Port freigegeben sein."),
                Look.Labeled("PC-Namen", list), Look.H(10, Look.Labeled("Port", port), check),
                new ScrollViewer { MaxHeight = 300, Content = rows }),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Angehakte eintragen", "primary") }, 680, Icons.LanConnect);
        if (r != "ok") return;
        var sel = found.Where(f => f.cb.IsChecked == true).ToList();
        if (sel.Count == 0) { Toasts.Show("Kein Rechner angehakt – nichts eingetragen.", "info"); return; }
        int.TryParse(port.Text, out var pp);
        int ok = 0;
        foreach (var (_, h, got) in sel)
        {
            try
            {
                using (var c = AppState.LocalContext!.Db.Open()) PeerNode.AddPeer(c, new PeerInfo { Name = h, Host = h, Port = pp, Fingerprint = got }, AppState.Session.Username);
                await Ui.Save(() => Svc.LogPeerChange("peer_add", $"Client {h} ({h}:{pp}, {Certificates.Pretty(got)}) eingetragen (Sammeleintragung)"));
                ok++;
            }
            catch (ArgumentException ex) { Toasts.Show($"{h}: {ex.Message}", "warn"); }
        }
        Toasts.Show($"{ok} Rechner eingetragen. Diesen Rechner ({Environment.MachineName}) bitte auch dort eintragen.", "ok", 6000);
        AppState.Peer?.Kick();
        OpenSection("peer");
    }

    async Task JoinDialog()
    {
        var host = new TextBox { Watermark = "PC-Name eines teilnehmenden Clients, z. B. NR-ARZT-01 (oder IP-Adresse)" };
        var port = new TextBox { Text = "47120" };
        var fp = new TextBox { Watermark = "Fingerabdruck dieses Clients (Anzeige dort unter Einstellungen › Datenbank und Peer-Synchronisation)", TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily(Mono) };
        var name = new TextBox { Watermark = "Bezeichnung des Clients" };
        var probe = Look.Btn("Fingerabdruck abrufen (zum Vergleich)", Icons.Magnify, "secondary", async () =>
        {
            if (!int.TryParse(port.Text, out var p)) return;
            try { fp.Text = Certificates.Pretty(await PeerNode.Probe((host.Text ?? "").Trim(), p)); Toasts.Show("Abgerufen – bitte mit der Anzeige am anderen Client vergleichen!", "warn", 6000); }
            catch (Exception ex) { Toasts.Show("Nicht erreichbar: " + ex.Message, "error"); }
        });
        var r = await Dialogs.Show("Einem NEOS-Netz beitreten", Look.V(10,
                Info("Voraussetzung: Dieser Client ist auf dem gewählten Client bereits eingetragen und freigegeben. Der bisherige lokale Datenbestand dieses Clients wird gesichert (Ordner Backups) und durch eine vollständige, geprüfte Kopie des Netzes ersetzt. Danach wird NEOS neu geöffnet.", true),
                Look.Labeled("PC-Name / Adresse", host), Look.Labeled("Port", port), Look.Labeled("Fingerabdruck", fp), probe, Look.Labeled("Bezeichnung", name)),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Vollständige Kopie übernehmen", "primary") }, 620, Icons.AccountPlus);
        if (r != "ok") return;
        if (!int.TryParse(port.Text, out var pp)) { Toasts.Show("Ungültiger Port.", "warn"); return; }
        string h;
        try { h = PeerNode.NormalizeHost(host.Text); } catch (ArgumentException ex) { Toasts.Show(ex.Message, "warn"); return; }
        var f = PeerNode.NormalizeFp(fp.Text ?? "");
        if (f.Length != 64) { Toasts.Show("Der Fingerabdruck muss 64 Hexadezimalzeichen umfassen.", "warn"); return; }
        var ctx = AppState.LocalContext!;
        Toasts.Show("Vollständige Kopie wird übertragen …", "info", 3000);
        try
        {
            var tmpNode = AppState.Peer ?? new PeerNode(ctx, AppConfig.Current.PeerPort, AppConfig.Current.EffectivePeerName, _ => { });
            try { await tmpNode.FetchSnapshot(h, pp, f); }
            finally { if (tmpNode != AppState.Peer) tmpNode.Dispose(); }
            if (!string.IsNullOrWhiteSpace(name.Text))
                using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(ctx.DataDir, "beitritt.db")};Pooling=False"))
                { c.Open(); c.Execute("UPDATE repl_peers SET name=@n", new { n = name.Text.Trim() }); }
            await Dialogs.Message("Beitritt vorbereitet", "Die vollständige Kopie wurde übertragen und geprüft. NEOS öffnet den Datenbestand jetzt neu; anschließend bitte erneut anmelden (Benutzerkonten des Netzes). Tragen Sie danach die übrigen Clients des Netzes hier ein.", Icons.CheckCircle);
            await MainWindow.Instance!.Reopen();
        }
        catch (Exception ex) { await Dialogs.Message("Beitritt nicht möglich", ex.Message + "\n\nIst dieser Client auf dem anderen Client eingetragen und freigegeben? Ist NEOS dort geöffnet und der Port freigegeben?", Icons.AlertCircle); }
    }

    async Task DeviceDialog()
    {
        var cfg = AppConfig.Load();
        var name = new TextBox { Text = cfg.PeerName ?? "", Watermark = $"Standard: {Environment.MachineName}" };
        var port = new TextBox { Text = cfg.PeerPort.ToString() };
        var en = new CheckBox { Content = "Peer-Synchronisation in dieser Instanz zulassen", IsChecked = cfg.PeerEnabled };
        var r = await Dialogs.Show("Gerät", Look.V(10, Look.Labeled("Bezeichnung", name), Look.Labeled("Port", port), en,
            Info("Gerätespezifische Einstellung (NEOS.config.json, nicht synchronisiert). Eine Portänderung muss auf allen anderen Clients nachgetragen und von der Klinik-IT freigegeben werden.")),
            new[] { ("cancel", "Abbrechen", "secondary"), ("ok", "Speichern und neu öffnen", "primary") }, 520, Icons.Monitor);
        if (r != "ok") return;
        if (!int.TryParse(port.Text, out var pp) || pp < 1024 || pp > 65535) { Toasts.Show("Ungültiger Port (1024–65535).", "warn"); return; }
        cfg.PeerName = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim();
        cfg.PeerPort = pp; cfg.PeerEnabled = en.IsChecked == true;
        try { cfg.Save(); } catch (Exception ex) { Toasts.Show("NEOS.config.json nicht beschreibbar: " + ex.Message, "error"); return; }
        await MainWindow.Instance!.Reopen();
    }

    // ================================================================ 11 Datensicherung und Wiederherstellung

    Control BuildBackup()
    {
        var can = AppState.Can(Perm.Backup) || Admin;
        BackupInfo B(object r) => (BackupInfo)r;
        var g = Grid("set.backups", 340);
        g.RowKey = r => B(r).File;
        g.Columns.Add(new SheetColumn { Key = "ts", Header = "Zeitpunkt", Width = 150, Bold = true, Get = r => Labels.Ts(B(r).Ts), SortKey = r => B(r).Ts });
        g.Columns.Add(new SheetColumn { Key = "file", Header = "Datei", Width = 320, Stretch = 1, Get = r => Path.GetFileName(B(r).File), Tooltip = r => B(r).File });
        g.Columns.Add(new SheetColumn { Key = "size", Header = "Größe", Width = 90, Align = TextAlignment.Right, Get = r => $"{B(r).SizeBytes / 1024d / 1024d:N1} MB" });
        g.Columns.Add(new SheetColumn { Key = "ok", Header = "Prüfung", Width = 100, Get = r => B(r).Ok ? "in Ordnung" : "FEHLER", Pill = r => B(r).Ok ? ("#DDF3E2", "#1E6B30") : ("#FDE2E2", "#B3261E"), Tooltip = r => B(r).Message });
        g.Columns.Add(new SheetColumn { Key = "more", Header = "", Width = 30, MinWidth = 30, Kind = CellKind.Action, ActionIcon = Icons.DotsHorizontal, Sortable = false });
        g.LoadPrefs();
        async Task Load() { var l = await Ui.Load(() => Svc.ListBackups()); if (l != null) g.SetRows(l); }
        async Task Act(BackupInfo b)
        {
            var r = await Dialogs.Show("Sicherung " + Path.GetFileName(b.File), KeyValue(("Datei", b.File), ("Zeitpunkt", Labels.Ts(b.Ts)), ("Prüfung", b.Message)),
                new[] { ("cancel", "Schließen", "secondary"), ("verify", "Prüfen", "secondary"), ("restore", "Wiederherstellen …", "primary") }, 640, Icons.BackupRestore);
            if (r == "verify") { var (ok, res) = await Ui.Save(() => Svc.VerifyBackup(b.File)); if (ok) await Dialogs.Message("Prüfergebnis", res ?? ""); }
            if (r == "restore")
            {
                if (!Admin) { Toasts.Show("Wiederherstellung nur durch Administratoren.", "warn"); return; }
                if (!await Dialogs.Confirm("Wiederherstellen", $"Datenbestand aus „{Path.GetFileName(b.File)}“ wiederherstellen?\n\n• Der aktuelle Stand wird vorher gesichert.\n• Im Peer-Betrieb erhält dieser Client eine neue Client-ID; neuere Änderungen anderer Clients werden beim nächsten Abgleich automatisch wieder übernommen.\n• Lokal seit der Sicherung vorgenommene, noch nicht replizierte Änderungen sind nur in der automatischen Sicherheitskopie enthalten.", "Wiederherstellen", true)) return;
                if (await Ui.Save(() => Svc.RestoreBackup(b.File), "Wiederherstellung abgeschlossen."))
                    await MainWindow.Instance!.Reopen();
            }
        }
        foreach (var c in g.Columns.Where(c => c.Key == "more")) c.Click = (r, ctl) => _ = Act(B(r));
        g.RowOpen = r => _ = Act(B(r));
        _ = Load();
        var now = Look.Btn("Jetzt sichern", Icons.ContentSave, "header", async () =>
        {
            var (ok, info) = await Ui.Save(() => Svc.CreateBackup("manuell"));
            if (ok && info != null) Toasts.Show(info.Ok ? "Sicherung erstellt und geprüft." : "Sicherung fehlerhaft: " + info.Message, info.Ok ? "ok" : "error");
            await Load();
        });
        now.IsVisible = can;
        var folder = Look.IconBtn(Icons.FolderOpen, "Sicherungsordner öffnen", () =>
        {
            var d = Md.Setting("backup_dir", "");
            OpenFolder(string.IsNullOrWhiteSpace(d) ? Path.Combine(AppConfig.DataDirectory, "Backups") : Path.IsPathRooted(d) ? d : Path.Combine(AppConfig.DataDirectory, d));
        }, "onblue");
        return Scroll(
            Info("Jeder Client sichert seine vollständige lokale Kopie einschließlich noch nicht replizierter Änderungen (nur solange NEOS geöffnet ist). Die Replikation ersetzt keine Datensicherung. " +
                 "Sicherungsziel: von der Klinik-IT freigegebener, verschlüsselter und versionierter Speicherort (z. B. Netzlaufwerk mit Zugriffsbeschränkung). Jede Sicherung wird nach dem Schreiben auf Integrität geprüft; " +
                 "die Pseudonymisierungstabelle wird getrennt mitgesichert. Wiederherstellung nur kontrolliert durch Administratoren mit vorheriger Sicherheitskopie."),
            Group("Automatische Sicherung", Icons.CalendarClock, new Border
            {
                Padding = new Thickness(14),
                Child = Look.V(0,
                    SettingRow("backup_auto", "Automatische Sicherung", "1", "bool", hint: "Bei geöffnetem NEOS im eingestellten Intervall"),
                    SettingRow("backup_interval_hours", "Intervall (Stunden)", "24", validate: v => int.TryParse(v, out var i) && i is >= 1 and <= 168 ? null : "1–168 Stunden."),
                    SettingRow("backup_time", "Uhrzeit (bei täglicher Sicherung)", "12:30", validate: v => v.Length == 0 || DateUtil.ParseTime(v) != null ? null : "Ungültige Uhrzeit."),
                    SettingRow("backup_keep", "Aufzubewahrende automatische Sicherungen", "30", validate: v => int.TryParse(v, out var i) && i is >= 3 and <= 1000 ? null : "3–1000."),
                    SettingRow("backup_dir", "Sicherungsverzeichnis", "", hint: "Leer = Unterordner Backups im Datenordner. Freigegebenes Netzlaufwerk empfohlen (unabhängig vom Arbeitsplatz).")),
            }),
            Group("Vorhandene Sicherungen", Icons.BackupRestore, g, Look.H(8, folder, now)));
    }

    // ================================================================ 13 Änderungsprotokoll

    Control BuildAudit()
    {
        if (!(AppState.Can(Perm.AuditView) || Admin)) return Readonly("Das Änderungsprotokoll ist berechtigten Benutzern vorbehalten.");
        AuditEntry A(object r) => (AuditEntry)r;
        var g = Grid("set.audit", 520);
        g.ShrinkToFit = true; g.ShrinkLimit = 0.75;
        g.RowKey = r => A(r).Id;
        g.Columns.Add(new SheetColumn { Key = "ts", Header = "Zeitpunkt", Width = 140, Get = r => Labels.Ts(A(r).Ts), SortKey = r => A(r).Ts });
        g.Columns.Add(new SheetColumn { Key = "user", Header = "Benutzer", Width = 100, Bold = true, Get = r => A(r).UserName });
        g.Columns.Add(new SheetColumn { Key = "action", Header = "Aktion", Width = 130, Get = r => Labels.Action(A(r).Action) });
        g.Columns.Add(new SheetColumn { Key = "entity", Header = "Bereich", Width = 150, Get = r => Labels.Table(A(r).Entity) });
        g.Columns.Add(new SheetColumn { Key = "id", Header = "Datensatz", Width = 90, Visible = false, Get = r => A(r).EntityId?.ToString() });
        g.Columns.Add(new SheetColumn { Key = "field", Header = "Feld", Width = 100, Get = r => A(r).Field });
        g.Columns.Add(new SheetColumn { Key = "old", Header = "Alter Wert", Width = 150, Get = r => A(r).OldValue });
        g.Columns.Add(new SheetColumn { Key = "new", Header = "Neuer Wert", Width = 150, Get = r => A(r).NewValue });
        g.Columns.Add(new SheetColumn { Key = "info", Header = "Information", Width = 240, Stretch = 1, Get = r => A(r).Info });
        g.LoadPrefs();
        var from = new TextBox { Text = DateUtil.De2(DateUtil.Today.AddDays(-7)), Width = 110, Watermark = "von" };
        var to = new TextBox { Text = DateUtil.De2(DateUtil.Today), Width = 110, Watermark = "bis" };
        var user = new TextBox { Width = 120, Watermark = "Benutzer" };
        var entityKeys = new[] { "", "appointments", "patients", "cases", "consents", "materials", "participants", "wp_weeks", "wp_cells", "wp_templates", "duties", "tasks", "lookups", "staff", "products", "users", "settings", "peer", "sync_conflicts", "backup", "restore", "system" };
        var entity = new ComboBox { ItemsSource = entityKeys.Select(k => k == "" ? "alle Bereiche" : Labels.Table(k)).ToList(), SelectedIndex = 0, Width = 190 };
        var text = new TextBox { Width = 200, Watermark = "Text" };
        async Task Load()
        {
            var f = new AuditFilter
            {
                From = DateUtil.ParseDate(from.Text) is { } a ? DateUtil.Iso(a) : null, To = DateUtil.ParseDate(to.Text) is { } b ? DateUtil.Iso(b) : null,
                User = string.IsNullOrWhiteSpace(user.Text) ? null : user.Text.Trim(), Entity = entity.SelectedIndex > 0 ? entityKeys[entity.SelectedIndex] : null,
                Text = string.IsNullOrWhiteSpace(text.Text) ? null : text.Text.Trim(), Max = 5000,
            };
            var l = await Ui.Load(() => Svc.GetAudit(f));
            if (l != null) g.SetRows(l);
        }
        var bar = new WrapPanel();
        foreach (Control c in new Control[] { Look.Labeled("Von", from), Look.Labeled("Bis", to), Look.Labeled("Benutzer", user), Look.Labeled("Bereich", entity), Look.Labeled("Text", text) }) { c.Margin = new Thickness(0, 0, 10, 6); bar.Children.Add(c); }
        var search = Look.Btn("Anzeigen", Icons.Magnify, "primary", () => _ = Load());
        search.VerticalAlignment = VerticalAlignment.Bottom; search.Margin = new Thickness(0, 0, 10, 6);
        bar.Children.Add(search);
        var verify = Look.Btn("Integrität prüfen", Icons.ShieldCheckOutline, "header", async () =>
        {
            var (ok, res) = await Ui.Save(() => Svc.VerifyAuditChain());
            if (ok) await Dialogs.Message("Prüfung des Änderungsprotokolls", res ?? "", Icons.ShieldCheckOutline);
        });
        var export = Look.IconBtn(Icons.FileExcel, "Als Excel exportieren", () => _ = Exporter.ExportGrid(g, "Änderungsprotokoll", "Änderungsprotokoll", true), "onblue");
        _ = Load();
        return Scroll(
            Info("Das Änderungsprotokoll ist unveränderlich (Schreibschutz in der Datenbank) und je Client durch eine Hash-Kette gesichert. Es wird mit allen Clients synchronisiert; jede Änderung ist eindeutig einem Benutzer zugeordnet."),
            Group("Filter", Icons.Filter, new Border { Padding = new Thickness(12), Child = bar }),
            Group("Einträge", Icons.History, g, Look.H(8, export, verify)));
    }

    // ================================================================ 14 Systeminformationen und Fehlerdiagnose

    Control BuildSystem()
    {
        var host = new StackPanel { Spacing = 12 };
        async Task Load()
        {
            var s = await Ui.Load(() => Svc.GetSystemStatus());
            host.Children.Clear();
            if (s == null) return;
            host.Children.Add(Group("System", Icons.Monitor, KeyValue(
                ("NEOS-Version", typeof(MainWindow).Assembly.GetName().Version?.ToString(3)),
                ("Datenbankschema", $"Version {s.SchemaVersion}"),
                ("Peer-Protokoll", $"Version {PeerNode.ProtocolVersion}"),
                ("Betriebsart", AppState.Peer != null ? "Dezentraler Peer-Betrieb" : "Einzelplatzbetrieb"),
                ("Datenbankdatei", s.DatabasePath),
                ("Datenbankgröße", $"{s.DatabaseSize / 1024d / 1024d:N1} MB"),
                ("Letzte Sicherung", s.LastBackup ?? "keine"),
                ("Datenordner", AppConfig.DataDirectory),
                ("Programmordner", AppConfig.BaseDirectory),
                (".NET-Laufzeit", $"{Environment.Version} (integriert, keine Installation erforderlich)"),
                ("Betriebssystem", System.Runtime.InteropServices.RuntimeInformation.OSDescription),
                ("Rechner / Windows-Benutzer", $"{Environment.MachineName} / {Environment.UserName}"),
                ("Angemeldet", $"{AppState.Session.DisplayName} ({AppState.Session.Username})"))));
            host.Children.Add(Group("Datenbestand", Icons.Database, KeyValue(s.Counts.Select(kv => (Labels.Table(kv.Key), (string?)kv.Value.ToString("N0", CultureInfo.GetCultureInfo("de-DE")))).ToArray())));
            var log = new SelectableTextBlock { Text = ErrorLog.ReadRecent(20000) is { Length: > 0 } t ? t : "Keine Einträge.", FontFamily = new FontFamily(Mono), FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
            host.Children.Add(Group("Fehlerprotokoll (lokal, ohne Patientendaten)", Icons.Bug, new ScrollViewer { Content = new Border { Padding = new Thickness(12), Child = log }, MaxHeight = 320 },
                Look.H(8, Look.IconBtn(Icons.FolderOpen, "Protokollordner öffnen", () => OpenFolder(ErrorLog.Dir), "onblue"))));
        }
        var check = Look.Btn("Integritätsprüfung", Icons.ShieldCheckOutline, "primary", async () =>
        {
            var (ok, res) = await Ui.Save(() => Svc.RunIntegrityCheck());
            if (ok) await Dialogs.Message("Integritätsprüfung", res ?? "");
        });
        check.IsEnabled = Admin || AppState.Can(Perm.Backup);
        var data = Look.Btn("Datenordner öffnen", Icons.FolderOpen, "secondary", () => OpenFolder(AppConfig.DataDirectory));
        data.IsEnabled = Admin;
        _ = Load();
        return Scroll(Look.H(8, check, data, Look.Btn("Aktualisieren", Icons.Refresh, "secondary", () => _ = Load())), host);
    }

    // ================================================================ 15 Konfliktübersicht und Datenqualität

    Control BuildConflicts()
    {
        ReplConflict K(object r) => (ReplConflict)r;
        var g = Grid("set.conflicts", 460);
        g.RowKey = r => K(r).Id;
        var names = new Dictionary<string, string> { ["appointments"] = "Termin", ["patients"] = "Patient", ["consents"] = "Aufklärung", ["materials"] = "Material", ["wp_cells"] = "Wochenplan", ["duties"] = "Dienst", ["tasks"] = "Aufgabe", ["lookups"] = "Stammdaten", ["staff"] = "Mitarbeiter", ["users"] = "Benutzer", ["settings"] = "Einstellung", ["audit_log"] = "Protokoll" };
        string Origin(long? n) => n is null ? "?" : AppState.LocalContext is { } ctx ? PeerName(ctx, n.Value) : n.Value.ToString();
        g.Columns.Add(new SheetColumn { Key = "state", Header = "Status", Width = 90, Get = r => K(r).Resolved ? "aufgelöst" : "offen", Pill = r => K(r).Resolved ? ("#DDF3E2", "#1E6B30") : ("#FDE2E2", "#B3261E") });
        g.Columns.Add(new SheetColumn { Key = "ts", Header = "Erkannt", Width = 140, Get = r => Labels.Ts(K(r).Ts), SortKey = r => K(r).Ts });
        g.Columns.Add(new SheetColumn { Key = "kind", Header = "Art", Width = 190, Get = r => K(r).Kind });
        g.Columns.Add(new SheetColumn { Key = "tbl", Header = "Bereich", Width = 100, Bold = true, Get = r => names.TryGetValue(K(r).Tbl, out var n) ? n : K(r).Tbl });
        g.Columns.Add(new SheetColumn { Key = "pk", Header = "Datensatz", Width = 90, Visible = false, Get = r => K(r).Pk });
        g.Columns.Add(new SheetColumn { Key = "col", Header = "Feld", Width = 110, Get = r => K(r).Col ?? "(ganzer Datensatz)" });
        g.Columns.Add(new SheetColumn { Key = "kept", Header = "Geltender Wert", Width = 170, Get = r => K(r).KeptValue, Tooltip = r => $"Stempel {K(r).KeptHlc}" });
        g.Columns.Add(new SheetColumn { Key = "other", Header = "Konkurrierender Wert", Width = 200, Stretch = 1, Get = r => K(r).OtherValue, Tooltip = r => $"von Client {Origin(K(r).OtherOrigin)}, Stempel {K(r).OtherHlc}" });
        g.Columns.Add(new SheetColumn { Key = "origin", Header = "Herkunft", Width = 110, Get = r => Origin(K(r).OtherOrigin) });
        g.Columns.Add(new SheetColumn { Key = "res", Header = "Auflösung", Width = 200, Get = r => K(r).Resolved ? $"{K(r).Resolution} ({K(r).ResolvedBy}, {K(r).ResolvedAt})" : null });
        g.Columns.Add(new SheetColumn { Key = "more", Header = "", Width = 30, MinWidth = 30, Kind = CellKind.Action, ActionIcon = Icons.DotsHorizontal, Sortable = false });
        g.LoadPrefs();
        g.RowMuted = r => K(r).Resolved;
        var showResolved = new CheckBox { Content = "Aufgelöste anzeigen", Foreground = Brushes.White };
        async Task Load() { var all = showResolved.IsChecked == true; var l = await Ui.Load(() => Svc.GetSyncConflicts(all)); if (l != null) g.SetRows(l); }
        showResolved.IsCheckedChanged += (_, _) => _ = Load();
        async Task Resolve(ReplConflict k)
        {
            var note = new TextBox { Watermark = "Begründung/Notiz (optional)" };
            var buttons = new List<(string, string, string)> { ("cancel", "Schließen", "secondary") };
            if (!k.Resolved && (Admin || CanMd))
            {
                buttons.Add(("keep", "Geltenden Wert bestätigen", "secondary"));
                if (k.Col != null) buttons.Add(("take", "Konkurrierenden Wert übernehmen", "primary"));
            }
            var r = await Dialogs.Show("Konflikt", Look.V(10, KeyValue(("Bereich", names.TryGetValue(k.Tbl, out var n) ? n : k.Tbl), ("Datensatz", k.Pk), ("Feld", k.Col ?? "ganzer Datensatz"), ("Art", k.Kind),
                    ("Geltender Wert", k.KeptValue), ("Konkurrierender Wert", k.OtherValue), ("Herkunft", Origin(k.OtherOrigin)), ("Zeitstempel", $"geltend {k.KeptHlc} · konkurrierend {k.OtherHlc}"),
                    ("Auflösung", k.Resolved ? $"{k.Resolution} – {k.ResolvedBy}, {k.ResolvedAt}" : "offen")), k.Resolved ? new Control() : note),
                buttons, 680, Icons.AlertOctagon);
            var noteText = note.Text;
            if (r is "keep" or "take" && await Ui.Save(() => Svc.ResolveSyncConflict(k.Id, r == "take", noteText), "Konflikt aufgelöst (wird an alle Clients übertragen)."))
                await Load();
        }
        foreach (var c in g.Columns.Where(c => c.Key == "more")) c.Click = (r, ctl) => _ = Resolve(K(r));
        g.RowOpen = r => _ = Resolve(K(r));
        _ = Load();

        // Datenqualität: zurückgestellte Einträge
        var pend = new StackPanel { Spacing = 4 };
        if (AppState.LocalContext is { } lc)
        {
            using var c = lc.Db.Open();
            var rows = c.Query<(string reason, long n)>("SELECT reason, count(*) FROM repl_pending GROUP BY reason").ToList();
            if (rows.Count == 0) pend.Children.Add(new TextBlock { Text = "Keine zurückgestellten Synchronisationseinträge – alle empfangenen Änderungen sind angewendet.", FontSize = 12.5 });
            foreach (var (reason, n) in rows) pend.Children.Add(new TextBlock { Text = $"{n} Eintrag/Einträge: {reason}", FontSize = 12.5, Foreground = Look.B(Look.Warn) });
        }
        return Scroll(
            Info("Gleichzeitige Änderungen desselben Feldes auf verschiedenen Clients werden feldweise zusammengeführt; der zeitlich spätere Wert (hybride logische Uhr, robust gegenüber abweichenden Rechneruhren) gilt vorläufig, " +
                 "der konkurrierende Wert bleibt hier mit Herkunft und Versionsinformation vollständig erhalten. Die Konfliktliste ist auf allen Clients identisch; die Auflösung durch berechtigte Benutzer wird protokolliert und an alle Clients übertragen."),
            Group("Bearbeitungskonflikte", Icons.AlertOctagon, g, showResolved),
            Group("Datenqualität der Synchronisation", Icons.ShieldCheckOutline, new Border { Padding = new Thickness(14), Child = pend }));
    }

    static string PeerName(ServiceContext ctx, long node)
    {
        if (node == ReplState.Node) return "dieser Client";
        try { using var c = ctx.Db.Open(); return c.ExecuteScalar<string?>("SELECT name FROM repl_peers WHERE node=@n", new { n = node }) ?? $"Client {node}"; }
        catch { return $"Client {node}"; }
    }

    // ================================================================ 16 Datenimport und Migration

    Control BuildImport()
    {
        if (!Admin) return Readonly("Datenimporte sind Administratoren vorbehalten.");
        var target = new ComboBox { ItemsSource = new[] { "Mitarbeiter (Nachname;Vorname;Titel;Kürzel;Funktion)", "Produkte (Name;Hersteller;Kategorie;Modell;Größen;REF)", "Stationen (Name;Kürzel;Farbe)" }, SelectedIndex = 0, MinWidth = 420 };
        var input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 220, FontFamily = new FontFamily(Mono), FontSize = 12, Watermark = "CSV-Zeilen einfügen (Trennzeichen ; oder Tabulator, z. B. aus Excel kopiert). Kopfzeile optional." };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        var load = Look.Btn("Datei laden …", Icons.FolderOpen, "secondary", async () =>
        {
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "CSV-Datei wählen", AllowMultiple = false, FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("CSV/Text") { Patterns = new[] { "*.csv", "*.txt" } } } });
            if (files.Count == 0) return;
            await using var s = await files[0].OpenReadAsync();
            using var rd = new StreamReader(s, Encoding.UTF8, true);
            input.Text = await rd.ReadToEndAsync();
        });
        var run = Look.Btn("Prüfen und importieren", Icons.TrayArrowDown, "primary", async () =>
        {
            var lines = (input.Text ?? "").Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();
            if (lines.Count == 0) { Toasts.Show("Keine Daten.", "warn"); return; }
            string[] Split(string l) => l.Split(l.Contains('\t') ? '\t' : ';').Select(x => x.Trim().Trim('"')).ToArray();
            var rows = lines.Select(Split).ToList();
            if (rows[0].Any(c => c.Equals("Nachname", StringComparison.OrdinalIgnoreCase) || c.Equals("Name", StringComparison.OrdinalIgnoreCase))) rows.RemoveAt(0);
            var kind = target.SelectedIndex;
            var preview = string.Join("\n", rows.Take(8).Select(r => string.Join(" | ", r)));
            if (!await Dialogs.Confirm("Import bestätigen", $"{rows.Count} Datensätze importieren? Vorhandene Einträge mit gleichem Namen werden übersprungen.\n\nVorschau:\n{preview}", "Importieren")) return;
            int ok = 0, skip = 0, err = 0;
            foreach (var r in rows)
            {
                if (r.Length == 0 || r[0].Length == 0) { skip++; continue; }
                string? C(int i) => i < r.Length && r[i].Length > 0 ? r[i] : null;
                bool success;
                switch (kind)
                {
                    case 0:
                        if (Md.Staff.Any(s => string.Equals(s.Name, r[0], StringComparison.OrdinalIgnoreCase) && string.Equals(s.FirstName ?? "", C(1) ?? "", StringComparison.OrdinalIgnoreCase))) { skip++; continue; }
                        success = (await Ui.Save(() => Svc.Insert("staff", new() { ["name"] = r[0], ["first_name"] = C(1), ["title"] = C(2), ["short_code"] = C(3), ["function"] = C(4), ["active"] = 1L }))).ok;
                        break;
                    case 1:
                        if (Md.Products.Any(p => string.Equals(p.Name, r[0], StringComparison.OrdinalIgnoreCase))) { skip++; continue; }
                        var man = C(1) is { } mn ? Md.FindByName(Cat.Manufacturer, mn)?.Id : null;
                        var cat = C(2) is { } cn ? Md.FindByName(Cat.DeviceCategory, cn)?.Id : null;
                        success = (await Ui.Save(() => Svc.Insert("products", new() { ["name"] = r[0], ["manufacturer_id"] = man, ["category_id"] = cat, ["model"] = C(3), ["sizes"] = C(4), ["ref_no"] = C(5), ["active"] = 1L }))).ok;
                        break;
                    default:
                        if (Md.FindByName(Cat.Station, r[0]) != null) { skip++; continue; }
                        success = (await Ui.Save(() => Svc.Insert("lookups", new() { ["category"] = Cat.Station, ["name"] = r[0], ["short_code"] = C(1), ["color"] = C(2) is { } col && Color.TryParse(col, out _) ? col : null, ["active"] = 1L }))).ok;
                        break;
                }
                if (success) ok++; else err++;
            }
            AppState.ReloadMasterData();
            result.Text = $"Import abgeschlossen: {ok} angelegt, {skip} übersprungen, {err} fehlerhaft. Alle Anlagen sind protokolliert und werden synchronisiert.";
        });
        return Scroll(
            Info("Stammdaten können aus CSV-Dateien oder per Kopieren aus Excel übernommen werden. Patientendaten werden nicht massenhaft importiert (Datenschutz: Patienten werden im Arbeitsablauf erfasst, nicht per Massenimport)."),
            Group("Stammdatenimport", Icons.TrayArrowDown, new Border { Padding = new Thickness(14), Child = Look.V(10, Look.Labeled("Zieltabelle", target), input, Look.H(8, load, run), result) }),
            Group("Migration in den Peer-Betrieb", Icons.LanConnect, new Border
            {
                Padding = new Thickness(14),
                Child = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
                    Text = "Ein bestehender Einzelplatz-Datenbestand wird ohne Datenverlust in den Peer-Betrieb übernommen, indem auf diesem Client unter „Datenbank und Peer-Synchronisation“ ein neues NEOS-Netz gegründet wird. " +
                           "Alle weiteren Clients treten bei und erhalten eine vollständige, geprüfte Kopie. Einzelplatz- und Peer-Betrieb verwenden dieselbe Datenbankstruktur. Schemaänderungen bei Updates werden automatisch migriert (vorher automatische Sicherung); " +
                           "Clients mit unterschiedlichem Datenbankschema synchronisieren nicht miteinander, bis alle aktualisiert sind.",
                },
            }));
    }

    // ================================================================ 17 Aktualisierungen und Freigabeinformationen

    Control BuildRelease()
    {
        var ver = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "?";
        var meta = typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "NeosBuildUtc")?.Value;
        var built = DateTime.TryParse(meta, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var b)
            ? b.ToLocalTime() : File.GetLastWriteTime(Environment.ProcessPath ?? Path.Combine(AppConfig.BaseDirectory, "NEOS.exe"));
        return Scroll(
            Group("Version", Icons.InformationOutline, KeyValue(
                ("NEOS", ver), ("Build", built.ToString("dd.MM.yyyy HH:mm")), ("Datenbankschema", Schema.CurrentVersion.ToString()), ("Peer-Protokoll", PeerNode.ProtocolVersion.ToString()),
                ("Datenbestand", Md.Setting("data_mode", "test") == "test" ? "TESTBETRIEB – ausschließlich fiktive Patientendaten" : "Produktivbetrieb"))),
            Group("Freigabestatus", Icons.ShieldCheckOutline, new Border
            {
                Padding = new Thickness(14),
                Child = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
                    Text = "Die dezentrale Peer-Architektur und der Betrieb im klinikeigenen Netzwerk sind durch die Klinik-IT freigegeben. Clients kommunizieren ausschließlich direkt untereinander über ihre PC-Namen " +
                           "(TLS 1.2/1.3, gegenseitige Geräteauthentifizierung per Fingerabdruck), ohne Server, Cloud oder Internet. Schulungs- und Testbestände mit fiktiven Daten werden in getrennten Programm-/Datenordnern geführt " +
                           "und sind in Statuszeile, Ausdrucken und Exporten gekennzeichnet.",
                },
            }),
            Group("Aktualisierung", Icons.TrayArrowDown, new Border
            {
                Padding = new Thickness(14),
                Child = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
                    Text = "Portable Version: NEOS schließen, neuen Programmordner entpacken und den Ordner „Data“ sowie NEOS.config.json übernehmen (oder neue Programmdateien über die alten kopieren; Data bleibt unberührt). " +
                           "Installer: erkennt eine vorhandene Installation, ersetzt ausschließlich Programmdateien und lässt Daten, Geräteidentität, Zertifikat und Synchronisationshistorie unverändert. " +
                           "Beim ersten Start nach einem Update wird das Datenbankschema nach automatischer Sicherung migriert. Alle Clients eines Netzes sollen zeitnah auf dieselbe Version aktualisiert werden; " +
                           "Clients mit abweichendem Schema tauschen bis dahin keine Daten aus (Änderungen bleiben lokal erhalten und werden danach übertragen). Es erfolgt keine automatische Aktualisierung über das Internet.",
                },
            }),
            Group("Bekannte Einschränkungen und nicht durchgeführte Prüfungen", Icons.Alert, new Border
            {
                Padding = new Thickness(14),
                Child = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Text = Limitations },
            }));
    }

    public const string Limitations =
        "• Verschlüsselung der lokalen Datenbank: erfolgt über das Betriebssystem (BitLocker/EFS des freigegebenen Arbeitsplatzes); eine anwendungsseitige Datenbankverschlüsselung ist nicht integriert.\n" +
        "• Sicherungen werden geprüft, aber nicht anwendungsseitig verschlüsselt – Ablage nur auf einem von der Klinik-IT freigegebenen, verschlüsselten und versionierten Speicherort.\n" +
        "• Die Pseudonymisierungs-Zuordnungstabelle wird bewusst nicht synchronisiert (verbleibt lokal je Client).\n" +
        "• Konflikterkennung: gleichzeitige Änderungen desselben Feldes werden über hybride logische Zeitstempel erkannt; nacheinander auf getrennten Clients ohne zwischenzeitlichen Abgleich vorgenommene Änderungen gelten ebenfalls als Konflikt und werden zur Prüfung aufbewahrt.\n" +
        "• Sicherheitsprüfung nach OWASP Top 10:2025 (ab Version 1.2.1), Befunde behoben; Bericht im Quellcode unter docs/Sicherheitspruefung-OWASP-Top10.md.\n• Getestet: automatisierter Mehrknotentest (3 Clients, gleichzeitige Änderungen, Löschungen, Beitritt per Vollkopie, Konvergenz identischer Datenstände inkl. Konfliktliste, Adressierung per PC-Name) unter Linux; Integrationstests zusätzlich im Windows-Release-Build; Referenzdatensatz der Auswertungslogik (Zählweisen, Alter, Device-Bedingungen, Stichwortsuche, Deskriptivstatistik); Oberflächentests headless bei 1600 × 940 und 1280 × 800.\n" +
        "• Nicht durchgeführt: Test auf Windows-Zielrechnern der Klinik, Lasttest mit mehr als 3 Clients und Datenbeständen > 100 000 Terminen, Penetrationstest, Test mit Klinik-Firewall/Proxy, Barrierefreiheitsprüfung, Ausfallsimulation mit Stromausfall.\n" +
        "• Code-Signatur der EXE und des Installers liegt nicht vor (Windows SmartScreen-Hinweis möglich).";
}
