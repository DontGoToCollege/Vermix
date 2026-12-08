using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Vermix;

public class Preset
{
    public string Name { get; set; } = "";
    public bool Internet { get; set; }
    public bool Clipboard { get; set; } = true;
    public bool StandardUser { get; set; }
    public int MemoryGb { get; set; } = 4;
}

public class RunStep
{
    public string File { get; set; } = "";
    // Another file in the same group this one waits for; null starts it right away.
    public string? After { get; set; }
    // Wait for that file's process and everything it starts (installers that hand off to another installer).
    public bool AfterTree { get; set; }
}

public class RunGroup
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public List<RunStep> Steps { get; set; } = new();
}

/// <summary>One step as the sandbox script sees it: After is the index of the step it waits for, or -1.</summary>
public record PlannedStep(string File, int After, bool Tree);

public class Settings
{
    public bool Internet { get; set; }
    public bool Clipboard { get; set; } = true;
    public bool StandardUser { get; set; }
    public int MemoryGb { get; set; } = 4;
    public bool SetupPendingRestart { get; set; }
    public bool ContextMenu { get; set; }
    public List<RunGroup> Groups { get; set; } = new();
    // 1.1.0's ticked files; moved into a group on load.
    public List<string> AutoRun { get; set; } = new();
    public List<Preset> Presets { get; set; } = new()
    {
        new() { Name = "Malware test", Internet = false, Clipboard = false },
        new() { Name = "Install test", Internet = true, Clipboard = true },
    };

    public void Apply(Preset p) { Internet = p.Internet; Clipboard = p.Clipboard; StandardUser = p.StandardUser; MemoryGb = p.MemoryGb; }
    public Preset ToPreset(string name) => new() { Name = name, Internet = Internet, Clipboard = Clipboard, StandardUser = StandardUser, MemoryGb = MemoryGb };

    static string FilePath => Path.Combine(Sandbox.DataDir, "settings.json");

    public static Settings Load()
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
        if (s.AutoRun.Count > 0)
        {
            s.Groups.Add(new RunGroup { Name = "Run at start", Steps = s.AutoRun.Select(n => new RunStep { File = n }).ToList() });
            s.AutoRun.Clear();
        }
        return s;
    }

    public void Save()
    {
        Directory.CreateDirectory(Sandbox.DataDir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }
}

// Runs on Windows' Hyper-V sandbox engine: a separate kernel booted from the host's own (read-only) system files, wiped on close.
public static class Sandbox
{
    public static readonly string Version = typeof(Sandbox).Assembly.GetName().Version!.ToString(3);
    public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vermix");
    // The folders' names are what they're called on the sandbox desktop.
    public static string DropDir => Path.Combine(DataDir, "Vermix Drop");
    public static string ToolsDir => Path.Combine(DataDir, "Vermix Tools");
    static string ConfigPath => Path.Combine(DataDir, "vermix.wsb");
    static string EnginePath => Path.Combine(Environment.SystemDirectory, "WindowsSandbox.exe");
    // Window and engine process names across Windows 10 and 11.
    static readonly string[] ProcessNames = { "WindowsSandboxClient", "WindowsSandbox", "WindowsSandboxRemoteSession" };

    public static bool Installed => File.Exists(EnginePath);
    public static bool Running => ProcessNames.Any(n => Process.GetProcessesByName(n).Length > 0);
    // The engine takes a few seconds to show its window after a launch.
    public static bool Starting => !Running && File.Exists(ConfigPath) && (DateTime.Now - File.GetLastWriteTime(ConfigPath)).TotalSeconds < 20;

    /// <summary>Memory choices in GB, leaving the PC at least 2 GB.</summary>
    public static int[] MemoryChoices()
    {
        long hostGb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 30;
        var fit = new[] { 2, 4, 6, 8, 12, 16, 24, 32, 48, 64 }.Where(g => g <= hostGb - 2).ToArray();
        return fit.Length > 0 ? fit : new[] { 2 };
    }

    /// <summary>Turns the engine on (one UAC prompt). Returns null on success, or what went wrong.</summary>
    public static string? Install()
    {
        var psi = new ProcessStartInfo("powershell.exe",
            "-NoProfile -ExecutionPolicy Bypass -Command \"Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All -NoRestart -ErrorAction Stop | Out-Null\"")
        { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        try
        {
            using var p = Process.Start(psi)!;
            p.WaitForExit();
            return p.ExitCode == 0 ? null
                : $"Windows couldn't turn on the sandbox engine (code {p.ExitCode}). It needs Windows 10 or 11 Pro, Enterprise or Education with virtualization turned on in the BIOS.";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "Setup was cancelled."; }
    }

    /// <param name="openFile">A file to open this time only (from right-click Open in Vermix).</param>
    public static void Launch(Settings s, string? openFile = null)
    {
        Directory.CreateDirectory(DropDir);
        Directory.CreateDirectory(ToolsDir);
        var steps = Plan(s.Groups, n => File.Exists(Path.Combine(DropDir, n)));
        if (openFile != null) steps.Add(new PlannedStep(openFile, -1, false));
        File.WriteAllText(ConfigPath, BuildConfig(s, DropDir, ToolsDir, steps, s.StandardUser ? NewPassword() : null));
        Process.Start(new ProcessStartInfo(ConfigPath) { UseShellExecute = true });
    }

    /// <summary>Flattens the switched-on groups into one list. Files no longer in the drop folder are left out,
    /// and anything waiting for one of them starts right away instead.</summary>
    public static List<PlannedStep> Plan(IEnumerable<RunGroup> groups, Func<string, bool> exists)
    {
        var plan = new List<PlannedStep>();
        foreach (var g in groups.Where(g => g.Enabled))
        {
            var steps = g.Steps.Where(st => exists(st.File)).ToList();
            int first = plan.Count;
            foreach (var st in steps)
            {
                int after = st.After == null ? -1 : steps.FindIndex(o => o.File.Equals(st.After, StringComparison.OrdinalIgnoreCase));
                plan.Add(new PlannedStep(st.File, after < 0 ? -1 : first + after, st.AfterTree));
            }
        }
        return plan;
    }

    // Programs Vermix can tell have finished. Anything else is opened with its app, and what waits for it starts right after.
    public static bool CanWaitFor(string file) =>
        new[] { ".exe", ".msi", ".ps1", ".bat", ".cmd" }.Contains(Path.GetExtension(file).ToLowerInvariant());

    // Asks the sandbox window to close; it shows its own "are you sure" before wiping.
    public static void Close()
    {
        foreach (var p in Process.GetProcessesByName("WindowsSandboxClient").Concat(Process.GetProcessesByName("WindowsSandboxRemoteSession")))
            p.CloseMainWindow();
    }

    public static string BuildConfig(Settings s, string dropDir, string toolsDir, List<PlannedStep> steps, string? password)
    {
        // Read-only: nothing inside the sandbox can write back to the PC.
        static XElement Map(string dir) => new("MappedFolder", new XElement("HostFolder", dir), new XElement("ReadOnly", "true"));
        var cfg = new XElement("Configuration",
            new XElement("Networking", s.Internet ? "Default" : "Disable"),
            new XElement("ClipboardRedirection", s.Clipboard ? "Default" : "Disable"),
            new XElement("AudioInput", "Disable"),
            new XElement("VideoInput", "Disable"),
            new XElement("PrinterRedirection", "Disable"),
            new XElement("MemoryInMB", s.MemoryGb * 1024),
            new XElement("MappedFolders", Map(dropDir), Map(toolsDir)));
        var script = LogonScript(password, steps);
        if (script != null)
            cfg.Add(new XElement("LogonCommand", new XElement("Command",
                "powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand "
                + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)))));
        return cfg.ToString();
    }

    /// <summary>The script run inside the sandbox (as its admin) when it starts, or null if there's nothing to do.</summary>
    /// <param name="password">Set for standard-user mode: makes the user "Tester", and the steps run as Tester.</param>
    public static string? LogonScript(string? password, List<PlannedStep> steps)
    {
        if (password == null && steps.Count == 0) return null;
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var sb = new StringBuilder("""
            $d = "$env:USERPROFILE\Desktop\Vermix Drop"
            $log = 'C:\Users\Public\Vermix start-up log.txt'
            $ws = 'Normal'
            $cred = @{}

            """);
        if (password != null)
            // shortcut: Tester gets a copy of the drop folder taken at logon (it can't read the admin's desktop), so files added later need a relaunch.
            sb.Append($$"""
                $p = {{Q(password)}}
                net user Tester $p /add /y | Out-Null
                Copy-Item $d 'C:\Users\Public\Vermix Drop' -Recurse -Force -ErrorAction SilentlyContinue
                $d = 'C:\Users\Public\Vermix Drop'
                New-Item -ItemType Directory -Force $d | Out-Null
                $cred = @{ Credential = New-Object System.Management.Automation.PSCredential('Tester', (ConvertTo-SecureString $p -AsPlainText -Force)) }
                Start-Process cmd.exe -WorkingDirectory $d @cred -ArgumentList '/k title Vermix - standard user (Tester) & echo You are Tester, a standard user without admin rights. & echo Anything you start from this window runs as Tester. Your dropped files are in this folder.'

                """);
        if (steps.Count == 0) return sb.ToString();
        sb.Append("$steps = @(\n");
        static string B(bool b) => b ? "$true" : "$false";
        for (int i = 0; i < steps.Count; i++)
        {
            var st = steps[i];
            // Track: something waits for this step and everything it starts, so follow its child processes.
            bool track = steps.Any(o => o.After == i && o.Tree);
            sb.Append($"  @{{ File = {Q(st.File)}; After = {st.After}; Tree = {B(st.Tree)}; Track = {B(track)}; Done = $false; AllDone = $false; Failed = $false; Proc = $null; Pids = @{{}} }}\n");
        }
        sb.Append(")\n");
        // Starts every step whose step-before has finished, checking once a second, until nothing is left running.
        sb.Append("""
            function Log($m) { Add-Content $log "$(Get-Date -Format HH:mm:ss) $m" }
            function Start-Step($s) {
                $f = Join-Path $d $s.File
                switch -regex ([IO.Path]::GetExtension($f)) {
                    '^\.exe$' { $exe = $f; $a = $null; break }
                    '^\.msi$' { $exe = 'msiexec.exe'; $a = @('/i', "`"$f`""); break }
                    '^\.ps1$' { $exe = 'powershell.exe'; $a = @('-ExecutionPolicy', 'Bypass', '-File', "`"$f`""); break }
                    '^\.(bat|cmd)$' { $exe = 'cmd.exe'; $a = @('/c', "`"$f`""); break }
                    default { $exe = 'cmd.exe'; $a = @('/c', 'start', '""', "`"$f`"") }
                }
                $o = @{ FilePath = $exe; WorkingDirectory = $d; PassThru = $true; WindowStyle = $ws }
                if ($a) { $o.ArgumentList = $a }
                $s.Proc = Start-Process @o @cred
                $s.Pids[$s.Proc.Id] = 1
                Log "started $($s.File)"
            }
            function Test-TreeFinished($s) {
                # Collects the step's child processes each check, so children outliving their parent are still followed.
                # shortcut: a grandchild whose parent started and quit between two checks is missed; fine for installers, which wait on their helpers.
                $all = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId)
                do {
                    $n = $s.Pids.Count
                    foreach ($x in $all) { if ($s.Pids.ContainsKey([int]$x.ParentProcessId)) { $s.Pids[[int]$x.ProcessId] = 1 } }
                } while ($s.Pids.Count -ne $n)
                return -not ($all | Where-Object { $s.Pids.ContainsKey([int]$_.ProcessId) })
            }
            while ($true) {
                $busy = $false
                foreach ($s in $steps) {
                    if ($s.AllDone) { continue }
                    if ($s.Proc) {
                        $busy = $true
                        if (-not $s.Done -and $s.Proc.HasExited) { $s.Done = $true; Log "finished $($s.File)" }
                        if (-not $s.Track) { $s.AllDone = $s.Done }
                        elseif (Test-TreeFinished $s) { $s.AllDone = $true; Log "finished $($s.File) and everything it started" }
                        continue
                    }
                    $before = if ($s.After -ge 0) { $steps[$s.After] } else { $null }
                    if ($before -and $before.Failed) { $s.Done = $s.AllDone = $s.Failed = $true; Log "skipped $($s.File) because $($before.File) didn't start"; continue }
                    if ($before -and -not ($(if ($s.Tree) { $before.AllDone } else { $before.Done }))) { continue }
                    try { Start-Step $s; $busy = $true } catch { $s.Done = $s.AllDone = $s.Failed = $true; Log "couldn't start $($s.File): $_" }
                }
                if (-not $busy) { break }
                Start-Sleep -Seconds 1
            }

            """);
        return sb.ToString();
    }

    // Only for a throwaway user inside a VM that's wiped on close.
    static string NewPassword() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)) + "a!";

    /// <summary>Copies files and folders into the drop folder. Returns the ones that failed.</summary>
    public static List<string> AddToDrop(IEnumerable<string> paths, string? dropDir = null)
    {
        dropDir ??= DropDir;
        Directory.CreateDirectory(dropDir);
        var errors = new List<string>();
        foreach (var src in paths)
        {
            var name = Path.GetFileName(src.TrimEnd('\\'));
            try
            {
                string full = Path.GetFullPath(src).TrimEnd('\\') + "\\", drop = Path.GetFullPath(dropDir).TrimEnd('\\') + "\\";
                // Inside the drop folder, or holding it, would copy into itself forever.
                if (name == "" || full.StartsWith(drop, StringComparison.OrdinalIgnoreCase) || drop.StartsWith(full, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("can't add a whole drive, the drop folder or a folder that holds it");
                var dest = Path.Combine(dropDir, name);
                if (Directory.Exists(src)) CopyDir(src, dest); else File.Copy(src, dest, true);
            }
            catch (Exception ex) { errors.Add($"{src}: {ex.Message}"); }
        }
        return errors;
    }

    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    public static void RemoveFromDrop(string name)
    {
        var path = Path.Combine(DropDir, name);
        if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path);
    }

    const string MenuKey = @"Software\Classes\*\shell\Vermix";

    /// <summary>Adds or removes "Open in Vermix" on every file's right-click menu (this user only, no admin needed).</summary>
    public static void SetContextMenu(bool on)
    {
        if (!on) { Registry.CurrentUser.DeleteSubKeyTree(MenuKey, false); return; }
        var exe = Environment.ProcessPath!;
        using var key = Registry.CurrentUser.CreateSubKey(MenuKey);
        key.SetValue("", "Open in Vermix");
        key.SetValue("Icon", $"\"{exe}\"");
        using var cmd = key.CreateSubKey("command");
        // Refreshed on every start, so it follows the portable exe if it's moved.
        cmd.SetValue("", $"\"{exe}\" --open \"%1\"");
    }

    /// <summary>Right-click "Open in Vermix": copies the file in and starts a fresh sandbox that opens it. Returns a message to show, or null.</summary>
    public static string? OpenFile(string path)
    {
        if (!Installed) return "Vermix isn't set up yet. Open Vermix and click Set up Vermix first.";
        var errors = AddToDrop(new[] { path });
        if (errors.Count > 0) return "Couldn't add the file: " + errors[0];
        // Explorer starts one Vermix per selected file; only the first starts the sandbox.
        using var gate = new Mutex(false, @"Local\Vermix.Open");
        gate.WaitOne();
        try
        {
            if (Running || Starting)
                return "A sandbox is already running, so the file was added to its Vermix Drop folder instead of opened. Only one sandbox can run at a time.";
            var name = Path.GetFileName(path.TrimEnd('\\'));
            Launch(Settings.Load(), File.Exists(path) ? name : null);
            return null;
        }
        finally { gate.ReleaseMutex(); }
    }
}
