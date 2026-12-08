using System.Windows;

namespace Vermix;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--selftest")) { Shutdown(SelfTest.Run()); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--open")
        {
            string? message;
            try { message = Sandbox.OpenFile(e.Args[1]); }
            catch (Exception ex) { message = "Couldn't start the sandbox: " + ex.Message; }
            if (message != null) MessageBox.Show(message, "Vermix", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }
        // --smoke <png> (or --smoke-groups <png> for the Run at start window): opens off-screen without taking focus, renders itself to a picture and exits.
        Window w = e.Args.FirstOrDefault() == "--smoke-groups" ? new GroupsWindow(Settings.Load()) : new MainWindow();
        if (e.Args.Length == 2 && e.Args[0].StartsWith("--smoke"))
        {
            w.ShowActivated = false;
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = w.Top = -20000;
            w.ContentRendered += (_, _) => { SelfTest.Snapshot(w, e.Args[1]); Shutdown(0); };
        }
        w.Show();
    }
}
