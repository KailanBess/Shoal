using Aquarium.Linux.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using System.Diagnostics;

namespace Aquarium.Linux;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => AppBuilder.Configure<AquariumApp>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
}

public sealed class AquariumApp : Application
{
    public override void Initialize() { Styles.Add(new FluentTheme()); RequestedThemeVariant = ThemeVariant.Dark; }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try { desktop.MainWindow = new AquariumWindow(); }
            catch (Exception e) { desktop.MainWindow = new Window { Title = "Aquarium — profile preserved", Width = 760, Height = 300, Content = new TextBlock { Text = "Aquarium could not open its profile. Existing records were preserved.\n\n" + e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) } }; }
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public sealed partial class AquariumWindow : Window
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly StackPanel body = new() { Spacing = 16 };
    private readonly TextBlock title = Label("Home", 34);
    private readonly TextBlock subtitle = Label("Your Aquarium apps, in one current.", 14, true);
    private readonly TextBlock notice = Label("", 14);
    private readonly Dictionary<string, PackageObservation> installed = new(StringComparer.Ordinal);
    private string page = "Home";
    private bool refreshing;
    private bool checking;
    private UpdateObservation? updates;
    private DateTimeOffset? updateTime;

    public AquariumWindow()
    {
        Title = "Aquarium"; Width = 1180; Height = 800; MinWidth = 640; MinHeight = 480;
        Background = Brush.Parse("#09151D");
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Aquarium.Linux/Assets/Aquarium.ico")));
        InitializeRecords();
        var sidebar = new StackPanel { Spacing = 10, Margin = new Thickness(18, 24) };
        sidebar.Children.Add(Label("◉  Aquarium", 24));
        sidebar.Children.Add(Label("Shoal Linux preview", 12, true));
        foreach (var name in Pages)
        {
            var button = Button(name, () => { page = name; Render(); });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            sidebar.Children.Add(button);
        }
        var content = new StackPanel { Spacing = 18, Margin = new Thickness(28) };
        content.Children.Add(title); content.Children.Add(subtitle); content.Children.Add(notice); content.Children.Add(body);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("204,*") };
        grid.Children.Add(new Border { Background = Brush.Parse("#102630"), Child = new ScrollViewer { Content = sidebar } });
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetColumn(scroll, 1); grid.Children.Add(scroll); Content = grid;
        Opened += async (_, _) => await RefreshPackages();
        Closing += (_, e) => { if (operation != null) { e.Cancel = true; closingAfterOperation = true; operation.Cancel(); Say("Stopping the current operation before closing…"); } };
        Closed += (_, _) => { lifetime.Cancel(); corner.Dispose(); foreach (var store in stores) store.Dispose(); lifetime.Dispose(); };
        KeyDown += (_, e) =>
        {
            if (e.KeyModifiers == Avalonia.Input.KeyModifiers.Control && e.Key == Avalonia.Input.Key.Q) { Close(); e.Handled = true; return; }
            if (operation != null) return;
            if (e.KeyModifiers == (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Shift) && e.Key == Avalonia.Input.Key.M) { corner.SetEnabled(!corner.Enabled); e.Handled = true; return; }
            if (e.KeyModifiers != Avalonia.Input.KeyModifiers.Control) return;
            int direction = e.Key == Avalonia.Input.Key.PageDown ? 1 : e.Key == Avalonia.Input.Key.PageUp ? -1 : 0;
            if (direction != 0) { page = Pages[(Array.IndexOf(Pages, page) + direction + Pages.Length) % Pages.Length]; Render(); e.Handled = true; }
        };
        ApplyAppearance();
        Render();
    }

    private static TextBlock Label(string text, double size = 14, bool muted = false) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
        Foreground = Brush.Parse(muted ? "#A0B8C3" : "#E9F6F7")
    };
    private static Button Button(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new Thickness(14, 10) };
        button.Click += (_, _) => action(); return button;
    }
    private static Border Card(Control child) => new()
    {
        Background = Brush.Parse("#102630"), BorderBrush = Brush.Parse("#22414E"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14), Padding = new Thickness(20), Child = child
    };
    private void Say(string message) => notice.Text = message;

    private void Render()
    {
        title.Text = page;
        Title = "Aquarium — " + page;
        subtitle.Text = page switch
        {
            "Library" => "Suite packages observed on this Linux system. Refresh to check again.",
            "Updates" => "Pacman owns system apps and full-system upgrades. Checks are explicit.",
            "Settings" => "Independent apps and local preferences.",
            "Store" => "Review native Linux suite packages.",
            "Appearance" => "Preview, apply and undo Aquarium's palette and spacing.",
            "Recovery" => "Authenticated copies of selected app records. Programs and personal media remain separate.",
            "Activity" => "Local symbolic history and explicit support export.",
            _ => "Your Aquarium apps, in one current."
        };
        body.Children.Clear();
        if (page is "Home" or "Library")
        {
            var refresh = Button(refreshing ? "Checking packages…" : "Refresh installed packages", () => _ = RefreshPackages());
            refresh.IsEnabled = !refreshing; body.Children.Add(refresh);
            var apps = Suite.Apps.Where(app => page == "Home" || installed.GetValueOrDefault(app.Package)?.State == Availability.Installed).OrderByDescending(app => settings.Favorites!.Contains(app.Package, StringComparer.Ordinal)).ToArray();
            if (apps.Length == 0) body.Children.Add(Label(refreshing ? "Checking package observations…" : "No suite installation has been observed. A failed query does not establish that a package is missing."));
            foreach (var app in apps)
            {
                var panel = new StackPanel { Spacing = 10 };
                panel.Children.Add(Label(app.Name, 24)); panel.Children.Add(Label(app.Description, 14, true));
                panel.Children.Add(Button(settings.Favorites!.Contains(app.Package, StringComparer.Ordinal) ? "Unpin from Home" : "Pin to Home", () => RunSync(() => { var favorites = settings.Favorites!; SavePreferences(settings with { Favorites = favorites.Contains(app.Package, StringComparer.Ordinal) ? favorites.Where(p => p != app.Package).ToArray() : favorites.Append(app.Package).ToArray() }); Render(); })));
                var observation = installed.GetValueOrDefault(app.Package);
                panel.Children.Add(Label(observation is null ? "Not checked in this session." : observation.Detail + (observation.Version is null ? "" : " Version " + observation.Version + "."), 13, true));
                if (app.Name != "Aquarium" && observation?.State == Availability.Installed)
                {
                    panel.Children.Add(Button("Open " + app.Name, () => Launch(app.Executable)));
                    if (app.Name == "FishBowl") panel.Children.Add(Button("Open Living Room", () => Launch(app.Executable, "--living-room")));
                }
                body.Children.Add(Card(panel));
            }
        }
        else if (page == "Updates")
        {
            body.Children.Add(Label("Check for package updates without applying them. A check may contact configured package mirrors and writes only the check tool's separate temporary database."));
            var check = Button(checking ? "Checking updates…" : "Check available updates", () => _ = CheckUpdates());
            check.IsEnabled = !checking; body.Children.Add(check);
            body.Children.Add(Label(updates is null ? "Not checked in this session." : updates.Detail, 14, true));
            if (updateTime is not null) body.Children.Add(Label("Last observation: " + updateTime.Value.ToLocalTime().ToString("g"), 12, true));
            if (updates?.State == Availability.Available)
                foreach (var package in updates.Packages) body.Children.Add(Label(package, 13));
            body.Children.Add(Button("Review a full system upgrade…", ReviewUpgrade));
            body.Children.Add(Label("The terminal reviews the current transaction and asks before installing. This does not create user-data backups or establish snapshot, rollback or reboot readiness. Live-session changes are temporary.", 13, true));
        }
        else RenderAdditional();
    }

    private async Task RefreshPackages()
    {
        if (refreshing) return;
        refreshing = true; Render();
        try
        {
            foreach (var app in Suite.Apps) installed[app.Package] = await PackageObservations.QueryAsync(app.Package, lifetime.Token);
            Log("packages-checked");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
        finally { refreshing = false; if (!lifetime.IsCancellationRequested) Render(); }
    }

    private async Task CheckUpdates()
    {
        if (checking) return;
        checking = true; Render();
        try { updates = await PackageObservations.CheckUpdatesAsync(lifetime.Token); updateTime = DateTimeOffset.Now; Log("updates-checked"); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
        finally { checking = false; if (!lifetime.IsCancellationRequested) Render(); }
    }

    private void ReviewUpgrade()
    {
        var content = new StackPanel { Spacing = 16, Margin = new Thickness(24) };
        var dialog = new Window { Title = "Review full system upgrade", Width = 520, Height = 290, MinWidth = 420, MinHeight = 260, Content = content, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        content.Children.Add(Label("Open a terminal for sudo pacman -Syu?", 20));
        content.Children.Add(Label("Review package changes and confirm in that terminal. This does not back up games/saves or certify rollback. Live-session changes are temporary."));
        content.Children.Add(Button("Open upgrade review", () => { dialog.Close(); Launch("/usr/bin/konsole", "--hold", "-e", "sudo", "pacman", "-Syu"); }));
        content.Children.Add(Button("Cancel", dialog.Close));
        _ = dialog.ShowDialog(this);
    }

    private void Launch(string executable, params string[] arguments)
    {
        if (!OperatingSystem.IsLinux()) { Say("This launch route requires Linux."); return; }
        if (!File.Exists(executable)) { Say("This tool is not installed or its executable is unavailable."); return; }
        try
        {
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process != null) Log("app-launched");
            Say(process is null ? "The desktop could not start the tool." : "Opened the requested tool; its own window controls the next steps.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { Say("The desktop could not start this tool. Try its application-menu entry."); }
    }
}
