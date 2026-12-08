using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Vermix;

public class Settings
{
    public bool Internet { get; set; }
    public bool Clipboard { get; set; } = true;
    public bool StandardUser { get; set; }
    public bool SetupPendingRestart { get; set; }

    static string FilePath => Path.Combine(Sandbox.DataDir, "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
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
    // The folder's name is what it's called on the sandbox desktop.
    public static string DropDir => Path.Combine(DataDir, "Vermix Drop");
    static string EnginePath => Path.Combine(Environment.SystemDirectory, "WindowsSandbox.exe");
    // Window and engine process names across Windows 10 and 11.
    static readonly string[] ProcessNames = { "WindowsSandboxClient", "WindowsSandbox", "WindowsSandboxRemoteSession" };

    public static bool Installed => File.Exists(EnginePath);
    public static bool Running => ProcessNames.Any(n => Process.GetProcessesByName(n).Length > 0);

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

    public static void Launch(Settings s)
    {
        Directory.CreateDirectory(DropDir);
        var path = Path.Combine(DataDir, "vermix.wsb");
        File.WriteAllText(path, BuildConfig(s, DropDir, s.StandardUser ? NewPassword() : null));
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    // Asks the sandbox window to close; it shows its own "are you sure" before wiping.
    public static void Close()
    {
        foreach (var p in Process.GetProcessesByName("WindowsSandboxClient").Concat(Process.GetProcessesByName("WindowsSandboxRemoteSession")))
            p.CloseMainWindow();
    }

    public static string BuildConfig(Settings s, string dropDir, string? password)
    {
        var cfg = new XElement("Configuration",
            new XElement("Networking", s.Internet ? "Default" : "Disable"),
            new XElement("ClipboardRedirection", s.Clipboard ? "Default" : "Disable"),
            new XElement("AudioInput", "Disable"),
            new XElement("VideoInput", "Disable"),
            new XElement("PrinterRedirection", "Disable"),
            // Read-only: nothing inside the sandbox can write back to the PC.
            new XElement("MappedFolders", new XElement("MappedFolder",
                new XElement("HostFolder", dropDir),
                new XElement("ReadOnly", "true"))));
        if (password != null)
            cfg.Add(new XElement("LogonCommand", new XElement("Command",
                "powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand "
                + Convert.ToBase64String(Encoding.Unicode.GetBytes(StandardUserScript(password))))));
        return cfg.ToString();
    }

    // Runs inside the sandbox as its admin: makes a standard user "Tester" and opens a command prompt as them.
    // shortcut: Tester gets a copy of the drop folder taken at logon (it can't read the admin's desktop), so files added later need a relaunch.
    public static string StandardUserScript(string password) => $$"""
        $p = '{{password}}'
        net user Tester $p /add /y | Out-Null
        $d = 'C:\Users\Public\Vermix Drop'
        Copy-Item "$env:USERPROFILE\Desktop\Vermix Drop" $d -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force $d | Out-Null
        $c = New-Object System.Management.Automation.PSCredential('Tester', (ConvertTo-SecureString $p -AsPlainText -Force))
        Start-Process cmd.exe -Credential $c -WorkingDirectory $d -ArgumentList '/k title Vermix - standard user (Tester) & echo You are Tester, a standard user without admin rights. & echo Anything you start from this window runs as Tester. Your dropped files are in this folder.'
        """;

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
}
