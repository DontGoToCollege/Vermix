using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Vermix;

public record When(string Label, string? After, bool Tree);

public class StepRow
{
    public RunStep Step { get; init; } = new();
    public string Label { get; init; } = "";
    public List<When> Options { get; init; } = new();
    public When? Selected { get; init; }
}

public partial class GroupsWindow : Window
{
    static readonly StringComparison Ci = StringComparison.OrdinalIgnoreCase;
    readonly Settings settings;

    public GroupsWindow(Settings settings)
    {
        this.settings = settings;
        InitializeComponent();
        ReloadGroups(settings.Groups.FirstOrDefault());
    }

    RunGroup? Current => GroupList.SelectedItem as RunGroup;

    void ReloadGroups(RunGroup? select)
    {
        GroupList.ItemsSource = null;
        GroupList.ItemsSource = settings.Groups;
        GroupList.SelectedItem = select;
        ShowSteps();
    }

    void ShowSteps()
    {
        var g = Current;
        NameBox.Text = g?.Name ?? NameBox.Text;
        StepPanel.IsEnabled = g != null;
        var files = Directory.Exists(Sandbox.DropDir)
            ? Directory.GetFiles(Sandbox.DropDir).Select(Path.GetFileName).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();
        StepList.ItemsSource = g?.Steps.Select(st => Row(g, st, files)).ToList();
        AddBox.ItemsSource = g == null ? null : files.Where(f => !g.Steps.Any(st => st.File.Equals(f, Ci))).ToList();
        AddBox.SelectedIndex = AddBox.Items.Count > 0 ? 0 : -1;
        EmptySteps.Visibility = g == null || g.Steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptySteps.Text = g == null ? "Make a group on the left first." : "Add files from the drop folder below.";
    }

    static StepRow Row(RunGroup g, RunStep st, List<string> files)
    {
        var options = new List<When> { new("Starts right away", null, false) };
        // Only programs Vermix can wait for, and never one that's already waiting on this item (that would wait forever).
        foreach (var other in g.Steps.Where(o => o != st && Sandbox.CanWaitFor(o.File) && !WaitsFor(g, o, st.File)))
        {
            options.Add(new($"After {other.File} closes", other.File, false));
            options.Add(new($"After {other.File} and everything it starts close", other.File, true));
        }
        var selected = options.FirstOrDefault(o => o.After != null && o.After.Equals(st.After, Ci) && o.Tree == st.AfterTree) ?? options[0];
        bool missing = !files.Contains(st.File, StringComparer.OrdinalIgnoreCase);
        return new StepRow { Step = st, Options = options, Selected = selected, Label = missing ? st.File + "  (not in drop folder, skipped)" : st.File };
    }

    // Whether step waits, directly or through others, for the given file.
    static bool WaitsFor(RunGroup g, RunStep step, string file)
    {
        var cur = step;
        for (int i = 0; i <= g.Steps.Count && cur.After != null; i++)
        {
            if (cur.After.Equals(file, Ci)) return true;
            var next = g.Steps.FirstOrDefault(o => o.File.Equals(cur.After, Ci));
            if (next == null) return false;
            cur = next;
        }
        return false;
    }

    void OnGroupPicked(object sender, SelectionChangedEventArgs e) => ShowSteps();

    void OnGroupEnabled(object sender, RoutedEventArgs e) => settings.Save(); // the binding already updated the group

    void OnNewGroup(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (!NameOk(name, null)) return;
        var g = new RunGroup { Name = name };
        settings.Groups.Add(g);
        settings.Save();
        ReloadGroups(g);
    }

    void OnRenameGroup(object sender, RoutedEventArgs e)
    {
        var g = Current;
        var name = NameBox.Text.Trim();
        if (g == null || !NameOk(name, g)) return;
        g.Name = name;
        settings.Save();
        ReloadGroups(g);
    }

    bool NameOk(string name, RunGroup? self)
    {
        string? problem = name == "" ? "Type a name for the group first."
            : settings.Groups.Any(o => o != self && o.Name.Equals(name, Ci)) ? $"There's already a group called {name}." : null;
        if (problem != null) MessageBox.Show(this, problem, "Vermix");
        return problem == null;
    }

    void OnDeleteGroup(object sender, RoutedEventArgs e)
    {
        var g = Current;
        if (g == null) return;
        if (MessageBox.Show(this, $"Delete the group {g.Name}? The files stay in the drop folder.", "Vermix",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        settings.Groups.Remove(g);
        settings.Save();
        ReloadGroups(settings.Groups.FirstOrDefault());
    }

    void OnAddStep(object sender, RoutedEventArgs e)
    {
        if (Current is not { } g || AddBox.SelectedItem is not string file) return;
        g.Steps.Add(new RunStep { File = file });
        settings.Save();
        ShowSteps();
    }

    void OnRemoveStep(object sender, RoutedEventArgs e)
    {
        if (Current is not { } g || (sender as FrameworkElement)?.DataContext is not StepRow row) return;
        g.Steps.Remove(row.Step);
        // Anything that waited for it now starts right away.
        foreach (var st in g.Steps.Where(st => row.Step.File.Equals(st.After, Ci))) st.After = null;
        settings.Save();
        ShowSteps();
    }

    void OnWhenChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { DataContext: StepRow row, SelectedItem: When w }) return;
        if (w.After == row.Step.After && w.Tree == row.Step.AfterTree) return; // the list being filled, not a change
        row.Step.After = w.After;
        row.Step.AfterTree = w.Tree;
        settings.Save();
        // Other rows' choices depend on this one (no waiting in circles); rebuild after this event finishes.
        Dispatcher.BeginInvoke(ShowSteps);
    }
}
