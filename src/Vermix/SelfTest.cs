using System.IO;
using System.Text;
using System.Xml.Linq;

namespace Vermix;

// --selftest: checks the sandbox config and the drop-folder copying. Exit code 0 = pass; details in %TEMP%\vermix-selftest.log.
static class SelfTest
{
    public static int Run()
    {
        var log = new StringBuilder();
        int failures = 0;
        void Check(bool ok, string what) { log.AppendLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }

        try
        {
            var none = new List<PlannedStep>();
            var safe = XElement.Parse(Sandbox.BuildConfig(new Settings(), @"C:\drop", @"C:\tools", none, null));
            Check(safe.Element("Networking")?.Value == "Disable", "internet is off by default");
            Check(safe.Element("ClipboardRedirection")?.Value == "Default", "clipboard is on by default");
            Check(safe.Element("MemoryInMB")?.Value == "4096", "memory defaults to 4 GB");
            Check(safe.Descendants("ReadOnly").All(r => r.Value == "true") && safe.Descendants("ReadOnly").Count() == 2, "drop and tools folders are read-only");
            Check(safe.Descendants("HostFolder").Select(h => h.Value).SequenceEqual(new[] { @"C:\drop", @"C:\tools" }), "drop and tools folders are mapped");
            Check(safe.Element("LogonCommand") == null, "nothing to do means no logon command");

            static string Script(XElement cfg) => Encoding.Unicode.GetString(Convert.FromBase64String((cfg.Element("LogonCommand")?.Element("Command")?.Value ?? "x").Split(' ').Last()));
            var user = XElement.Parse(Sandbox.BuildConfig(new Settings { Internet = true, Clipboard = false, StandardUser = true, MemoryGb = 8 }, @"C:\drop", @"C:\tools", new List<PlannedStep> { new("setup.exe", -1, false) }, "PW123a!"));
            Check(user.Element("Networking")?.Value == "Default", "internet can be turned on");
            Check(user.Element("ClipboardRedirection")?.Value == "Disable", "clipboard can be turned off");
            Check(user.Element("MemoryInMB")?.Value == "8192", "memory can be changed");
            var script = Script(user);
            Check(script.Contains("'PW123a!'") && script.Contains("net user Tester"), "standard-user script carries the password");
            Check(script.Contains("'setup.exe'") && script.Contains("@cred"), "start-up steps run as Tester in standard-user mode");

            var admin = Script(XElement.Parse(Sandbox.BuildConfig(new Settings(), @"C:\drop", @"C:\tools", new List<PlannedStep> { new("it's.ps1", -1, false), new("a.msi", 0, true) }, null)));
            Check(!admin.Contains("Tester") && admin.Contains("'it''s.ps1'") && admin.Contains("File = 'a.msi'; After = 0; Tree = $true"), "steps work in admin mode with quotes escaped");
            // The script must be valid PowerShell; parse it without running it.
            Check(ParseErrors(script) == 0 && ParseErrors(admin) == 0, "logon scripts are valid PowerShell");

            var groups = new List<RunGroup>
            {
                new() { Name = "off", Enabled = false, Steps = { new() { File = "x.exe" } } },
                new() { Name = "g", Steps = { new() { File = "gone.exe" }, new() { File = "setup.exe" }, new() { File = "site.url", After = "setup.exe", AfterTree = true }, new() { File = "after-gone.bat", After = "gone.exe" } } },
            };
            var plan = Sandbox.Plan(groups, f => f != "gone.exe");
            Check(plan.SequenceEqual(new PlannedStep[] { new("setup.exe", -1, false), new("site.url", 0, true), new("after-gone.bat", -1, false) }),
                "plan skips switched-off groups and missing files, keeps links");
            Check(Sequencing(), "steps start in order: right away together, after a step closes, after a step and everything it starts close");

            var s = new Settings();
            s.Apply(s.Presets.First(p => p.Name == "Malware test"));
            Check(!s.Internet && !s.Clipboard, "Malware test preset turns off internet and clipboard");

            var tmp = Path.Combine(Path.GetTempPath(), "vermix-selftest-" + Guid.NewGuid().ToString("N"));
            var drop = Path.Combine(tmp, "drop");
            Directory.CreateDirectory(Path.Combine(tmp, "src", "sub"));
            File.WriteAllText(Path.Combine(tmp, "a.txt"), "a");
            File.WriteAllText(Path.Combine(tmp, "src", "sub", "b.txt"), "b");
            var errors = Sandbox.AddToDrop(new[] { Path.Combine(tmp, "a.txt"), Path.Combine(tmp, "src"), tmp, drop, @"C:\" }, drop);
            Check(File.ReadAllText(Path.Combine(drop, "a.txt")) == "a", "file is copied");
            Check(File.ReadAllText(Path.Combine(drop, "src", "sub", "b.txt")) == "b", "folder is copied with subfolders");
            Check(errors.Count == 3, "drive, drop folder and its parent are refused");
            Directory.Delete(tmp, true);
        }
        catch (Exception ex) { Check(false, "crashed: " + ex); }

        File.WriteAllText(Path.Combine(Path.GetTempPath(), "vermix-selftest.log"), log.ToString());
        return failures == 0 ? 0 : 1;
    }

    // Runs the real start-up script on this PC with hidden batch files that write to order.txt.
    static bool Sequencing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vermix-seq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        void Bat(string name, string body) => File.WriteAllText(Path.Combine(dir, name), "@echo off\r\n" + body + "\r\n");
        const string wait = "ping -n 3 127.0.0.1 >nul";
        Bat("a.bat", $"{wait}\r\necho A>>\"%~dp0order.txt\"");
        Bat("b.bat", "echo B>>\"%~dp0order.txt\"");
        Bat("c.bat", "echo C>>\"%~dp0order.txt\"");
        // t.bat quits at once but leaves a child running; u waits for both.
        Bat("t.bat", $"start /b cmd /c \"{wait} & echo T>>\"%~dp0order.txt\"\"");
        Bat("u.bat", "echo U>>\"%~dp0order.txt\"");
        var steps = new List<PlannedStep> { new("b.bat", 1, false), new("a.bat", -1, false), new("c.bat", -1, false), new("t.bat", -1, false), new("u.bat", 3, true) };
        var script = Sandbox.LogonScript(null, steps)!
            .Replace("$d = \"$env:USERPROFILE\\Desktop\\Vermix Drop\"", $"$d = '{dir}'")
            .Replace("$log = 'C:\\Users\\Public\\Vermix start-up log.txt'", $"$log = '{dir}\\log.txt'")
            .Replace("$ws = 'Normal'", "$ws = 'Hidden'");
        var file = Path.Combine(dir, "run.ps1");
        File.WriteAllText(file, script);
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -File \"{file}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        bool ended = p.WaitForExit(30000);
        var order = File.Exists(Path.Combine(dir, "order.txt")) ? File.ReadAllLines(Path.Combine(dir, "order.txt")).Select(l => l.Trim()).ToList() : new();
        int I(string x) => order.IndexOf(x);
        bool ok = ended && order.Count == 5 && I("C") < I("A") && I("A") < I("B") && I("T") < I("U") && I("C") >= 0 && I("T") >= 0;
        if (!ok) File.Copy(Path.Combine(dir, "log.txt"), Path.Combine(Path.GetTempPath(), "vermix-seq-log.txt"), true);
        try { Directory.Delete(dir, true); } catch { }
        return ok;
    }

    // Asks Windows PowerShell's parser (no execution) how many syntax errors the script has.
    static int ParseErrors(string script)
    {
        var file = Path.Combine(Path.GetTempPath(), "vermix-parse.ps1");
        File.WriteAllText(file, script);
        var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe",
            $"-NoProfile -Command \"$e=$null; [void][System.Management.Automation.Language.Parser]::ParseFile('{file}',[ref]$null,[ref]$e); exit $e.Count\"")
        { CreateNoWindow = true, UseShellExecute = false };
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit();
        File.Delete(file);
        return p.ExitCode;
    }

    public static void Snapshot(System.Windows.FrameworkElement w, string png)
    {
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(w);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = File.Create(png);
        enc.Save(f);
    }
}
