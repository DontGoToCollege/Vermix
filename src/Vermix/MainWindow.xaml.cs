using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Vermix;

public class DropItem
{
    public string Name { get; init; } = "";
    public bool IsFile { get; init; }
    public string Group { get; init; } = "";
    public string Label => IsFile ? Name : Name + "  (folder)";
}

public partial class MainWindow : Window
{
    readonly Settings settings = Settings.Load();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly int[] memoryChoices = Sandbox.MemoryChoices();
    bool settingUp, copying, syncing;

    public MainWindow()
    {
        InitializeComponent();
        Title = $"Vermix {Sandbox.Version}";
        MemoryBox.ItemsSource = memoryChoices.Select(g => $"{g} GB").ToList();
        PresetBox.ItemsSource = settings.Presets;
        ShowOptions();
        ContextMenuBox.IsChecked = settings.ContextMenu;
        if (settings.ContextMenu) TrySetContextMenu(true); // keeps the menu pointing at this exe if it was moved
        if (Sandbox.Installed && settings.SetupPendingRestart) { settings.SetupPendingRestart = false; settings.Save(); }
        timer.Tick += (_, _) => RefreshState();
        timer.Start();
        RefreshState();
        RefreshFiles();
    }

    void ShowOptions()
    {
        syncing = true;
        InternetBox.IsChecked = settings.Internet;
        ClipboardBox.IsChecked = settings.Clipboard;
        StandardUserBox.IsChecked = settings.StandardUser;
        // The saved size, or the largest choice that fits this PC.
        MemoryBox.SelectedIndex = Math.Max(0, Array.FindLastIndex(memoryChoices, g => g <= settings.MemoryGb));
        syncing = false;
    }

    void RefreshState()
    {
        bool installed = Sandbox.Installed, running = installed && Sandbox.Running, starting = installed && Sandbox.Starting;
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
        var entries = Directory.Exists(Sandbox.DropDir)
            ? Directory.EnumerateFileSystemEntries(Sandbox.DropDir).Order(StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();
        var items = new List<DropItem>();
        // One row per file per group (a file can be in several), in group order; files in no group come last.
        foreach (var g in settings.Groups)
            foreach (var p in entries.Where(p => g.Steps.Any(st => st.File.Equals(Path.GetFileName(p), StringComparison.OrdinalIgnoreCase))))
                items.Add(new DropItem { Name = Path.GetFileName(p), IsFile = File.Exists(p), Group = g.Enabled ? g.Name : g.Name + " (off)" });
        foreach (var p in entries.Where(p => !items.Any(i => i.Name.Equals(Path.GetFileName(p), StringComparison.OrdinalIgnoreCase))))
            items.Add(new DropItem { Name = Path.GetFileName(p), IsFile = File.Exists(p), Group = "Not in a group" });
        var view = new ListCollectionView(items);
        if (settings.Groups.Count > 0) view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DropItem.Group)));
        Files.ItemsSource = view;
        EmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Collapsed group headers, kept while Vermix is open.
    readonly HashSet<string> collapsed = new();

    void OnGroupLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Expander { DataContext: CollectionViewGroup g } x) x.IsExpanded = !collapsed.Contains(g.Name.ToString()!);
    }

    void OnGroupToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander { DataContext: CollectionViewGroup g } x) return;
        if (x.IsExpanded) collapsed.Remove(g.Name.ToString()!); else collapsed.Add(g.Name.ToString()!);
    }

    void OnRunAtStart(object sender, RoutedEventArgs e)
    {
        new GroupsWindow(settings) { Owner = this }.ShowDialog();
        RefreshFiles();
    }

    void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (syncing || !IsLoaded) return; // setting the boxes from code isn't a change
        settings.Internet = InternetBox.IsChecked == true;
        settings.Clipboard = ClipboardBox.IsChecked == true;
        settings.StandardUser = StandardUserBox.IsChecked == true;
        if (MemoryBox.SelectedIndex >= 0) settings.MemoryGb = memoryChoices[MemoryBox.SelectedIndex];
        settings.Save();
    }

    void OnPresetPicked(object sender, SelectionChangedEventArgs e)
    {
        if (PresetBox.SelectedItem is not Preset p) return;
        settings.Apply(p);
        settings.Save();
        ShowOptions();
    }

    void OnSavePreset(object sender, RoutedEventArgs e)
    {
        var name = PresetBox.Text.Trim();
        if (name == "") { MessageBox.Show(this, "Type a name for the preset in the Preset box first.", "Vermix"); return; }
        settings.Presets.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var preset = settings.ToPreset(name);
        settings.Presets.Add(preset);
        settings.Save();
        ReloadPresets(preset);
    }

    void OnDeletePreset(object sender, RoutedEventArgs e)
    {
        var name = PresetBox.Text.Trim();
        if (settings.Presets.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) == 0) return;
        settings.Save();
        ReloadPresets(null);
    }

    void ReloadPresets(Preset? select)
    {
        PresetBox.ItemsSource = null;
        PresetBox.ItemsSource = settings.Presets;
        PresetBox.SelectedItem = select;
        if (select == null) PresetBox.Text = "";
    }

    void OnContextMenuChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        settings.ContextMenu = ContextMenuBox.IsChecked == true;
        settings.Save();
        TrySetContextMenu(settings.ContextMenu);
    }

    void TrySetContextMenu(bool on)
    {
        try { Sandbox.SetContextMenu(on); }
        catch (Exception ex) { MessageBox.Show(this, "Couldn't change the right-click menu: " + ex.Message, "Vermix", MessageBoxButton.OK, MessageBoxImage.Warning); }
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
        try { Sandbox.Launch(settings); }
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

    void OnOpenFolder(object sender, RoutedEventArgs e) => OpenDir(Sandbox.DropDir);
    void OnOpenTools(object sender, RoutedEventArgs e) => OpenDir(Sandbox.ToolsDir);

    static void OpenDir(string dir)
    {
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    }

    void OnRemove(object sender, RoutedEventArgs e) => Remove(Files.SelectedItems.Cast<DropItem>().Select(i => i.Name).Distinct().ToList());

    void OnClear(object sender, RoutedEventArgs e)
    {
        if (Files.Items.Count == 0) return;
        if (MessageBox.Show(this, "Remove everything from the drop folder? Your original files aren't touched.", "Vermix",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            Remove(Files.Items.Cast<DropItem>().Select(i => i.Name).Distinct().ToList());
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
