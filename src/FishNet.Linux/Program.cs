using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Platform.Storage;
using FishNet.Linux.Core;
using Shoal.Utilities.Core;

namespace FishNet.Linux;

internal static class Program
{
    [STAThread] public static void Main(string[] args) => AppBuilder.Configure<FishNetApp>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
}
public sealed class FishNetApp : Application
{
    public override void Initialize() { Styles.Add(new FluentTheme()); RequestedThemeVariant = ThemeVariant.Dark; }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try { desktop.MainWindow = new FishNetWindow(); }
            catch (Exception e)
            {
                if (Environment.GetEnvironmentVariable("FISHNET_DIAGNOSTICS") == "1") Console.Error.WriteLine(e);
                desktop.MainWindow = new Window { Title = "FishNet — profile preserved", Width = 760, Height = 300, Content = new TextBlock { Text = "FishNet could not open its profile. Records were not replaced.\n\n" + e.Message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) } };
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
public sealed partial class FishNetWindow : Window
{
    private static readonly string[] Pages = ["Home", "Music", "Videos", "Photos", "PDF documents", "Services & apps", "Podcasts", "Internet radio", "Playlists", "Play queue", "Converter", "Playback tools", "Now playing", "Customize"];
    private sealed class Section<T> : IDisposable
    {
        private readonly RecordFile<T>? store;
        public string? Warning { get; }
        public IReadOnlyList<T> Records => store?.Records ?? Array.Empty<T>();
        public bool Writable => store != null;
        public Section(string path, Func<T, bool> valid, int maximum, string? blocked = null)
        {
            if (blocked != null) { Warning = blocked; return; }
            try { store = new(path, valid, maximum); Unique(store.Records); }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
            { store?.Dispose(); store = null; Warning = Path.GetFileName(path) + " could not be read; existing bytes were preserved. " + e.Message; }
        }
        private static void Unique(IEnumerable<T> records)
        {
            var identified = records.OfType<IIdentifiedRecord>().ToArray();
            if (identified.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() != identified.Length) throw new InvalidDataException("Duplicate record identities are unsupported.");
            var media = records.OfType<MediaRecord>().ToArray();
            if (media.Select(m => m.Path).Distinct(StringComparer.Ordinal).Count() != media.Length) throw new InvalidDataException("Duplicate catalog paths are unsupported.");
        }
        public void Save(IEnumerable<T> records) { if (store == null) throw new IOException(Warning); var next = records.ToList(); Unique(next); store.Save(next); }
        public void Dispose() => store?.Dispose();
    }
    private readonly string profile;
    private readonly FileStream lease;
    private readonly bool pendingRepair;
    private readonly List<IDisposable> stores = [];
    private readonly Section<MediaRecord> library;
    private readonly Section<PlaylistRecord> playlists;
    private readonly Section<RadioRecord> radios;
    private readonly Section<PlayerSettings> preferences;
    private readonly Section<WatchRecord> watches;
    private readonly Section<ActivityRecord> activity;
    private PlayerSettings settings;
    private readonly MpvSession player = new();
    private readonly Shoal.Shared.UI.CornerLauncher corner;
    private readonly CancellationTokenSource lifetime = new();
    private readonly StackPanel body = new() { Spacing = 16 };
    private readonly StackPanel navigation = new() { Spacing = 8 };
    private readonly TextBlock title = Text("Home", 34), notice = Text(""), playback = Text("Nothing playing");
    private readonly TextBox search = Input("Search your media");
    private CancellationTokenSource? operation;
    private bool closeAfterOperation, finishingClose, canClose, polling, playbackAction, watching, activityIncomplete, recordRepairRunning, skipSaveOnClose;
    private string page = "Home";
    private string? playingPath;
    private PlaybackSnapshot? observed;
    private readonly Avalonia.Threading.DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Avalonia.Threading.DispatcherTimer watchTimer = new() { Interval = TimeSpan.FromSeconds(90) };
    private long? sleepDeadline;
    private DateTimeOffset lastHistorySave;
    private Avalonia.Media.Imaging.Bitmap? artworkBitmap;
    private Section<T> Open<T>(string file, Func<T, bool> valid, int max = 10000)
    { var section = new Section<T>(Path.Combine(profile, file), valid, max, pendingRepair && ProfileRepair.Affected(file) ? file + ": interrupted record repair requires review. Local playback remains available; record edits wait for recovery and reopening." : null); stores.Add(section); return section; }
    public FishNetWindow()
    {
        string? configured = Environment.GetEnvironmentVariable("FISHNET_DATA_ROOT");
        string selector = Path.Combine(AppContext.BaseDirectory, "FishNet.profile.json");
        if (string.IsNullOrWhiteSpace(configured) && File.Exists(selector))
        {
            Paths.Regular(selector); using var input = new FileStream(selector, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length > 4096) throw new IOException("Profile selector exceeds 4 KiB.");
            using var parsed = System.Text.Json.JsonDocument.Parse(input);
            if (parsed.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object || parsed.RootElement.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != parsed.RootElement.EnumerateObject().Count() || !parsed.RootElement.TryGetProperty("DataDirectory", out var field) || field.ValueKind != System.Text.Json.JsonValueKind.String || string.IsNullOrWhiteSpace(field.GetString())) throw new IOException("Profile selector is invalid and was preserved.");
            configured = field.GetString();
        }
        if (!string.IsNullOrWhiteSpace(configured) && !Path.IsPathFullyQualified(configured)) throw new IOException("FISHNET_DATA_ROOT must be absolute.");
        profile = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? Paths.DataRoot("FishNet") : configured);
        Paths.RefuseLinks(profile); Directory.CreateDirectory(profile); Paths.RefuseLinks(Path.Combine(profile, "profile.lease"));
        lease = new(Path.Combine(profile, "profile.lease"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            pendingRepair = ProfileRepair.Pending(profile);
            library = Open<MediaRecord>("media-v1.json", MediaRecord.Valid); playlists = Open<PlaylistRecord>("playlists-v1.json", PlaylistRecord.Valid, 200);
            radios = Open<RadioRecord>("radio-v1.json", RadioRecord.Valid, 200); preferences = Open<PlayerSettings>("settings-v1.json", PlayerSettings.Valid, 1);
            watches = Open<WatchRecord>("watches-v1.json", WatchRecord.Valid, 20); activity = Open<ActivityRecord>("activity-v1.json", ActivityRecord.Valid, 500);
            settings = preferences.Records.SingleOrDefault() ?? new PlayerSettings(Queue: []);
            Title = "FishNet"; Width = 1180; Height = 820; MinWidth = 720; MinHeight = 520;
            Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://FishNet.Linux/Assets/FishNet.ico")));
            using (var artwork = Avalonia.Platform.AssetLoader.Open(new Uri("avares://FishNet.Linux/Assets/FishNet.ico")))
                corner = new(this, "FishNet", Path.Combine(profile, "corner-v1.json"), artwork, 2, message => notice.Text = message);
            var root = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*") };
            navigation.Margin = new Thickness(18, 24); navigation.Children.Add(Text("FishNet", 24)); navigation.Children.Add(search);
            foreach (string name in Pages)
            { var button = Action(name, () => Do(() => { page = name; Render(); })); button.HorizontalAlignment = HorizontalAlignment.Stretch; navigation.Children.Add(button); }
            root.Children.Add(new Border { Background = Brush.Parse("#102630"), Child = new ScrollViewer { Content = navigation } });
            var content = new DockPanel { Margin = new Thickness(24), LastChildFill = true };
            var heading = new StackPanel { Spacing = 10 }; heading.Children.Add(title);
            heading.Children.Add(Actions(Action("Open media…", OpenMedia), Action("Import folder…", ImportFolder), Action("Cancel operation", () => Do(() => operation?.Cancel()), false))); heading.Children.Add(notice);
            DockPanel.SetDock(heading, Dock.Top); content.Children.Add(heading);
            var footer = new StackPanel { Spacing = 8, Margin = new Thickness(0, 12, 0, 0) }; footer.Children.Add(playback);
            footer.Children.Add(Actions(PlayerButton("Pause / resume", async token => { if (observed?.Paused is not bool paused) throw new IOException("Playback state is unavailable."); await player.Pause(!paused, token); }), PlayerButton("Previous", token => Advance(-1, token)), PlayerButton("Next", token => Advance(1, token)), PlayerButton("Close media", async token => { await RememberPosition(); await player.Stop(token); playingPath = null; observed = null; playback.Text = "Nothing playing"; })));
            DockPanel.SetDock(footer, Dock.Bottom); content.Children.Add(footer); content.Children.Add(new ScrollViewer { Content = body }); Grid.SetColumn(content, 1); root.Children.Add(content); Content = root;
            search.TextChanged += (_, _) => Render(); ApplyAppearance(); Render();
            KeyDown += (_, e) =>
            {
                if (e.KeyModifiers == Avalonia.Input.KeyModifiers.Control && e.Key == Avalonia.Input.Key.Q) { Close(); e.Handled = true; return; }
                if (operation != null || finishingClose) return;
                if (e.KeyModifiers == (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Shift) && e.Key == Avalonia.Input.Key.M) { corner.SetEnabled(!corner.Enabled); e.Handled = true; return; }
                if (e.KeyModifiers != Avalonia.Input.KeyModifiers.Control) return;
                int direction = e.Key == Avalonia.Input.Key.PageDown ? 1 : e.Key == Avalonia.Input.Key.PageUp ? -1 : 0;
                if (direction == 0) return; page = Pages[(Array.IndexOf(Pages, page) + direction + Pages.Length) % Pages.Length]; Render(); e.Handled = true;
            };
            notice.Text = string.Join("\n", new[] { library.Warning, playlists.Warning, radios.Warning, preferences.Warning, watches.Warning, activity.Warning, corner.Warning }.Where(s => s != null));
            timer.Tick += async (_, _) => await Poll(); timer.Start();
            watchTimer.Tick += async (_, _) => await ScanWatched(); watchTimer.Start(); Opened += async (_, _) => await ScanWatched(); Log("app-started", "Info");
            Closing += async (_, e) =>
            {
                if (canClose) return; e.Cancel = true;
                if (operation != null) { closeAfterOperation = true; operation.Cancel(); notice.Text = "Stopping the current operation before closing…"; return; }
                await FinishClose();
            };
            Closed += (_, _) => { corner.Dispose(); artworkBitmap?.Dispose(); lifetime.Dispose(); foreach (var store in stores) store.Dispose(); lease.Dispose(); };
        }
        catch { corner?.Dispose(); foreach (var store in stores) store.Dispose(); lease.Dispose(); throw; }
    }
    private static TextBlock Text(string text, double size = 14) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
    private static void DialogKeys(Window dialog)
    {
        bool diagnostic = Environment.GetEnvironmentVariable("FISHNET_DIAGNOSTICS") == "1";
        dialog.Focusable = true;
        dialog.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { dialog.Activate(); dialog.Focus(); });
        dialog.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { if (diagnostic) Console.Error.WriteLine("dialog-escape-requested"); dialog.Close(); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        if (diagnostic) dialog.Closed += (_, _) => Console.Error.WriteLine("dialog-closed");
    }
    private static TextBox Input(string hint, int max = 4096)
    { var input = new TextBox { Watermark = hint, MaxLength = max, HorizontalAlignment = HorizontalAlignment.Stretch }; Avalonia.Automation.AutomationProperties.SetName(input, hint); return input; }
    private static WrapPanel Actions(params Control[] controls)
    { var panel = new WrapPanel(); foreach (var control in controls) { control.Margin = new Thickness(0, 4, 8, 4); panel.Children.Add(control); } return panel; }
    private Task Do(System.Action run) { run(); return Task.CompletedTask; }
    private Button Action(string label, Func<Task> action, bool guarded = true)
    { var button = new Button { Content = label, Padding = new Thickness(12, 8) }; button.Click += async (_, _) => { if (guarded) await Guard(action); else await action(); }; return button; }
    private Button PlayerButton(string label, Func<CancellationToken, Task> action)
    {
        var button = new Button { Content = label, Padding = new Thickness(12, 8) };
        button.Click += async (_, _) =>
        {
            if (playbackAction || finishingClose || recordRepairRunning) return; playbackAction = true; button.IsEnabled = false;
            try { await action(lifetime.Token); }
            catch (Exception e) { if (!finishingClose) { notice.Text = e.Message; Log("playback-action-failed", "Error"); } }
            finally { playbackAction = false; button.IsEnabled = true; }
        };
        return button;
    }
    private async Task Guard(Func<Task> action)
    {
        if (operation != null || finishingClose) return;
        operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); body.IsEnabled = navigation.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) { notice.Text = "Canceled. No completed result is claimed."; Log("operation-canceled", "Info"); }
        catch (Exception e) { notice.Text = e.Message; Log("operation-failed", "Error"); }
        finally { operation.Dispose(); operation = null; body.IsEnabled = navigation.IsEnabled = true; if (closeAfterOperation) await FinishClose(); }
    }
    private async Task FinishClose()
    {
        if (finishingClose) return; finishingClose = true; timer.Stop(); watchTimer.Stop(); lifetime.Cancel();
        try
        {
            for (int i = 0; i < 300 && (polling || playbackAction || watching); i++) await Task.Delay(20);
            try { await RememberPosition(); } finally { await player.DisposeAsync(); }
        }
        catch (Exception e) { notice.Text = "Player shutdown: " + e.Message; }
        finally { canClose = true; Close(); }
    }
    private async Task<bool> Confirm(string caption, string message)
    {
        var dialog = new Window { Title = caption, Width = 680, Height = 440, MinWidth = 420, MinHeight = 280, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        DialogKeys(dialog);
        var panel = new DockPanel { Margin = new Thickness(20), LastChildFill = true }; var yes = new Button { Content = "Continue" }; var no = new Button { Content = "Cancel" };
        yes.Click += (_, _) => dialog.Close(true); no.Click += (_, _) => dialog.Close(false); var controls = Actions(yes, no); DockPanel.SetDock(controls, Dock.Bottom); panel.Children.Add(controls); panel.Children.Add(new ScrollViewer { Content = Text(message) }); dialog.Content = panel;
        return await dialog.ShowDialog<bool>(this);
    }
    private async Task<string[]> PickFiles(string caption, bool many = false)
    { var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = caption, AllowMultiple = many }); return files.Select(f => f.TryGetLocalPath() ?? throw new IOException("Choose local files.")).ToArray(); }
    private async Task<string?> SavePath(string caption, string suggested, string extension)
    { var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = caption, SuggestedFileName = suggested, DefaultExtension = extension }); return file == null ? null : file.TryGetLocalPath() ?? throw new IOException("Choose a local destination."); }
    private async Task<string?> Folder()
    { var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose a local folder" }); return folders.Count == 0 ? null : folders[0].TryGetLocalPath() ?? throw new IOException("Choose a local folder."); }
    private void SaveSettings(PlayerSettings next) { preferences.Save([next]); settings = next; }
    private void ApplyAppearance()
    {
        Background = Brush.Parse(settings.Background switch { "Midnight" => "#0C0E16", "Slate" => "#1B232B", _ => "#09151D" }); body.Spacing = settings.Compact ? 8 : 16;
        title.Foreground = Brush.Parse(settings.Accent switch { "Blue" => "#71BEFF", "Coral" => "#FFAA96", _ => "#67E8D3" });
        if (navigation.Children[0] is TextBlock wordmark) wordmark.Foreground = title.Foreground;
    }
}
