using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Platform.Storage;
using Shoal.Utilities.Core;

namespace Shoal.Utilities;

internal static class Program
{
    internal static string Mode = "inventory";
    [STAThread] public static void Main(string[] args)
    {
        if (args.Length != 1 || args[0] is not ("inventory" or "workspaces" or "organizer"))
            throw new ArgumentException("Choose inventory, workspaces or organizer.");
        Mode = args[0]; AppBuilder.Configure<UtilityApp>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
    }
}
public sealed class UtilityApp : Application
{
    public override void Initialize() { Styles.Add(new FluentTheme()); RequestedThemeVariant = ThemeVariant.Dark; }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try { desktop.MainWindow = new UtilityWindow(Program.Mode); }
            catch (Exception e)
            {
                desktop.MainWindow = new Window { Title = "Aquarium utility — records preserved", Width = 760, Height = 300,
                    Content = new TextBlock { Text = "The utility could not open its profile. Records have not been replaced.\n\n" + e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) } };
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
public sealed partial class UtilityWindow : Window
{
    private readonly TextBlock status = Text("");
    private readonly StackPanel body = new() { Spacing = 12 };
    private readonly List<IDisposable> stores = [];
    private CancellationTokenSource? operation;
    private bool closeAfterOperation;
    private readonly string profile;
    private readonly Shoal.Shared.UI.CornerLauncher corner;
    public UtilityWindow(string mode)
    {
        Title = mode switch { "inventory" => "Device Inventory", "workspaces" => "Workspace Launcher", _ => "File Organizer" };
        Width = 1040; Height = 760; MinWidth = 640; MinHeight = 480; Background = Brush.Parse("#09151D");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Shoal.Utilities/Assets/Aquarium.ico")));
        profile = Paths.DataRoot(mode switch { "inventory" => "AquariumDeviceInventory", "workspaces" => "AquariumWorkspaceLauncher", _ => "AquariumFileOrganizer" });
        using (var artwork = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Shoal.Utilities/Assets/Aquarium.ico")))
            corner = new(this, Title, Path.Combine(profile, "corner-v1.json"), artwork, mode switch { "inventory" => 5, "workspaces" => 6, _ => 4 }, message => status.Text = message);
        var outer = new StackPanel { Spacing = 16, Margin = new Thickness(24) };
        outer.Children.Add(Text(Title, 28));
        outer.Children.Add(Text(mode switch { "inventory" => "Devices, receipts and maintenance reminders", "workspaces" => "Save and review groups of applications", _ => "Browse folders, compare files and review changes" }, 13));
        outer.Children.Add(body);
        outer.Children.Add(corner.Option());
        var cancel = Action("Cancel current operation", () => { operation?.Cancel(); return Task.CompletedTask; }, false);
        outer.Children.Add(cancel); outer.Children.Add(status);
        Content = new ScrollViewer { Content = outer, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        try
        {
            if (mode == "inventory") Inventory(); else if (mode == "workspaces") Workspaces(); else Organizer();
        }
        catch { corner.Dispose(); foreach (var store in stores) store.Dispose(); throw; }
        Closing += (_, e) => { if (operation != null) { e.Cancel = true; closeAfterOperation = true; operation.Cancel(); status.Text = "Stopping the current operation before closing…"; } };
        Closed += (_, _) => { corner.Dispose(); foreach (var store in stores) store.Dispose(); };
        KeyDown += (_, e) =>
        {
            if (e.KeyModifiers == Avalonia.Input.KeyModifiers.Control && e.Key == Avalonia.Input.Key.Q) { Close(); e.Handled = true; return; }
            if (operation == null && e.KeyModifiers == (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Shift) && e.Key == Avalonia.Input.Key.M) { corner.SetEnabled(!corner.Enabled); e.Handled = true; }
        };
        if (corner.Warning != null) status.Text = corner.Warning;
    }
    private RecordFile<T> Store<T>(string name, Func<T, bool> valid, int maximum = 10000)
    { var file = new RecordFile<T>(Path.Combine(profile, name), valid, maximum); stores.Add(file); return file; }
    private static TextBlock Text(string text, double size = 14) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
    private static TextBox Input(string hint, int max = 4096)
    {
        var input = new TextBox { Watermark = hint, MaxLength = max, HorizontalAlignment = HorizontalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(input, hint); return input;
    }
    private static StackPanel Row(params Control[] controls)
    { var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; foreach (var c in controls) row.Children.Add(c); return row; }
    private static WrapPanel Actions(params Control[] controls)
    { var row = new WrapPanel { Orientation = Orientation.Horizontal }; foreach (var c in controls) { c.Margin = new Thickness(0, 4, 8, 4); row.Children.Add(c); } return row; }
    private Button Action(string title, Func<Task> run, bool guarded = true)
    {
        var button = new Button { Content = title, Padding = new Thickness(12, 8) };
        button.Click += async (_, _) =>
        {
            if (!guarded) { await run(); return; }
            if (operation != null) return;
            operation = new(); body.IsEnabled = false;
            try { await run(); }
            catch (OperationCanceledException) { status.Text = "Canceled. No completed result is claimed."; }
            catch (Exception e) { status.Text = e.Message; }
            finally { operation.Dispose(); operation = null; body.IsEnabled = true; if (closeAfterOperation) Close(); }
        };
        return button;
    }
    private Task Do(Action action) { action(); return Task.CompletedTask; }
    private async Task<bool> Confirm(string title, string review)
    {
        var dialog = new Window { Title = title, Width = 680, Height = 420, MinWidth = 420, MinHeight = 280, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(20), LastChildFill = true };
        var buttons = Actions(new Button { Content = "Continue" }, new Button { Content = "Cancel" });
        ((Button)buttons.Children[0]).Click += (_, _) => dialog.Close(true);
        ((Button)buttons.Children[1]).Click += (_, _) => dialog.Close(false);
        DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { Content = Text(review) }); dialog.Content = panel;
        return await dialog.ShowDialog<bool>(this);
    }
    private async Task<string[]> PickFiles(string title, bool many = false)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = many });
        return files.Select(f => f.TryGetLocalPath() ?? throw new IOException("Choose local files.")).ToArray();
    }
    private async Task<string?> PickFolder()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose a folder", AllowMultiple = false });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath() ?? throw new IOException("Choose a local folder.");
    }
}
