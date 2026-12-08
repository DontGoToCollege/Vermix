using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Vermix;

public partial class MainWindow : Window
{
    readonly Settings settings = Settings.Load();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    DateTime launchedAt = DateTime.MinValue;
    bool settingUp, copying;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"Vermix {Sandbox.Version}";
        InternetBox.IsChecked = settings.Internet;
        ClipboardBox.IsChecked = settings.Clipboard;
        StandardUserBox.IsChecked = settings.StandardUser;
        if (Sandbox.Installed && settings.SetupPendingRestart) { settings.SetupPendingRestart = false; settings.Save(); }
        timer.Tick += (_, _) => RefreshState();
        timer.Start();
        RefreshState();
        RefreshFiles();
    }

    void RefreshState()
    {
        bool installed = Sandbox.Installed, running = installed && Sandbox.Running;
        // The engine takes a few seconds to show its window; don't let a second click start another.
        bool starting = !running && (DateTime.Now - launchedAt).TotalSeconds < 20;
        SetupPanel.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        if (!installed && !settingUp)
        {
            SetupText.Text = settings.SetupPendingRestart
                ? "Setup is done. Restart your PC once to finish."
                : "Vermix needs Windows' built-in sandbox engine turned on. It takes a minute and one restart.";
            SetupButton.Content = settings.SetupPendingRestart ? "Restart now" : "Set up Vermix";
        }
        SetupButton.IsEnabled = !settingUp;
        Status.Text = copying ? "Copying files..."
            : !installed ? "Not set up yet."
            : running ? "Sandbox is running. Closing it wipes everything inside."
            : starting ? "Starting the sandbox..."
            : "Ready. Every start is a fresh, clean Windows that's wiped when you close it.";
        LaunchButton.IsEnabled = installed && !running && !starting;
        CloseButton.IsEnabled = running;
    }

    void RefreshFiles()
    {
        Files.Items.Clear();
        if (Directory.Exists(Sandbox.DropDir))
            foreach (var p in Directory.EnumerateFileSystemEntries(Sandbox.DropDir).Order(StringComparer.OrdinalIgnoreCase))
                Files.Items.Add(Path.GetFileName(p));
        EmptyHint.Visibility = Files.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return; // the constructor setting the boxes isn't a change
        settings.Internet = InternetBox.IsChecked == true;
        settings.Clipboard = ClipboardBox.IsChecked == true;
        settings.StandardUser = StandardUserBox.IsChecked == true;
        settings.Save();
    }

    async void OnSetup(object sender, RoutedEventArgs e)
    {
        if (settings.SetupPendingRestart)
        {
            if (MessageBox.Show(this, "Restart your PC now? Save your work in other apps first.", "Vermix",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true });
            return;
        }
        settingUp = true;
        SetupText.Text = "Turning on the sandbox engine. Windows will ask for permission...";
        SetupButton.Content = "Setting up...";
        RefreshState();
        var error = await Task.Run(Sandbox.Install);
        settingUp = false;
        if (error == null) { settings.SetupPendingRestart = true; settings.Save(); }
        else MessageBox.Show(this, error, "Vermix", MessageBoxButton.OK, MessageBoxImage.Warning);
        RefreshState();
    }

    void OnLaunch(object sender, RoutedEventArgs e)
    {
        try { Sandbox.Launch(settings); launchedAt = DateTime.Now; }
        catch (Exception ex) { MessageBox.Show(this, "Couldn't start the sandbox: " + ex.Message, "Vermix", MessageBoxButton.OK, MessageBoxImage.Warning); }
        RefreshState();
    }

    void OnClose(object sender, RoutedEventArgs e) => Sandbox.Close();

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) await AddAsync(paths);
    }

    async void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = "Add files to the sandbox" };
        if (dialog.ShowDialog(this) == true) await AddAsync(dialog.FileNames);
    }

    async Task AddAsync(string[] paths)
    {
        copying = true;
        RefreshState();
        var errors = await Task.Run(() => Sandbox.AddToDrop(paths));
        copying = false;
        RefreshFiles();
        RefreshState();
        if (errors.Count > 0)
            MessageBox.Show(this, "Some items couldn't be added:\n\n" + string.Join("\n", errors), "Vermix", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Sandbox.DropDir);
        Process.Start(new ProcessStartInfo(Sandbox.DropDir) { UseShellExecute = true });
    }

    void OnRemove(object sender, RoutedEventArgs e) => Remove(Files.SelectedItems.Cast<string>().ToList());

    void OnClear(object sender, RoutedEventArgs e)
    {
        if (Files.Items.Count == 0) return;
        if (MessageBox.Show(this, "Remove everything from the drop folder? Your original files aren't touched.", "Vermix",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            Remove(Files.Items.Cast<string>().ToList());
    }

    void Remove(List<string> names)
    {
        var errors = new List<string>();
        foreach (var n in names)
            try { Sandbox.RemoveFromDrop(n); } catch (Exception ex) { errors.Add($"{n}: {ex.Message}"); }
        RefreshFiles();
        if (errors.Count > 0)
            MessageBox.Show(this, "Some items couldn't be removed:\n\n" + string.Join("\n", errors), "Vermix", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
