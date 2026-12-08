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
            var none = Array.Empty<string>();
            var safe = XElement.Parse(Sandbox.BuildConfig(new Settings(), @"C:\drop", @"C:\tools", none, null));
            Check(safe.Element("Networking")?.Value == "Disable", "internet is off by default");
            Check(safe.Element("ClipboardRedirection")?.Value == "Default", "clipboard is on by default");
            Check(safe.Element("MemoryInMB")?.Value == "4096", "memory defaults to 4 GB");
            Check(safe.Descendants("ReadOnly").All(r => r.Value == "true") && safe.Descendants("ReadOnly").Count() == 2, "drop and tools folders are read-only");
            Check(safe.Descendants("HostFolder").Select(h => h.Value).SequenceEqual(new[] { @"C:\drop", @"C:\tools" }), "drop and tools folders are mapped");
            Check(safe.Element("LogonCommand") == null, "nothing to do means no logon command");

            static string Script(XElement cfg) => Encoding.Unicode.GetString(Convert.FromBase64String((cfg.Element("LogonCommand")?.Element("Command")?.Value ?? "x").Split(' ').Last()));
            var user = XElement.Parse(Sandbox.BuildConfig(new Settings { Internet = true, Clipboard = false, StandardUser = true, MemoryGb = 8 }, @"C:\drop", @"C:\tools", new[] { "setup.exe" }, "PW123a!"));
            Check(user.Element("Networking")?.Value == "Default", "internet can be turned on");
            Check(user.Element("ClipboardRedirection")?.Value == "Disable", "clipboard can be turned off");
            Check(user.Element("MemoryInMB")?.Value == "8192", "memory can be changed");
            var script = Script(user);
            Check(script.Contains("'PW123a!'") && script.Contains("net user Tester"), "standard-user script carries the password");
            Check(script.Contains("'setup.exe'") && script.Contains("start \"\"") && script.Contains("@cred"), "auto-run runs as Tester in standard-user mode");

            var admin = Script(XElement.Parse(Sandbox.BuildConfig(new Settings(), @"C:\drop", @"C:\tools", new[] { "it's.ps1", "a.msi" }, null)));
            Check(!admin.Contains("Tester") && admin.Contains("'it''s.ps1'") && admin.Contains("powershell.exe") && admin.Contains("'a.msi'"), "auto-run works in admin mode with quotes escaped");
            // The script must be valid PowerShell; parse it without running it.
            Check(ParseErrors(script) == 0 && ParseErrors(admin) == 0, "logon scripts are valid PowerShell");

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
