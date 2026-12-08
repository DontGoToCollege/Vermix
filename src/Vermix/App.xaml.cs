using System.Windows;

namespace Vermix;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--selftest")) { Shutdown(SelfTest.Run()); return; }
        var w = new MainWindow();
        // --smoke <png>: opens off-screen without taking focus, renders itself to a picture and exits.
        if (e.Args.Length == 2 && e.Args[0] == "--smoke")
        {
            w.ShowActivated = false;
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = w.Top = -20000;
            w.ContentRendered += (_, _) => { SelfTest.Snapshot(w, e.Args[1]); Shutdown(0); };
        }
        w.Show();
    }
}
