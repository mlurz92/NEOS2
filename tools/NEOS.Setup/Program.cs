using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace NEOS.Setup;

/// <summary>
/// NEOS-Installationsprogramm (Benutzerinstallation, keine Administratorrechte, keine Netzwerkzugriffe, keine Dienste).
/// Aufruf:  NEOS-Setup.exe            – Assistent
///          NEOS-Setup.exe /S [/D=Pfad] [/nodesktop] – unbeaufsichtigt (Softwareverteilung)
///          NEOS-Setup.exe /uninstall [/S]           – Deinstallation (Daten bleiben erhalten, sofern nicht ausdrücklich gewählt)
/// Bei einer Aktualisierung werden ausschließlich Programmdateien ersetzt; der Ordner „Data“ (Datenbank, Sicherungen, Geräteidentität,
/// Zertifikat, Synchronisationshistorie, Pseudonymtabelle) und NEOS.config.json bleiben unverändert.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Program
{
    public const string AppName = "NEOS";
    public const string Display = "NEOS – Neuroradiologisches Organisations- und Ressourcen-System";
    public const string UninstKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NEOS";
    public const string ManifestName = "install.manifest";
    public const string UninstallerName = "NEOS-Deinstallation.exe";
    public static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "NEOS");

    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool silent = args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase));
        bool uninstall = args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
        var dirArg = args.FirstOrDefault(a => a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))?[3..];
        try
        {
            if (uninstall)
            {
                var dir = Installer.Existing()?.dir ?? Path.GetDirectoryName(Environment.ProcessPath)!;
                if (!silent && MessageBox.Show($"NEOS aus\n{dir}\nentfernen?\n\nDie Daten (Ordner „Data“) bleiben erhalten, sofern Sie dies im nächsten Schritt nicht ausdrücklich anders wählen.", "NEOS deinstallieren", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;
                bool removeData = !silent && MessageBox.Show("Sollen auch die NEOS-DATEN dieses Arbeitsplatzes gelöscht werden?\n\n(Datenbank, Sicherungen, Geräteidentität, Zertifikat, Pseudonymtabelle)\n\nACHTUNG: Nicht replizierte Änderungen gehen verloren. Im Zweifel „Nein“ wählen und die Daten gemäß Vorgaben der Klinik-IT sichern bzw. löschen.", "Daten löschen?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                Installer.Uninstall(dir, removeData);
                if (!silent) MessageBox.Show(removeData ? "NEOS und seine Daten wurden entfernt." : $"NEOS wurde entfernt. Die Daten befinden sich weiterhin in\n{Path.Combine(dir, "Data")}", "NEOS", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            if (silent)
            {
                Installer.Install(dirArg ?? Installer.Existing()?.dir ?? DefaultDir, !args.Any(a => a.Equals("/nodesktop", StringComparison.OrdinalIgnoreCase)), true, null);
                return 0;
            }
            Application.Run(new SetupForm(dirArg));
            return 0;
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show("Installation fehlgeschlagen:\n\n" + ex.Message, "NEOS-Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }
}

[SupportedOSPlatform("windows")]
internal static class Installer
{
    public static (string dir, string version)? Existing()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Program.UninstKey);
        if (k?.GetValue("InstallLocation") is string d && Directory.Exists(d)) return (d, k.GetValue("DisplayVersion") as string ?? "?");
        return null;
    }

    static Stream Payload() => Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")
        ?? throw new InvalidOperationException("Installationspaket fehlt in dieser Setup-Datei.");

    static bool Protected(string rel)
    {
        rel = rel.Replace('\\', '/');
        return rel.StartsWith("Data/", StringComparison.OrdinalIgnoreCase) || rel.Equals("Data", StringComparison.OrdinalIgnoreCase)
            || rel.Equals("NEOS.config.json", StringComparison.OrdinalIgnoreCase);
    }

    public static bool AppRunning(string dir)
    {
        try
        {
            var exe = Path.GetFullPath(Path.Combine(dir, "NEOS.exe"));
            return Process.GetProcessesByName("NEOS").Any(p => { try { return string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase); } catch { return true; } });
        }
        catch { return false; }
    }

    public static void Install(string dir, bool desktop, bool startMenu, IProgress<(int pct, string text)>? progress)
    {
        dir = Path.GetFullPath(dir);
        if (AppRunning(dir)) throw new InvalidOperationException("NEOS ist an diesem Arbeitsplatz noch geöffnet. Bitte NEOS beenden (ausstehende Änderungen werden dabei übertragen) und die Installation erneut starten.");
        Directory.CreateDirectory(dir);
        // Alte Programmdateien laut Manifest entfernen (nie Data / Konfiguration)
        var manifest = Path.Combine(dir, Program.ManifestName);
        if (File.Exists(manifest))
            foreach (var rel in File.ReadAllLines(manifest).Where(l => l.Length > 0 && !Protected(l)))
                try { if (Inside(dir, rel) is { } f && File.Exists(f)) File.Delete(f); } catch { }
        var written = new List<string>();
        using (var zip = new ZipArchive(Payload(), ZipArchiveMode.Read))
        {
            var entries = zip.Entries.Where(e => e.Name.Length > 0).ToList();
            int i = 0;
            foreach (var e in entries)
            {
                i++;
                var rel = e.FullName.Replace('/', Path.DirectorySeparatorChar);
                if (Protected(e.FullName) && File.Exists(Path.Combine(dir, rel))) continue; // vorhandene Daten/Konfiguration nie überschreiben
                var target = Path.GetFullPath(Path.Combine(dir, rel));
                if (Inside(dir, rel) is null) continue; // Schutz vor Pfadmanipulation (Zip-Slip)
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
                if (!Protected(e.FullName)) written.Add(e.FullName);
                if (i % 10 == 0) progress?.Report((5 + 85 * i / entries.Count, $"Kopiere {e.Name} …"));
            }
        }
        Directory.CreateDirectory(Path.Combine(dir, "Data"));
        // Deinstallationsprogramm
        var self = Environment.ProcessPath!;
        var uninst = Path.Combine(dir, Program.UninstallerName);
        if (!string.Equals(Path.GetFullPath(self), uninst, StringComparison.OrdinalIgnoreCase)) File.Copy(self, uninst, true);
        written.Add(Program.UninstallerName);
        File.WriteAllLines(manifest, written);
        progress?.Report((92, "Verknüpfungen …"));
        var exe = Path.Combine(dir, "NEOS.exe");
        if (desktop) Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NEOS.lnk"), exe, dir);
        if (startMenu)
        {
            var sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NEOS");
            Directory.CreateDirectory(sm);
            Shortcut(Path.Combine(sm, "NEOS.lnk"), exe, dir);
            Shortcut(Path.Combine(sm, "NEOS deinstallieren.lnk"), uninst, dir, "/uninstall");
        }
        using (var k = Registry.CurrentUser.CreateSubKey(Program.UninstKey))
        {
            k.SetValue("DisplayName", Program.Display);
            k.SetValue("DisplayVersion", Program.Version);
            k.SetValue("Publisher", "Klinikum St. Georg Leipzig – Klinik für Neuroradiologie");
            k.SetValue("InstallLocation", dir);
            k.SetValue("DisplayIcon", exe);
            k.SetValue("UninstallString", $"\"{uninst}\" /uninstall");
            k.SetValue("QuietUninstallString", $"\"{uninst}\" /uninstall /S");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("EstimatedSize", (int)(Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly).Sum(f => new FileInfo(f).Length) / 1024), RegistryValueKind.DWord);
        }
        progress?.Report((100, "Fertig"));
    }

    /// <summary>Vollständiger Pfad nur, wenn er innerhalb des Installationsordners liegt (manipulierte Manifest-/Archiveinträge wie „..\\“ werden ignoriert).</summary>
    static string? Inside(string dir, string rel)
    {
        var root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, rel));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    public static void Uninstall(string dir, bool removeData)
    {
        if (AppRunning(dir)) throw new InvalidOperationException("NEOS ist noch geöffnet. Bitte zuerst beenden.");
        var manifest = Path.Combine(dir, Program.ManifestName);
        if (File.Exists(manifest))
            foreach (var rel in File.ReadAllLines(manifest).Where(l => l.Length > 0 && !Protected(l) && l != Program.UninstallerName))
                try { if (Inside(dir, rel) is { } f) File.Delete(f); } catch { }
        try { File.Delete(manifest); } catch { }
        foreach (var lnk in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NEOS.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NEOS", "NEOS.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NEOS", "NEOS deinstallieren.lnk"),
        }) try { File.Delete(lnk); } catch { }
        try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NEOS")); } catch { }
        if (removeData) try { Directory.Delete(Path.Combine(dir, "Data"), true); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(Program.UninstKey, false); } catch { }
        // leere Unterordner entfernen; das laufende Deinstallationsprogramm wird verzögert gelöscht
        foreach (var d in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
            try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        var self = Path.Combine(dir, Program.UninstallerName);
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 > nul & del /q \"{self}\" & rmdir \"{dir}\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch { }
    }

    /// <summary>Verknüpfung über die Windows-Shell (WScript.Shell), ohne Zusatzbibliotheken.</summary>
    static void Shortcut(string lnk, string target, string workDir, string? args = null)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host nicht verfügbar");
        var shell = Activator.CreateInstance(t)!;
        try
        {
            var sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk })!;
            var st = sc.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { Path.Combine(workDir, "NEOS.exe") + ",0" });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { Program.Display });
            if (args != null) st.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sc);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }
}

[SupportedOSPlatform("windows")]
internal sealed class SetupForm : Form
{
    readonly TextBox _dir = new() { Width = 420 };
    readonly CheckBox _desktop = new() { Text = "Verknüpfung auf dem Desktop anlegen", Checked = true, AutoSize = true };
    readonly CheckBox _start = new() { Text = "Eintrag im Startmenü anlegen", Checked = true, AutoSize = true };
    readonly CheckBox _launch = new() { Text = "NEOS nach der Installation starten", Checked = true, AutoSize = true };
    readonly ProgressBar _bar = new() { Width = 520, Height = 16 };
    readonly Label _status = new() { AutoSize = true, ForeColor = Color.FromArgb(91, 107, 130) };
    readonly Button _ok = new() { Text = "Installieren", Width = 130, Height = 32 };
    readonly Button _cancel = new() { Text = "Abbrechen", Width = 110, Height = 32 };

    public SetupForm(string? dir)
    {
        Text = $"NEOS {Program.Version} – Installation";
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(580, 430); BackColor = Color.White;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }
        var ex = Installer.Existing();
        _dir.Text = dir ?? ex?.dir ?? Program.DefaultDir;
        var head = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Color.FromArgb(11, 42, 91) };
        head.Controls.Add(new Label { Text = "NEOS", Font = new Font("Segoe UI", 20f, FontStyle.Bold), ForeColor = Color.White, Location = new Point(20, 10), AutoSize = true });
        head.Controls.Add(new Label { Text = "Neuroradiologisches Organisations- und Ressourcen-System · Klinik für Neuroradiologie, Klinikum St. Georg Leipzig", ForeColor = Color.FromArgb(200, 220, 245), Location = new Point(22, 50), AutoSize = true });
        Controls.Add(head);
        int y = 92;
        Label L(string t, bool bold = false) { var l = new Label { Text = t, Location = new Point(22, y), AutoSize = true, MaximumSize = new Size(540, 0), Font = bold ? new Font(Font, FontStyle.Bold) : Font }; Controls.Add(l); y += l.PreferredHeight + 6; return l; }
        L(ex is { } e ? $"Vorhandene Installation gefunden (Version {e.version}). Es werden ausschließlich die Programmdateien aktualisiert – Datenbank, Sicherungen, Geräteidentität, Zertifikat und Synchronisationshistorie im Ordner „Data“ bleiben unverändert." :
            "Benutzerinstallation ohne Administratorrechte. Es wird kein Dienst und kein Hintergrundprozess eingerichtet; NEOS kommuniziert nur, solange es geöffnet ist.");
        y += 4;
        L("Installationsordner", true);
        _dir.Location = new Point(22, y);
        var browse = new Button { Text = "Durchsuchen …", Location = new Point(452, y - 2), Width = 106, Height = 28 };
        browse.Click += (_, _) => { using var d = new FolderBrowserDialog { SelectedPath = _dir.Text, UseDescriptionForTitle = true, Description = "Installationsordner für NEOS" }; if (d.ShowDialog(this) == DialogResult.OK) _dir.Text = Path.Combine(d.SelectedPath, d.SelectedPath.EndsWith("NEOS", StringComparison.OrdinalIgnoreCase) ? "" : "NEOS"); };
        Controls.Add(_dir); Controls.Add(browse); y += 38;
        foreach (var c in new[] { _desktop, _start, _launch }) { c.Location = new Point(22, y); Controls.Add(c); y += 28; }
        y += 4;
        L("Bis zur Sicherheitsprüfung und schriftlichen Freigabe durch die Klinik-IT ausschließlich mit fiktiven Patientendaten verwenden. Für den Peer-Betrieb muss der eingehende TCP-Port (Standard 47120) von der Klinik-IT freigegeben werden.").ForeColor = Color.FromArgb(176, 96, 0);
        _bar.Location = new Point(22, 340); _status.Location = new Point(22, 362);
        Controls.Add(_bar); Controls.Add(_status);
        _ok.Location = new Point(312, 388); _cancel.Location = new Point(452, 388);
        _ok.BackColor = Color.FromArgb(31, 95, 168); _ok.ForeColor = Color.White; _ok.FlatStyle = FlatStyle.Flat;
        if (ex != null) _ok.Text = "Aktualisieren";
        Controls.Add(_ok); Controls.Add(_cancel);
        AcceptButton = _ok; CancelButton = _cancel;
        _cancel.Click += (_, _) => Close();
        _ok.Click += async (_, _) => await Run();
    }

    async Task Run()
    {
        var dir = _dir.Text.Trim();
        if (dir.Length == 0) return;
        _ok.Enabled = _cancel.Enabled = false;
        var prog = new Progress<(int pct, string text)>(p => { _bar.Value = Math.Clamp(p.pct, 0, 100); _status.Text = p.text; });
        try
        {
            bool desk = _desktop.Checked, start = _start.Checked;
            await Task.Run(() => Installer.Install(dir, desk, start, prog));
            _status.Text = "Installation abgeschlossen.";
            if (_launch.Checked) Process.Start(new ProcessStartInfo(Path.Combine(dir, "NEOS.exe")) { WorkingDirectory = dir, UseShellExecute = true });
            MessageBox.Show(this, $"NEOS {Program.Version} wurde installiert in\n{dir}", "NEOS", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Installation nicht möglich", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _ok.Enabled = _cancel.Enabled = true; _bar.Value = 0; _status.Text = "";
        }
    }
}
