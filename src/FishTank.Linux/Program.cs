using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using FishTank.Linux.Core;
using System.Security.Cryptography;
using Shoal.Shared.UI;
using Shoal.Utilities.Core;

namespace FishTank.Linux;

internal static class Program
{
    [STAThread] public static void Main(string[] arguments)
    {
        if (OperatingSystem.IsLinux() && LocalFiles.geteuid() == 0) { Console.Error.WriteLine("Open FishTank as your desktop user. Its GUI never requires root."); return; }
        if (arguments.Length != 0 && !(arguments.Length == 2 && arguments[0] == "--recovery")) { Console.Error.WriteLine("Usage: fishtank [--recovery LOCAL_BACKUP]"); return; }
        AppBuilder.Configure<TankApp>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(arguments);
    }
}
public sealed class TankApp : Application
{
    public override void Initialize() { Styles.Add(new FluentTheme()); RequestedThemeVariant = ThemeVariant.Dark; }
    public override void OnFrameworkInitializationCompleted()
    { if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new TankWindow(desktop.Args is { Length: 2 } ? desktop.Args[1] : null); base.OnFrameworkInitializationCompleted(); }
}
public sealed class TankWindow : Window
{
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? scanner;
    private readonly StackPanel body = new() { Spacing = 12, Margin = new Thickness(24) };
    private readonly TextBlock status = Text("Ready. Checks and file operations are explicit.");
    private HealthSnapshot? health;
    private bool busy;
    private string? record, backup, selectedScan;
    private readonly TextBox passphrase = new() { Watermark = "Recovery passphrase", PasswordChar = '●', MaxLength = 1024, MinWidth = 240 };
    private readonly CornerLauncher corner;
    private WindowState lastState = WindowState.Normal;

    public TankWindow(string? recoveryFile = null)
    {
        Title = "FishTank"; Width = 1060; Height = 760; MinWidth = 640; MinHeight = 460; Background = Brush.Parse("#0b1925");
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://FishTank.Linux/Assets/app.ico")));
        using var cornerArtwork = AssetLoader.Open(new Uri("avares://FishTank.Linux/Assets/app.ico"));
        corner = new CornerLauncher(this, "FishTank", Path.Combine(Paths.DataRoot("FishTankLinux"), "corner-v1.json"),
            cornerArtwork, 3, value => status.Text = value, () =>
            {
                passphrase.Text = "";
                if (!busy) Render("Overview");
                WindowState = lastState; Show(); Activate();
                return Task.CompletedTask;
            });
        PropertyChanged += (_, change) =>
        {
            if (change.Property != WindowStateProperty) return;
            if (WindowState == WindowState.Minimized) passphrase.Text = "";
            else lastState = WindowState;
        };
        var menu = new StackPanel { Spacing = 10, Margin = new Thickness(16) };
        menu.Children.Add(Text("FishTank", 28)); menu.Children.Add(Text("Linux security companion"));
        foreach (string page in new[] { "Overview", "Permissions", "File scan", "Recovery", "Support", "Settings" })
        { var button = new Button { Content = page, HorizontalAlignment = HorizontalAlignment.Stretch }; button.Click += (_, _) => { if (!busy) Render(page); }; menu.Children.Add(button); }
        var grid = new Grid { ColumnDefinitions = new("200,*") };
        grid.Children.Add(new Border { Background = Brush.Parse("#112d3b"), Child = new ScrollViewer { Content = menu } });
        var area = new DockPanel(); var footer = new Border { Padding = new Thickness(16), Child = status }; DockPanel.SetDock(footer, Dock.Bottom); area.Children.Add(footer);
        area.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        Grid.SetColumn(area, 1); grid.Children.Add(area); Content = grid;
        Closed += (_, _) => { lifetime.Cancel(); scanner?.Cancel(); passphrase.Text = ""; };
        backup = recoveryFile == null ? null : Path.GetFullPath(recoveryFile);
        KeyDown += (_, key) =>
        {
            if (key.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && key.Key == Key.M) { corner.SetEnabled(!corner.Enabled); key.Handled = true; }
            if (!busy && key.KeyModifiers == KeyModifiers.Alt && key.Key >= Key.D1 && key.Key <= Key.D6) { Render(new[] { "Overview", "Permissions", "File scan", "Recovery", "Support", "Settings" }[(int)key.Key - (int)Key.D1]); key.Handled = true; }
        };
        Render(backup == null ? "Overview" : "Recovery");
    }
    private static TextBlock Text(string value, double size = 14) => new() { Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#e5f4fa") };
    private void Note(string value) => body.Children.Add(Text(value));
    private Button Action(string name, Func<Task> action)
    {
        var button = new Button { Content = name, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12) };
        button.Click += async (_, _) =>
        {
            if (busy) return; busy = true; button.IsEnabled = false;
            try { await action(); }
            catch (OperationCanceledException) { status.Text = "Operation canceled or timed out. No completion is inferred."; }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
            { status.Text = error.Message; }
            finally { busy = false; button.IsEnabled = true; }
        };
        body.Children.Add(button);
        return button;
    }
    private async Task<string?> Open(string title, bool json = false)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = json ? [new("JSON records") { Patterns = ["*.json"] }] : null });
        if (files.Count == 0) return null;
        return files[0].TryGetLocalPath() ?? throw new IOException("Choose a local regular file.");
    }
    private async Task<string?> Save(string title, string suggested, string extension)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = suggested, DefaultExtension = extension });
        return file == null ? null : file.TryGetLocalPath() ?? throw new IOException("Choose a local destination.");
    }
    private void Render(string page)
    {
        passphrase.Text = ""; body.Children.Clear(); body.Children.Add(Text(page, 30));
        if (page == "Overview")
        {
            Note("Read-only Linux observations. Missing, denied or stale evidence stays unknown; no system security setting changes on opening FishTank.");
            Action("Refresh local checks (Ctrl+R)", async () => { health = await LinuxHealth.Collect(lifetime.Token); Render("Overview"); status.Text = "Local observations refreshed."; }).HotKey = new KeyGesture(Key.R, KeyModifiers.Control);
            if (health != null)
            {
                Note("Observed " + health.ObservedUtc.ToLocalTime().ToString("g"));
                foreach (var check in health.Checks) body.Children.Add(new Border { Padding = new Thickness(14), CornerRadius = new CornerRadius(10), Background = Brush.Parse("#123040"), Child = Text(check.Name + " · " + check.State + "\n" + check.Detail) });
            }
            else Note("Refresh to collect memory/storage, application permissions, firewall/SSH service states and system checkpoint context.");
        }
        else if (page == "Permissions")
        {
            Note("Review ownership, permission bits and SHA-256 of a selected regular file, up to 8 MiB. This does not grant, revoke or monitor camera/microphone access.");
            Action("Choose a file to inspect…", async () =>
            {
                string? path = await Open("Inspect a local file"); if (path == null) return;
                string description = await Task.Run(() => { var item = LocalFiles.Read(path); try { return $"{Path.GetFileName(path)}\nBytes: {item.Bytes.Length}\nOwner UID: {item.Owner?.ToString() ?? "unobserved"} · Group GID: {item.Group?.ToString() ?? "unobserved"}\nMode: {(item.Mode.HasValue ? Convert.ToString(item.Mode.Value & 0x1ff, 8) : "unobserved")}\nSHA-256: {Convert.ToHexString(SHA256.HashData(item.Bytes))}"; } finally { CryptographicOperations.ZeroMemory(item.Bytes); } });
                Note(description); status.Text = "File evidence captured; permissions were kept.";
            });
        }
        else if (page == "File scan")
        {
            Note("Explicit local ClamAV signature check of a regular file up to 32 MiB. The engine and readable signature database must be installed. No file is removed, quarantined or uploaded.");
            Action("Choose a file…", async () => { selectedScan = await Open("Select a file for a signature check"); status.Text = selectedScan == null ? "No file selected." : "Selected " + Path.GetFileName(selectedScan); });
            Action("Scan selected bytes", async () => { if (selectedScan == null) throw new IOException("Choose a file first."); using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); scanner = operation; status.Text = "Scanning selected bytes… Cancel stops this FishTank scan."; try { var result = await FileScanner.Scan(selectedScan, operation.Token); Note(result.State + "\n" + result.Detail); status.Text = result.State; } finally { scanner = null; } });
            var cancel = new Button { Content = "Cancel this FishTank scan" }; cancel.Click += (_, _) => scanner?.Cancel(); body.Children.Add(cancel);
        }
        else if (page == "Recovery")
        {
            Note("Encrypted copies of selected JSON records, up to 8 MiB. Keep the recovery passphrase separately: it is required on every verify/restore and is never saved. Existing files and running app profiles are preserved; restore creates a new JSON copy for review/import.");
            Action("Choose a JSON record…", async () => { record = await Open("Choose a JSON record", json: true); status.Text = record == null ? "No record selected." : "Selected " + Path.GetFileName(record); });
            Action("Choose an encrypted backup…", async () => { backup = await Open("Choose a FishTank encrypted backup"); status.Text = backup == null ? "No backup selected." : "Selected " + Path.GetFileName(backup); });
            body.Children.Add(passphrase);
            Action("Create encrypted recovery copy…", async () => { if (record == null) throw new IOException("Choose a JSON record first."); string? destination = await Save("Create a new encrypted backup", "FishTank-recovery.ftrecovery", "ftrecovery"); if (destination == null) return; string password = passphrase.Text ?? ""; try { var info = await Task.Run(() => Recovery.Create(record, destination, password, lifetime.Token)); status.Text = "Encrypted recovery copy created for " + info.Name + "."; } finally { passphrase.Text = ""; } });
            Action("Authenticate and verify backup (Ctrl+Shift+V)", async () => { if (backup == null) throw new IOException("Choose an encrypted backup first."); string password = passphrase.Text ?? ""; try { var info = await Task.Run(() => Recovery.Verify(backup, password)); Note($"Authenticated: {info.Name}\n{info.Bytes} bytes · {info.CreatedUtc:u}\nSHA-256: {info.Sha256}"); status.Text = "Backup authenticated and its JSON/hash verified. No file restored."; } finally { passphrase.Text = ""; } }).HotKey = new KeyGesture(Key.V, KeyModifiers.Control | KeyModifiers.Shift);
            Action("Authenticate and restore to a new file…", async () => { if (backup == null) throw new IOException("Choose an encrypted backup first."); string password = passphrase.Text ?? ""; try { var info = await Task.Run(() => Recovery.Verify(backup, password)); string? destination = await Save($"Restore authenticated {info.Name} ({info.Bytes} bytes) to a new JSON file", "restored-" + info.Name, "json"); if (destination == null) return; await Task.Run(() => Recovery.Restore(backup, destination, password, lifetime.Token)); status.Text = "Authenticated JSON restored to a new file. Review/import it through its owning app."; } finally { passphrase.Text = ""; } });
            Avalonia.Threading.Dispatcher.UIThread.Post(() => passphrase.Focus());
        }
        else if (page == "Support")
        {
            Note("Export the current local health observations. The report excludes usernames, selected file paths, credentials, recovery data and hardware identifiers. Nothing is uploaded.");
            Action("Export a new support report…", async () => { health ??= await LinuxHealth.Collect(lifetime.Token); string? destination = await Save("Save a new redacted report", "FishTank-Linux-support.json", "json"); if (destination == null) return; LocalFiles.PublishNew(destination, LinuxHealth.RedactedReport(health)); status.Text = "Local report saved. No upload occurred."; });
        }
        else
        {
            body.Children.Add(corner.Option());
            if (corner.Warning != null) Note(corner.Warning);
            Note("FishTank runs as your normal desktop user. Scans and recovery operations are explicit; no passphrase, background upload or privileged GUI is enabled.");
            Note("Linux uses native service/permission evidence and authenticated record copies. Windows Defender, DPAPI vaults, Windows permissions history and Windows app-lock/MFA records are not imported or presented as Linux protection.");
            Note("System updates and Btrfs/EFI checkpoints are reviewed separately through Aquarium and shoal-system. An application recovery copy is not a system snapshot or a backup of game libraries.");
        }
    }
}
