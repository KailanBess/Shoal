using Aquarium.Linux.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Shoal.Utilities.Core;
using System.Text.Json;

namespace Aquarium.Linux;

public sealed partial class AquariumWindow
{
    private static readonly string[] Pages = ["Home", "Library", "Store", "Updates", "Recovery", "Appearance", "Activity", "Settings"];
    private readonly List<IDisposable> stores = [];
    private readonly string profile = Paths.DataRoot("AquariumLinux");
    private RecordFile<HubPreferences>? preferenceStore;
    private RecordFile<AppearanceUndo>? undoStore;
    private RecordFile<HubActivity>? activityStore;
    private RecordFile<RecoveryProfile>? recoveryProfiles;
    private HubPreferences settings = new(Favorites: []);
    private Shoal.Shared.UI.CornerLauncher corner = null!;
    private string recordWarning = "";
    private CancellationTokenSource? operation;
    private bool closingAfterOperation;
    private bool previewing;
    private OfflinePackage? offline;

    private RecordFile<T>? OpenRecord<T>(string file, Func<T, bool> valid, int maximum)
    {
        try { var store = new RecordFile<T>(Path.Combine(profile, file), valid, maximum); stores.Add(store); return store; }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        { recordWarning += file + ": edits unavailable; existing bytes preserved. " + e.Message + "\n"; return null; }
    }
    private void InitializeRecords()
    {
        preferenceStore = OpenRecord<HubPreferences>("preferences-v1.json", HubPreferences.Valid, 1);
        undoStore = OpenRecord<AppearanceUndo>("appearance-undo-v1.json", AppearanceUndo.Valid, 1);
        activityStore = OpenRecord<HubActivity>("activity-v1.json", HubActivity.Valid, 500);
        recoveryProfiles = OpenRecord<RecoveryProfile>("recovery-profiles-v1.json", RecoveryProfile.Valid, 50);
        settings = preferenceStore?.Records.SingleOrDefault() ?? settings;
        using var artwork = AssetLoader.Open(new Uri("avares://Aquarium.Linux/Assets/Aquarium.ico"));
        corner = new(this, "Aquarium", Path.Combine(profile, "corner-v1.json"), artwork, 0, Say);
        recordWarning += corner.Warning; Say(recordWarning); Log("app-opened");
    }
    private void SavePreferences(HubPreferences next)
    {
        if (preferenceStore == null) throw new IOException("Preferences are unavailable; close the other instance or review the preserved record.");
        preferenceStore.Save([next]); settings = next; previewing = false; ApplyAppearance(); Log("preferences-saved");
    }
    private void Log(string code)
    {
        try { activityStore?.Save(activityStore.Records.Append(new(DateTimeOffset.UtcNow, code)).TakeLast(500)); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { recordWarning = "Local history could not be saved; earlier history was preserved."; }
    }
    private void ApplyAppearance(HubPreferences? preview = null)
    {
        var value = preview ?? settings;
        Background = Brush.Parse(value.Background switch { "Midnight" => "#0C0E16", "Slate" => "#1B232B", _ => "#09151D" });
        title.Foreground = Brush.Parse(value.Accent switch { "Blue" => "#71BEFF", "Coral" => "#FFAA96", _ => "#67E8D3" }); body.Spacing = value.Compact ? 8 : 16;
    }
    private void RunSync(System.Action action)
    { try { action(); } catch (Exception e) { Say(e.Message); Log("operation-failed"); } }
    private Button AsyncButton(string label, Func<CancellationToken, Task> action)
    {
        var button = new Button { Content = label, Padding = new Thickness(14, 10) };
        button.Click += async (_, _) =>
        {
            if (operation != null) return; operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); button.IsEnabled = false;
            try { await action(operation.Token); }
            catch (OperationCanceledException) { Say("Canceled. No completed result is claimed."); }
            catch (Exception e) { Say(e.Message); Log("operation-failed"); }
            finally { operation.Dispose(); operation = null; button.IsEnabled = true; if (closingAfterOperation) Close(); else button.Focus(); }
        };
        return button;
    }
    private static WrapPanel Row(params Control[] controls)
    { var row = new WrapPanel(); foreach (var control in controls) { control.Margin = new Thickness(0, 4, 8, 4); row.Children.Add(control); } return row; }
    private async Task<string?> PickNew(string title, string name)
    { var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = name, SuggestedStartLocation = await PickerHome() }); return file?.TryGetLocalPath(); }
    private async Task<string?> PickOne(string title)
    { var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, SuggestedStartLocation = await PickerHome() }); return files.Count == 0 ? null : files[0].TryGetLocalPath() ?? throw new IOException("Choose a local file."); }
    private async Task<IStorageFolder?> PickerHome()
    { try { return await StorageProvider.TryGetFolderFromPathAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; } }
    private async Task<bool> Confirm(string title, string text)
    {
        var dialog = new Window { Title = title, Width = 680, Height = 420, MinWidth = 420, MinHeight = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(20) }; var yes = Button("Continue", () => dialog.Close(true)); var no = Button("Cancel", () => dialog.Close(false));
        var buttons = Row(yes, no); DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons); panel.Children.Add(new ScrollViewer { Content = Label(text) }); dialog.Content = panel;
        dialog.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => no.Focus());
        dialog.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { dialog.Close(false); e.Handled = true; } }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        return await dialog.ShowDialog<bool>(this);
    }
    private void RenderAdditional()
    {
        if (page == "Appearance") RenderAppearance();
        else if (page == "Store") RenderStore();
        else if (page == "Recovery") RenderRecovery();
        else if (page == "Activity")
        {
            body.Children.Add(Label("Only fixed event codes and UTC times are recorded locally. Support JSON contains suite package names, recognized versions, states and those event codes. Paths, free-text errors, credentials and unknown JSON fields are omitted."));
            body.Children.Add(AsyncButton("Save new support JSON…", async token =>
            { string? path = await PickNew("Save a new support report", "aquarium-support.json"); if (path == null) return; token.ThrowIfCancellationRequested(); HubFiles.WriteNew(path, HubFiles.Support(installed, activityStore?.Records ?? [])); Say("Support JSON saved locally. Review it before sharing."); }));
            body.Children.Add(Button("Clear local history", () => RunSync(() => { if (activityStore == null) throw new IOException("History is unavailable."); activityStore.Save([]); Render(); })));
            foreach (var entry in (activityStore?.Records ?? []).Reverse()) body.Children.Add(Label(entry.At.ToLocalTime().ToString("g") + " · " + entry.Code, 13));
            if (activityStore == null) body.Children.Add(Label(recordWarning));
        }
        else
        {
            body.Children.Add(corner.Option());
            body.Children.Add(Button("Open terminal", () => Launch("/usr/bin/konsole")));
            body.Children.Add(Label("Shoal includes the standard pacman command-line package manager. Use the terminal for its normal commands; system package changes use ordinary administrator authentication.", 14, true));
            body.Children.Add(Button("Open desktop settings", () => Launch("/usr/bin/systemsettings")));
            body.Children.Add(Button("Open system information", () => Launch("/usr/bin/kinfocenter")));
            body.Children.Add(Button("Review installed-system status", () => Launch("/usr/bin/konsole", "--hold", "-e", "/usr/bin/shoal-system", "status")));
            body.Children.Add(Button("Cancel current operation", () => operation?.Cancel()));
            body.Children.Add(Label("Apps remain independent. Pacman owns program packages; app records, games, media and saves remain separate. No Windows profile or protected credential is imported automatically. Home pins order this launcher and do not hold system package versions.", 14, true));
            if (recordWarning.Length > 0) body.Children.Add(Label(recordWarning));
        }
    }
    private void RenderAppearance()
    {
        var background = new ComboBox { ItemsSource = new[] { "Ocean", "Midnight", "Slate" }, SelectedItem = settings.Background, MinWidth = 160 };
        var accent = new ComboBox { ItemsSource = new[] { "Mint", "Blue", "Coral" }, SelectedItem = settings.Accent, MinWidth = 160 };
        var compact = new CheckBox { Content = "Compact spacing", IsChecked = settings.Compact };
        HubPreferences Choice() => settings with { Background = (string)background.SelectedItem!, Accent = (string)accent.SelectedItem!, Compact = compact.IsChecked == true };
        body.Children.Add(Label("Preview changes only this open window. Apply saves Aquarium's palette. Companion apps retain their own appearance settings.")); body.Children.Add(Row(background, accent, compact));
        body.Children.Add(Row(Button("Preview", () => { previewing = true; ApplyAppearance(Choice()); Say("Appearance preview; use Apply or Cancel preview."); }),
            Button("Cancel preview", () => { previewing = false; ApplyAppearance(); Say("Preview canceled."); }),
            Button("Apply", () => RunSync(() =>
            {
                if (preferenceStore == null || undoStore == null) throw new IOException("Appearance records are unavailable; existing bytes are preserved.");
                var choice = Choice(); undoStore.Save([new(settings.Background, settings.Accent, settings.Compact)]); SavePreferences(choice); Say("Appearance applied. Undo restores the previous saved palette and spacing.");
            })),
            Button("Undo last Apply", () => RunSync(() =>
            { var previous = undoStore?.Records.SingleOrDefault() ?? throw new IOException("There is no saved appearance to undo."); SavePreferences(settings with { Background = previous.Background, Accent = previous.Accent, Compact = previous.Compact }); undoStore!.Save([]); Render(); Say("Previous Aquarium appearance restored."); }))));
        if (previewing) body.Children.Add(Label("An unsaved preview is active."));
    }
    private void RenderStore()
    {
        body.Children.Add(Label("The native suite is included in the Shoal image. Additional packages must come from reviewed signed repositories or local Linux archives. Windows release ZIPs cannot install Linux editions. A remote signed Shoal app repository has not been configured for this preview."));
        foreach (var app in Suite.Apps) body.Children.Add(Card(Label(app.Name + " · " + app.Package + "\n" + app.Description)));
        body.Children.Add(AsyncButton("Review local Linux package…", async token =>
        { string? path = await PickOne("Choose a native .pkg.tar.zst suite package"); if (path == null) return; offline = await OfflinePackages.Review(path, token); Log("offline-reviewed"); Render(); }));
        if (offline != null)
        {
            var reviewed = offline;
            body.Children.Add(Label($"Reviewed metadata: {reviewed.Package} {reviewed.Version}\n{reviewed.Bytes:N0} bytes\nSHA256 {reviewed.Sha256}\n{reviewed.Path}\nThis hash identifies bytes; it is not a publisher signature. Pacman independently enforces configured signature policy."));
            body.Children.Add(AsyncButton("Review installation in terminal…", async token =>
            {
                await OfflinePackages.Verify(reviewed, token);
                if (!await Confirm("Review local package installation?", "The terminal asks for administrator authentication and reviews dependencies and signatures using the existing pacman configuration. It can refuse unsigned packages. Review the current transaction before confirming.\n\n" + reviewed.Package + " " + reviewed.Version + "\n" + reviewed.Sha256)) return;
                await OfflinePackages.Verify(reviewed, token);
                Launch("/usr/bin/konsole", "--hold", "-e", "/usr/bin/sudo", "/usr/bin/pacman", "-U", "--", reviewed.Path);
            }));
        }
    }
}
