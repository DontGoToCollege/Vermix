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
            var safe = XElement.Parse(Sandbox.BuildConfig(new Settings(), @"C:\drop", null));
            Check(safe.Element("Networking")?.Value == "Disable", "internet is off by default");
            Check(safe.Element("ClipboardRedirection")?.Value == "Default", "clipboard is on by default");
            Check(safe.Descendants("ReadOnly").Single().Value == "true", "drop folder is read-only");
            Check(safe.Descendants("HostFolder").Single().Value == @"C:\drop", "drop folder is mapped");
            Check(safe.Element("LogonCommand") == null, "admin mode has no logon command");

            var user = XElement.Parse(Sandbox.BuildConfig(new Settings { Internet = true, Clipboard = false, StandardUser = true }, @"C:\drop", "PW123a!"));
            Check(user.Element("Networking")?.Value == "Default", "internet can be turned on");
            Check(user.Element("ClipboardRedirection")?.Value == "Disable", "clipboard can be turned off");
            var cmd = user.Element("LogonCommand")?.Element("Command")?.Value ?? "";
            var script = Encoding.Unicode.GetString(Convert.FromBase64String(cmd.Split(' ').Last()));
            Check(script.Contains("'PW123a!'") && script.Contains("net user Tester"), "standard-user script carries the password");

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
